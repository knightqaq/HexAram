using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace HexAram;

internal sealed record PrepState(bool InSelect, int HeroId, string Status, bool IsMayhem);

// League Client API (the lobby, not the game's Live Client Data API).
// Only a live, locally signed LeagueClient and its own lockfile are accepted.
internal sealed class LoadoutClient : IDisposable
{
    public const string OwnedUid = "9ac25f7e-591b-4d55-8340-4dadd6b092cb";
    private const string Prefix = "HexAram · ";
    private const int Mayhem = 2400;
    private const string Flow = "/lol-gameflow/v1/session";
    private const string Selection = "/lol-champ-select/v1/session";
    private const string Summoner = "/lol-summoner/v1/current-summoner";
    private sealed record Session(PrepState State, long Account, long Summoner, long Game, long Cell);
    private sealed class Failure(string message) : InvalidOperationException(message);
    private readonly SemaphoreSlim _gate = new(1,1);
    private readonly string _backups;
    private HttpClient? _client;
    private Process? _owner;
    private Session? _polled;
    private volatile bool _disposed;
    private readonly bool _offline;

    public LoadoutClient()
    {
        _backups = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HexAram", "Backups");
    }

    // No process discovery or real connection in the offline transaction tests.
    internal LoadoutClient(HttpMessageHandler fixture, string backups)
    {
        _offline = true;
        _client = LocalClient(fixture, 1);
        _backups = backups;
    }

    private static HttpClient LocalClient(HttpMessageHandler handler, int port) => new(handler)
    {
        BaseAddress = new Uri($"https://127.0.0.1:{port}/"),
        Timeout = TimeSpan.FromSeconds(2),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    };

