using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Point = System.Drawing.Point;

namespace HexAram;

internal static class GameClient
{
    private const string LiveData = "https://127.0.0.1:2999/liveclientdata/allgamedata";
    private static readonly HttpClient Client = new(CreateHandler())
    {
        Timeout = TimeSpan.FromMilliseconds(1200),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    // Only this handler trusts Riot's local API CA. Keep normal hostname and expiration checks.
    internal static SocketsHttpHandler CreateHandler() => new()
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromMilliseconds(800),
        SslOptions = new()
        {
            CertificateChainPolicy = new()
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                CustomTrustStore = { X509Certificate2.CreateFromPem(RiotRootPem) },
                DisableCertificateDownloads = true,
                RevocationMode = X509RevocationMode.NoCheck
            }
        }
    };

    public static async Task<int?> HeroIdAsync(CancellationToken ct)
    {
        try
        {
            // A single snapshot keeps the active identity and player list consistent.
            using var response = await Client.GetAsync(LiveData, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            using var json = JsonDocument.Parse(bytes);
            return ResolveHero(json.RootElement);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException)
        {
            return null;
        }
    }

    private static string? Field(JsonElement data, string key)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(key, out var value) ||
            value.ValueKind != JsonValueKind.String) return null;
        var text = value.GetString()?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static string? RiotId(JsonElement player)
    {
        if (Field(player, "riotId") is { } full && full.Contains('#')) return full;
        if (Field(player, "riotIdGameName") is { } name && Field(player, "riotIdTagLine") is { } tag)
            return name + "#" + tag;
        var legacy = Field(player, "summonerName");
        return legacy?.Contains('#') is true ? legacy : null;
    }

    private static string? DisplayName(JsonElement player, string? riotId) =>
        Field(player, "riotIdGameName") ?? riotId?.Split('#')[0] ??
        Field(player, "summonerName") ?? Field(player, "riotId");

    internal static int? ResolveHero(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("activePlayer", out var active)
            || active.ValueKind != JsonValueKind.Object) return null;
        if (ChampionId(active) is int direct) return direct;
        if (!data.TryGetProperty("allPlayers", out var players) || players.ValueKind != JsonValueKind.Array)
            return null;

        // Prefer a tagged identity. Older clients can return only the summoner name.
        // Never settle a tie by selecting the first player (or a conflicting full ID).
        var id = RiotId(active);
        var name = DisplayName(active, id);
        int best = 0, matches = 0;
        JsonElement chosen = default;
        foreach (var player in players.EnumerateArray())
        {
            var candidate = RiotId(player);
            var display = DisplayName(player, candidate);
            int score = id != null && candidate != null
                ? (id.Equals(candidate, StringComparison.OrdinalIgnoreCase) ? 2 : 0)
                : (name != null && name.Equals(display, StringComparison.OrdinalIgnoreCase) ? 1 : 0);
            if (score == 0 || score < best) continue;
            if (score > best)
            {
                best = score;
                chosen = player;
                matches = 0;
            }
            matches++;
        }
        return matches == 1 ? ChampionId(chosen) : null;
    }

    private static int? ChampionId(JsonElement player)
    {
        foreach (var field in new[] { "championId", "championID" })
            if (player.TryGetProperty(field, out var key) && int.TryParse(key.ToString(), out var value) && value > 0)
                return value;
        return Lookup(Field(player, "rawChampionName")) ?? Lookup(Field(player, "championName"));
    }

    public static bool TryGetGame(out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063)) return false;
        var hwnd = GetForegroundWindow();
        if (hwnd == 0 || !IsWindowVisible(hwnd) || IsIconic(hwnd) ||
            GetWindowThreadProcessId(hwnd, out int pid) == 0 || pid <= 0) return false;
        try
        {
            using var owner = Process.GetProcessById(pid);
            if (!owner.ProcessName.Equals("League of Legends", StringComparison.OrdinalIgnoreCase)) return false;
        }
        catch (Exception error) when (error is Win32Exception or ArgumentException or InvalidOperationException)
        {
            // The game may be closing or the owner may be inaccessible.
            return false;
        }

        // Per-monitor v2 keeps these screen coordinates in physical pixels, even on a
        // worker thread or a secondary display. Do not change the caller's DPI mode.
        var previous = SetThreadDpiAwarenessContext(-4);
        if (previous == 0) return false;
        try
        {
            Point origin = default;
            if (!GetClientRect(hwnd, out var rect) || rect.Right <= 0 || rect.Bottom <= 0 ||
                !ClientToScreen(hwnd, ref origin) || GetForegroundWindow() != hwnd ||
                IsIconic(hwnd) || !IsWindowVisible(hwnd)) return false;
            bounds = new Rectangle(origin.X, origin.Y, rect.Right, rect.Bottom);
            return true;
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point point);

    // Data Dragon 16.24.1 (en_US and zh_CN champion.json). Prefer the stable raw alias.
    private static int? Lookup(string? name)
    {
        if (name is null || name.Length > 160) return null;
        const string prefix = "game_character_displayname_";
        if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) name = name[prefix.Length..];
        var key = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return key switch
        {
            "aatrox" or "暗裔剑魔" or "亚托克斯" => 266,
            "ahri" or "九尾妖狐" or "阿狸" => 103,
            "akali" or "离群之刺" or "阿卡丽" => 84,
            "akshan" or "影哨" or "阿克尚" => 166,
            "alistar" or "牛头酋长" or "阿利斯塔" => 12,
            "ambessa" or "铁血狼母" or "安蓓萨" => 799,
            "amumu" or "殇之木乃伊" or "阿木木" => 32,
            "anivia" or "冰晶凤凰" or "艾尼维亚" => 34,
            "annie" or "黑暗之女" or "安妮" => 1,
            "aphelios" or "残月之肃" or "厄斐琉斯" => 523,
            "ashe" or "寒冰射手" or "艾希" => 22,
            "aurelionsol" or "铸星龙王" or "奥瑞利安索尔" => 136,
            "aurora" or "双界灵兔" or "阿萝拉" => 893,
            "azir" or "沙漠皇帝" or "阿兹尔" => 268,
            "bard" or "星界游神" or "巴德" => 432,
            "belveth" or "虚空女皇" or "卑尔维斯" => 200,
            "blitzcrank" or "蒸汽机器人" or "布里茨" => 53,
            "brand" or "复仇焰魂" or "布兰德" => 63,
            "braum" or "弗雷尔卓德之心" or "布隆" => 201,
            "briar" or "狂厄蔷薇" or "贝蕾亚" => 233,
            "caitlyn" or "皮城女警" or "凯特琳" => 51,
            "camille" or "青钢影" or "卡蜜尔" => 164,
            "cassiopeia" or "魔蛇之拥" or "卡西奥佩娅" => 69,
            "chogath" or "虚空恐惧" or "科加斯" => 31,
            "corki" or "英勇投弹手" or "库奇" => 42,
            "darius" or "诺克萨斯之手" or "德莱厄斯" => 122,
            "diana" or "皎月女神" or "黛安娜" => 131,
            "draven" or "荣耀行刑官" or "德莱文" => 119,
            "drmundo" or "祖安狂人" or "蒙多医生" => 36,
            "ekko" or "时间刺客" or "艾克" => 245,
            "elise" or "蜘蛛女皇" or "伊莉丝" => 60,
            "evelynn" or "痛苦之拥" or "伊芙琳" => 28,
            "ezreal" or "探险家" or "伊泽瑞尔" => 81,
            "fiddlesticks" or "远古恐惧" or "费德提克" => 9,
            "fiora" or "无双剑姬" or "菲奥娜" => 114,
            "fizz" or "潮汐海灵" or "菲兹" => 105,
            "galio" or "正义巨像" or "加里奥" => 3,
            "gangplank" or "海洋之灾" or "普朗克" => 41,
            "garen" or "德玛西亚之力" or "盖伦" => 86,
            "gnar" or "迷失之牙" or "纳尔" => 150,
            "gragas" or "酒桶" or "古拉加斯" => 79,
            "graves" or "法外狂徒" or "格雷福斯" => 104,
            "gwen" or "灵罗娃娃" or "格温" => 887,
            "hecarim" or "战争之影" or "赫卡里姆" => 120,
            "heimerdinger" or "大发明家" or "黑默丁格" => 74,
            "hwei" or "异画师" or "彗" => 910,
            "illaoi" or "海兽祭司" or "俄洛伊" => 420,
            "irelia" or "刀锋舞者" or "艾瑞莉娅" => 39,
            "ivern" or "翠神" or "艾翁" => 427,
            "janna" or "风暴之怒" or "迦娜" => 40,
            "jarvaniv" or "德玛西亚皇子" or "嘉文四世" => 59,
            "jax" or "武器大师" or "贾克斯" => 24,
            "jayce" or "未来守护者" or "杰斯" => 126,
            "jhin" or "戏命师" or "烬" => 202,
            "jinx" or "暴走萝莉" or "金克丝" => 222,
            "kaisa" or "虚空之女" or "卡莎" => 145,
            "kalista" or "复仇之矛" or "卡莉丝塔" => 429,
            "karma" or "天启者" or "卡尔玛" => 43,
            "karthus" or "死亡颂唱者" or "卡尔萨斯" => 30,
            "kassadin" or "虚空行者" or "卡萨丁" => 38,
            "katarina" or "不祥之刃" or "卡特琳娜" => 55,
            "kayle" or "正义天使" or "凯尔" => 10,
            "kayn" or "影流之镰" or "凯隐" => 141,
            "kennen" or "狂暴之心" or "凯南" => 85,
            "khazix" or "虚空掠夺者" or "卡兹克" => 121,
            "kindred" or "永猎双子" or "千珏" => 203,
            "kled" or "暴怒骑士" or "克烈" => 240,
            "kogmaw" or "深渊巨口" or "克格莫" => 96,
            "ksante" or "纳祖芒荣耀" or "奎桑提" => 897,
            "leblanc" or "诡术妖姬" or "乐芙兰" => 7,
            "leesin" or "盲僧" or "李青" => 64,
            "leona" or "曙光女神" or "蕾欧娜" => 89,
            "lillia" or "含羞蓓蕾" or "莉莉娅" => 876,
            "lissandra" or "冰霜女巫" or "丽桑卓" => 127,
            "locke" or "灰烬驱魔人" or "洛克" => 805,
            "lucian" or "圣枪游侠" or "卢锡安" => 236,
            "lulu" or "仙灵女巫" or "璐璐" => 117,
            "lux" or "光辉女郎" or "拉克丝" => 99,
            "malphite" or "熔岩巨兽" or "墨菲特" => 54,
            "malzahar" or "虚空先知" or "玛尔扎哈" => 90,
            "maokai" or "扭曲树精" or "茂凯" => 57,
            "masteryi" or "无极剑圣" or "易" => 11,
            "mel" or "流光镜影" or "梅尔" => 800,
            "milio" or "明烛" or "米利欧" => 902,
            "missfortune" or "赏金猎人" or "厄运小姐" => 21,
            "monkeyking" or "wukong" or "齐天大圣" or "孙悟空" => 62,
            "mordekaiser" or "铁铠冥魂" or "莫德凯撒" => 82,
            "morgana" or "堕落天使" or "莫甘娜" => 25,
            "naafiri" or "百裂冥犬" or "纳亚菲利" => 950,
            "nami" or "唤潮鲛姬" or "娜美" => 267,
            "nasus" or "沙漠死神" or "内瑟斯" => 75,
            "nautilus" or "深海泰坦" or "诺提勒斯" => 111,
            "neeko" or "万花通灵" or "妮蔻" => 518,
            "nidalee" or "狂野女猎手" or "奈德丽" => 76,
            "nilah" or "不羁之悦" or "尼菈" => 895,
            "nocturne" or "永恒梦魇" or "魔腾" => 56,
            "nunu" or "nunuwillump" or "雪原双子" or "努努和威朗普" => 20,
            "olaf" or "狂战士" or "奥拉夫" => 2,
            "orianna" or "发条魔灵" or "奥莉安娜" => 61,
            "ornn" or "山隐之焰" or "奥恩" => 516,
            "pantheon" or "不屈之枪" or "潘森" => 80,
            "poppy" or "圣锤之毅" or "波比" => 78,
            "pyke" or "血港鬼影" or "派克" => 555,
            "qiyana" or "元素女皇" or "奇亚娜" => 246,
            "quinn" or "德玛西亚之翼" or "奎因" => 133,
            "rakan" or "幻翎" or "洛" => 497,
            "rammus" or "披甲龙龟" or "拉莫斯" => 33,
            "reksai" or "虚空遁地兽" or "雷克塞" => 421,
            "rell" or "镕铁少女" or "芮尔" => 526,
            "renata" or "renataglasc" or "炼金男爵" or "烈娜塔戈拉斯克" => 888,
            "renekton" or "荒漠屠夫" or "雷克顿" => 58,
            "rengar" or "傲之追猎者" or "雷恩加尔" => 107,
            "riven" or "放逐之刃" or "锐雯" => 92,
            "rumble" or "机械公敌" or "兰博" => 68,
            "ryze" or "符文法师" or "瑞兹" => 13,
            "samira" or "沙漠玫瑰" or "莎弥拉" => 360,
            "sejuani" or "北地之怒" or "瑟庄妮" => 113,
            "senna" or "涤魂圣枪" or "赛娜" => 235,
            "seraphine" or "星籁歌姬" or "萨勒芬妮" => 147,
            "sett" or "腕豪" or "瑟提" => 875,
            "shaco" or "恶魔小丑" or "萨科" => 35,
            "shen" or "暮光之眼" or "慎" => 98,
            "shyvana" or "龙血武姬" or "希瓦娜" => 102,
            "singed" or "炼金术士" or "辛吉德" => 27,
            "sion" or "亡灵战神" or "赛恩" => 14,
            "sivir" or "战争女神" or "希维尔" => 15,
            "skarner" or "上古领主" or "斯卡纳" => 72,
            "smolder" or "炽炎雏龙" or "斯莫德" => 901,
            "sona" or "琴瑟仙女" or "娑娜" => 37,
            "soraka" or "众星之子" or "索拉卡" => 16,
            "swain" or "诺克萨斯统领" or "斯维因" => 50,
            "sylas" or "解脱者" or "塞拉斯" => 517,
            "syndra" or "暗黑元首" or "辛德拉" => 134,
            "tahmkench" or "河流之王" or "塔姆" => 223,
            "taliyah" or "岩雀" or "塔莉垭" => 163,
            "talon" or "刀锋之影" or "泰隆" => 91,
            "taric" or "瓦洛兰之盾" or "塔里克" => 44,
            "teemo" or "迅捷斥候" or "提莫" => 17,
            "thresh" or "魂锁典狱长" or "锤石" => 412,
            "tristana" or "麦林炮手" or "崔丝塔娜" => 18,
            "trundle" or "巨魔之王" or "特朗德尔" => 48,
            "tryndamere" or "蛮族之王" or "泰达米尔" => 23,
            "twistedfate" or "卡牌大师" or "崔斯特" => 4,
            "twitch" or "瘟疫之源" or "图奇" => 29,
            "udyr" or "兽灵行者" or "乌迪尔" => 77,
            "urgot" or "无畏战车" or "厄加特" => 6,
            "varus" or "惩戒之箭" or "韦鲁斯" => 110,
            "vayne" or "暗夜猎手" or "薇恩" => 67,
            "veigar" or "邪恶小法师" or "维迦" => 45,
            "velkoz" or "虚空之眼" or "维克兹" => 161,
            "vex" or "愁云使者" or "薇古丝" => 711,
            "vi" or "皮城执法官" or "蔚" => 254,
            "viego" or "破败之王" or "佛耶戈" => 234,
            "viktor" or "奥术先驱" or "维克托" => 112,
            "vladimir" or "猩红收割者" or "弗拉基米尔" => 8,
            "volibear" or "不灭狂雷" or "沃利贝尔" => 106,
            "warwick" or "祖安怒兽" or "沃里克" => 19,
            "xayah" or "逆羽" or "霞" => 498,
            "xerath" or "远古巫灵" or "泽拉斯" => 101,
            "xinzhao" or "德邦总管" or "赵信" => 5,
            "yasuo" or "疾风剑豪" or "亚索" => 157,
            "yone" or "封魔剑魂" or "永恩" => 777,
            "yorick" or "牧魂人" or "约里克" => 83,
            "yunara" or "不破之誓" or "芸阿娜" => 804,
            "yuumi" or "魔法猫咪" or "悠米" => 350,
            "zaahen" or "不落魔锋" or "亚恒" => 904,
            "zac" or "生化魔人" or "扎克" => 154,
            "zed" or "影流之主" or "劫" => 238,
            "zeri" or "祖安花火" or "泽丽" => 221,
            "ziggs" or "爆破鬼才" or "吉格斯" => 115,
            "zilean" or "时光守护者" or "基兰" => 26,
            "zoe" or "暮光星灵" or "佐伊" => 142,
            "zyra" or "荆棘之兴" or "婕拉" => 143,
            _ => null
        };
    }

    // https://static.developer.riotgames.com/docs/lol/riotgames.pem
    private const string RiotRootPem = """
-----BEGIN CERTIFICATE-----
MIIEIDCCAwgCCQDJC+QAdVx4UDANBgkqhkiG9w0BAQUFADCB0TELMAkGA1UEBhMC
VVMxEzARBgNVBAgTCkNhbGlmb3JuaWExFTATBgNVBAcTDFNhbnRhIE1vbmljYTET
MBEGA1UEChMKUmlvdCBHYW1lczEdMBsGA1UECxMUTG9MIEdhbWUgRW5naW5lZXJp
bmcxMzAxBgNVBAMTKkxvTCBHYW1lIEVuZ2luZWVyaW5nIENlcnRpZmljYXRlIEF1
dGhvcml0eTEtMCsGCSqGSIb3DQEJARYeZ2FtZXRlY2hub2xvZ2llc0ByaW90Z2Ft
ZXMuY29tMB4XDTEzMTIwNDAwNDgzOVoXDTQzMTEyNzAwNDgzOVowgdExCzAJBgNV
BAYTAlVTMRMwEQYDVQQIEwpDYWxpZm9ybmlhMRUwEwYDVQQHEwxTYW50YSBNb25p
Y2ExEzARBgNVBAoTClJpb3QgR2FtZXMxHTAbBgNVBAsTFExvTCBHYW1lIEVuZ2lu
ZWVyaW5nMTMwMQYDVQQDEypMb0wgR2FtZSBFbmdpbmVlcmluZyBDZXJ0aWZpY2F0
ZSBBdXRob3JpdHkxLTArBgkqhkiG9w0BCQEWHmdhbWV0ZWNobm9sb2dpZXNAcmlv
dGdhbWVzLmNvbTCCASIwDQYJKoZIhvcNAQEBBQADggEPADCCAQoCggEBAKoJemF/
6PNG3GRJGbjzImTdOo1OJRDI7noRwJgDqkaJFkwv0X8aPUGbZSUzUO23cQcCgpYj
21ygzKu5dtCN2EcQVVpNtyPuM2V4eEGr1woodzALtufL3Nlyh6g5jKKuDIfeUBHv
JNyQf2h3Uha16lnrXmz9o9wsX/jf+jUAljBJqsMeACOpXfuZy+YKUCxSPOZaYTLC
y+0GQfiT431pJHBQlrXAUwzOmaJPQ7M6mLfsnpHibSkxUfMfHROaYCZ/sbWKl3lr
ZA9DbwaKKfS1Iw0ucAeDudyuqb4JntGU/W0aboKA0c3YB02mxAM4oDnqseuKV/CX
8SQAiaXnYotuNXMCAwEAATANBgkqhkiG9w0BAQUFAAOCAQEAf3KPmddqEqqC8iLs
lcd0euC4F5+USp9YsrZ3WuOzHqVxTtX3hR1scdlDXNvrsebQZUqwGdZGMS16ln3k
WObw7BbhU89tDNCN7Lt/IjT4MGRYRE+TmRc5EeIXxHkQ78bQqbmAI3GsW+7kJsoO
q3DdeE+M+BUJrhWorsAQCgUyZO166SAtKXKLIcxa+ddC49NvMQPJyzm3V+2b1roP
SvD2WV8gRYUnGmy/N0+u6ANq5EsbhZ548zZc+BI4upsWChTLyxt2RxR7+uGlS1+5
EcGfKZ+g024k/J32XP4hdho7WYAS2xMiV83CfLR/MNi8oSMaVQTdKD8cpgiWJk3L
XWehWA==
-----END CERTIFICATE-----
""";
}