    private HttpClient Connect()
    {
        if (_disposed) throw new Failure("客户端服务已停止");
        if (_client != null && (_offline || _owner is {HasExited:false})) return _client;
        if (_offline) throw new Failure("测试连接已关闭");
        Disconnect();
        using var current = Process.GetCurrentProcess();
        var processes = Process.GetProcessesByName("LeagueClient");
        try
        {
            var live = processes.Where(p => !p.HasExited && p.SessionId == current.SessionId).ToArray();
            if (live.Length == 0) throw new Failure("等待英雄联盟客户端");
            if (live.Length != 1) throw new Failure("检测到多个客户端，已暂停导入");
            var owner = live[0];
            int capacity = 32768;
            var path = new StringBuilder(capacity);
            using var handle = OpenProcess(0x1000,false,owner.Id); // PROCESS_QUERY_LIMITED_INFORMATION
            if (handle.IsInvalid || !QueryFullProcessImageName(handle, 0, path, ref capacity))
                throw new Failure("无法核实客户端路径");
            string exe = path.ToString();
            if (!Path.GetFileName(exe).Equals("LeagueClient.exe", StringComparison.OrdinalIgnoreCase)
                || !IsLocalPath(exe) || !HasGameSignature(exe))
                throw new Failure("未能验证本机英雄联盟客户端");
            var directory = new FileInfo(exe).Directory!;
            string file = Path.Combine(directory.FullName, "lockfile");
            // Tencent installs often put the binary in an inner LeagueClient folder.
            if (!File.Exists(file) && directory.Name.Equals("LeagueClient", StringComparison.OrdinalIgnoreCase)
                && directory.Parent != null)
                file = Path.Combine(directory.Parent.FullName, "lockfile");
            if (!File.Exists(file) || !IsLocalPath(file)) throw new Failure("客户端未提供可用的本地连接");
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length is <= 0 or > 1024) throw new Failure("客户端连接尚未就绪");
            byte[] bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            var fields = Encoding.UTF8.GetString(bytes).TrimEnd('\r','\n').Split(':');
            Array.Clear(bytes);
            if (!ValidLock(fields,owner.Id,out int port) || owner.HasExited)
                throw new Failure("客户端连接信息不匹配");
            var http = LocalClient(GameClient.CreateHandler(),port);
            var auth = Encoding.ASCII.GetBytes("riot:" + fields[3]);
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",Convert.ToBase64String(auth));
            Array.Clear(auth);
            _owner = owner;
            return _client = http;
        }
        finally
        {
            foreach (var process in processes)
                if (!ReferenceEquals(process,_owner)) process.Dispose();
        }
    }

    internal static bool ValidLock(string[] parts, int ownerId, out int port)
    {
        port = 0;
        return parts.Length == 5 && parts[0] == "LeagueClient" &&
            parts[1] == ownerId.ToString(CultureInfo.InvariantCulture) && ownerId > 0 &&
            int.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out port) &&
            port is >= 1024 and <= 65535 && parts[4] == "https" &&
            parts[3].Length is >0 and <=512 && parts[3].All(c=> c is >= '!' and <= '~' && c != ':');
    }

    // Reject network shares, mapped network drives, and redirection via junctions.
    private static bool IsLocalPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]) || path[1]!=':' ||
            new DriveInfo(path[..3]).DriveType != DriveType.Fixed) return false;
        for (string? part=path; part!=null; part=Path.GetDirectoryName(part))
            if (File.Exists(part) || Directory.Exists(part))
                if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }

    public async Task<PrepState> PollAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _polled = null;
            var http = await Task.Run(Connect,ct).ConfigureAwait(false);
            _polled = await ReadSession(http,ct).ConfigureAwait(false);
            return _polled.State;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            if (!_offline) Disconnect();
            return new(false,0,ex is Failure ? ex.Message : "客户端暂不可用，等待重试",false);
        }
        finally { Release(); }
    }

    private static long Number(JsonNode? node) =>
        long.TryParse(node?.ToString(),NumberStyles.None,CultureInfo.InvariantCulture,out long value) ? value : -1;

    private static async Task<Session> ReadSession(HttpClient http, CancellationToken ct)
    {
        var flow = await Read(http, Flow, ct).ConfigureAwait(false);
        if (flow["phase"]?.ToString() != "ChampSelect")
            return new(new(false,0,"等待进入选人",false),0,0,0,0);
        var selection = await Read(http, Selection, ct).ConfigureAwait(false);
        var identity = await Read(http, Summoner, ct).ConfigureAwait(false);
        long account = Number(identity["accountId"]), summoner = Number(identity["summonerId"]);
        if (summoner <= 0 || account <= 0) throw new Failure("未能确认当前登录账号");
        long cell = Number(selection["localPlayerCellId"]);
        if (cell < 0 || selection["myTeam"] is not JsonArray team)
            throw new Failure("等待选人信息");
        var me = team.OfType<JsonObject>().SingleOrDefault(p=>Number(p["cellId"]) == cell);
        if (me == null || (Number(me["summonerId"]) > 0 && Number(me["summonerId"]) != summoner))
            throw new Failure("未能核对当前选人位置");
        long champ = Number(me["championId"]);
        int hero = champ is >0 and <=int.MaxValue ? (int)champ : 0;
        var data = flow["gameData"];
        long game = Number(data?["gameId"]), selectionGame = Number(selection["gameId"]);
        if (game > 0 && selectionGame > 0 && game != selectionGame)
            throw new Failure("选人对局已变化");
        var queueIds = new[] { Number(data?["queue"]?["id"]),Number(data?["queueId"]),Number(selection["queueId"]) };
        bool mayhem = queueIds.Contains(Mayhem) && queueIds.All(id=>id<=0 || id==Mayhem) &&
            !IsCustomGame(flow) && !IsCustomGame(data) && !IsCustomGame(selection) && !IsCustomGame(data?["queue"]);
        string status = !mayhem ? "未确认海克斯大乱斗，暂停导入" : hero==0 ? "等待分配英雄" : "海克斯大乱斗选人中";
        return new(new(true,hero,status,mayhem),account,summoner,Math.Max(game,selectionGame),cell);
    }

    // A missing flag is normal. An explicit, unfamiliar value is not a safe
    // confirmation of matchmaking, even if another field lists the right ID.
    internal static bool IsCustomGame(JsonNode? container)
    {
        if (container is not JsonObject obj) return false;
        foreach (var (key,value) in obj)
        {
            if (!key.Equals("isCustomGame",StringComparison.OrdinalIgnoreCase)) continue;
            string? flag = value?.ToString().Trim();
            if (flag!="0" && (!bool.TryParse(flag,out bool custom) || custom)) return true;
        }
        return false;
    }

    private static JsonObject Parse(string json)
    {
        // Duplicate keys cannot safely survive a read/merge/write cycle.
        static void Validate(JsonElement node)
        {
            if (node.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in node.EnumerateObject())
                {
                    if (!names.Add(property.Name)) throw new Failure("数据包含冲突字段，已停止导入");
                    Validate(property.Value);
                }
            }
            else if (node.ValueKind == JsonValueKind.Array)
                foreach (var child in node.EnumerateArray()) Validate(child);
        }
        using var document = JsonDocument.Parse(json);
        Validate(document.RootElement);
        return JsonObject.Create(document.RootElement.Clone()) ?? throw new Failure("客户端返回了空数据");
    }

    private static async Task<JsonObject> Read(HttpClient http, string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url,ct).ConfigureAwait(false);
        if (response.StatusCode != System.Net.HttpStatusCode.OK)
            throw new Failure("未能读取客户端数据，请确认已登录");
        return Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    private static bool IsOwned(JsonObject obj, int? hero)
    {
        if (obj["uid"]?.ToString()!=OwnedUid || obj["title"]?.ToString().StartsWith(Prefix,StringComparison.Ordinal)!=true
            || obj["type"]?.ToString()!="custom" || obj["mode"]?.ToString()!="any" || obj["map"]?.ToString()!="any"
            || obj["associatedMaps"] is not JsonArray {Count:1} maps || Number(maps[0])!=12
            || obj["associatedChampions"] is not JsonArray {Count:1} champions || Number(champions[0])<=0
            || (hero!=null && Number(champions[0])!=hero) || obj["blocks"] is not JsonArray {Count:>0} blocks)
            return false;
        return blocks.All(block=>block is JsonObject && !string.IsNullOrWhiteSpace(block["type"]?.ToString())
            && block["items"] is JsonArray {Count:>0} items &&
            items.All(item=>item is JsonObject && Number(item["id"])>0 && Number(item["count"])>0));
    }

    // Only replace the values we own at each slot. Refuse to remove unrecognized
    // metadata if a new build has fewer slots than the previous one.
    private static JsonArray MergeSlots(JsonArray old, JsonArray desired, bool blocks)
    {
        var output = new JsonArray();
        for (int i=0; i<Math.Max(old.Count,desired.Count); i++)
        {
            var previous = i<old.Count ? old[i]!.AsObject() : null;
            if (i>=desired.Count)
            {
                if (previous!.Any(kv=>blocks ? kv.Key is not ("type" or "items") : kv.Key is not ("id" or "count")))
                    throw new Failure("更新会移除额外的自定义字段，已停止导入");
                if (blocks) MergeSlots(previous!["items"]!.AsArray(),new JsonArray(),false);
                continue;
            }
            var row = previous?.DeepClone().AsObject() ?? new JsonObject();
            var next = desired[i]!;
            if (blocks)
            {
                row["type"]=next["type"]!.DeepClone();
                row["items"]=MergeSlots(previous?["items"]?.AsArray() ?? new JsonArray(),
                    next["items"]!.AsArray(),false);
            }
            else
            {
                row["id"]=next["id"]!.DeepClone();
                row["count"]=next["count"]!.DeepClone();
            }
            output.Add(row);
        }
        return output;
    }

    private static JsonObject Merge(JsonObject original, long account, JsonObject page)
    {
        if (Number(original["accountId"])!=account || original["itemSets"] is not JsonArray
            || (original.ContainsKey("timestamp") && Number(original["timestamp"])<0) ||
            original.ContainsKey("errorCode") || original.ContainsKey("httpStatus"))
            throw new Failure("无法确认原装备页和当前账号，已停止导入");
        var result = original.DeepClone().AsObject();
        var sets = result["itemSets"]!.AsArray();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        JsonObject? owned = null;
        foreach (var set in sets)
        {
            if (set is not JsonObject row || row["uid"] is not JsonValue uid ||
                !uid.TryGetValue<string>(out var id) || string.IsNullOrWhiteSpace(id) || !ids.Add(id.Trim()))
                throw new Failure("原装备页标识缺失或重复，已停止导入");
            if (id.Trim().Equals(OwnedUid,StringComparison.OrdinalIgnoreCase))
            {
                if (!IsOwned(row,null)) throw new Failure("装备页归属冲突，请检查原配置");
                owned = row;
            }
            else if (row["title"]?.ToString()==page["title"]?.ToString())
                throw new Failure("已存在同名的其他装备页");
        }
        if (owned == null)
        {
            // Import-file hints like priority, recMath and recSteps are outside
            // the LCU schema. Only send fields the client persists.
            owned = new JsonObject();
            foreach (var key in new[] {"uid","type","map","mode","associatedMaps","preferredItemSlots","startedFrom","sortrank"})
                if (page.ContainsKey(key)) owned[key] = page[key]!.DeepClone();
            sets.Add(owned);
        }
        owned["title"] = page["title"]!.DeepClone();
        owned["associatedChampions"] = page["associatedChampions"]!.DeepClone();
        owned["blocks"] = MergeSlots(owned["blocks"]?.AsArray() ?? new JsonArray(),page["blocks"]!.AsArray(),true);
        return result;
    }

    private void Backup(JsonObject original)
    {
        if (!IsLocalPath(_backups)) throw new Failure("备份目录不可用，已停止导入");
        Directory.CreateDirectory(_backups);
        var path = Path.Combine(_backups,$"item-sets-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream,original);
        stream.Flush(true);
    }

    public async Task<string> ImportAsync(int expectedHeroId, string itemSetJson, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        bool sent = false;
        try
        {
            var page = Parse(itemSetJson);
            if (expectedHeroId<=0 || !IsOwned(page,expectedHeroId)) throw new Failure("装备页与当前英雄不匹配");
            var http = await Task.Run(Connect,ct).ConfigureAwait(false);
            var session = await ReadSession(http,ct).ConfigureAwait(false);
            if (!session.State.InSelect || !session.State.IsMayhem)
                throw new Failure("仅可在海克斯大乱斗选人时导入");
            if (session.State.HeroId!=expectedHeroId || (_polled!=null && _polled!=session))
                throw new Failure("选人或账号已变化，请重新确认");
            var url = $"/lol-item-sets/v1/item-sets/{session.Summoner}/sets";
            var original = await Read(http,url,ct).ConfigureAwait(false);
            var next = Merge(original,session.Account,page);
            if (JsonNode.DeepEquals(original,next)) return "装备页已是最新";
            await Task.Run(()=>Backup(original),ct).ConfigureAwait(false);
            if (await ReadSession(http,ct).ConfigureAwait(false)!=session || !JsonNode.DeepEquals(
                original,await Read(http,url,ct).ConfigureAwait(false)) || (!_offline && _owner is not {HasExited:false}))
                throw new Failure("选人、账号或装备页已变化，已取消导入");
            using var content = new StringContent(next.ToJsonString(),Encoding.UTF8,"application/json");
            ct.ThrowIfCancellationRequested();
            sent = true;
            using var response = await http.PutAsync(url,content,ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new Failure("客户端未接受导入，请检查装备页");
            // Once sent, finish the bounded verification even if the UI cancels.
            var saved = await Read(http,url,CancellationToken.None).ConfigureAwait(false);
            if (Number(saved["accountId"])!=session.Account || saved["itemSets"] is not JsonArray written ||
                written.Count!=next["itemSets"]!.AsArray().Count)
                throw new Failure("装备页回读校验未通过");
            // LCU can add default fields and refresh its own timestamp.
            if (Number(saved["timestamp"])>=0) next["timestamp"]=saved["timestamp"]!.DeepClone();
            if (!ContainsFields(saved,next)) throw new Failure("装备页回读校验未通过");
            return "已更新 HexAram 装备页";
        }
        catch (Exception) when (sent)
        {
            throw new Failure("未能确认导入结果，请检查客户端装备页，原配置已备份");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Failure) { throw; }
        catch (Exception) { throw new Failure("读取或备份失败，未写入装备页"); }
        finally { Release(); }
    }

    private static bool ContainsFields(JsonNode? actual, JsonNode? expected)
    {
        if (actual is JsonObject obj && expected is JsonObject source)
            return source.All(p=>obj.ContainsKey(p.Key) && ContainsFields(obj[p.Key],p.Value));
        if (actual is JsonArray items && expected is JsonArray originals)
            return items.Count==originals.Count && originals.Select((v,i)=>ContainsFields(items[i],v)).All(ok=>ok);
        return JsonNode.DeepEquals(actual,expected);
    }

    private void Disconnect()
    {
        _client?.Dispose(); _client=null;
        _owner?.Dispose(); _owner=null;
    }
    private void Release()
    {
        if (_disposed) Disconnect();
        _gate.Release();
    }
    public void Dispose()
    {
        _disposed=true;
        if (!_gate.Wait(0)) return;
        try { Disconnect(); }
        finally { _gate.Release(); }
    }

    [DllImport("kernel32.dll")]
    private static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(Microsoft.Win32.SafeHandles.SafeProcessHandle owner,
        int flags, StringBuilder path, ref int length);

    // Offline Authenticode verification, with no certificate downloads or UI.
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct FileTrust
    {
        public uint Size;
        public string Path;
        public nint Handle, Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public nint Callback, Client;
        public uint UiChoice, Revocation, Choice;
        public nint File;
        public uint StateAction;
        public nint State, Url;
        public uint Flags, UiContext;
        public nint SignatureSettings;
    }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling=true)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid action, ref TrustData data);

    internal static bool IsGamePublisher(string publisher) => publisher.Trim().ToUpperInvariant() is
        "RIOT GAMES, INC." or "RIOT GAMES, INC" or "RIOT GAMES" or
        "TENCENT TECHNOLOGY (SHENZHEN) COMPANY LIMITED" or "深圳市腾讯计算机系统有限公司";

    private static bool HasGameSignature(string path)
    {
        using var raw = X509Certificate.CreateFromSignedFile(path);
        using var cert = new X509Certificate2(raw);
        if (!IsGamePublisher(cert.GetNameInfo(X509NameType.SimpleName,false))) return false;
        var file = new FileTrust{ Size=(uint)Marshal.SizeOf<FileTrust>(), Path=path };
        var info = Marshal.AllocHGlobal((int)file.Size);
        try
        {
            Marshal.StructureToPtr(file,info,false);
            var data = new TrustData {Size=(uint)Marshal.SizeOf<TrustData>(),UiChoice=2,Choice=1,
                File=info, Flags=0x1000 | 0x10};
            Guid action = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            return WinVerifyTrust(-1,ref action,ref data)==0;
        }
        finally { Marshal.DestroyStructure<FileTrust>(info); Marshal.FreeHGlobal(info); }
    }
}
