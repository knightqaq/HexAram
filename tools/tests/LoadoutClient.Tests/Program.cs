using System.Text.Json;
using System.Text.Json.Nodes;
using HexAram;

// In-memory responses only. Neither the real process locator nor a socket is used.
// dotnet run --project tools/tests/LoadoutClient.Tests -c Release
int checks = 0;
void Check(string label, bool ok)
{
    if (!ok) throw new Exception(label);
    checks++;
}

const string goodLock = "LeagueClient:42:51400:fixture:https";
Check("stable UUID",Guid.TryParseExact(LoadoutClient.OwnedUid,"D",out _));
Check("local HTTPS lock",LoadoutClient.ValidLock(goodLock.Split(':'),42,out int port) && port==51400);
foreach (var invalid in new[] {"LeagueClient:43:51400:fixture:https","LeagueClient:42:51400:fixture:http",
    "LeagueClient:42:0:fixture:https","LeagueClient:42:70000:fixture:https","LeagueClient:42:51400::https",
    "LeagueClient:42:51400:fixture:https:extra","Other:42:51400:fixture:https"})
    Check("reject invalid lock",!LoadoutClient.ValidLock(invalid.Split(':'),42,out _));

Check("exact game publishers",LoadoutClient.IsGamePublisher("Riot Games, Inc.") &&
    LoadoutClient.IsGamePublisher("TENCENT TECHNOLOGY (SHENZHEN) COMPANY LIMITED") &&
    !LoadoutClient.IsGamePublisher("Unrelated Riot Games, Inc.") && !LoadoutClient.IsGamePublisher("Riot Games Inc. Copy"));
Check("custom field casing",LoadoutClient.IsCustomGame(JsonNode.Parse("""{"IsCustomGame":true}""")) &&
    LoadoutClient.IsCustomGame(JsonNode.Parse("""{"ISCUSTOMGAME":"True"}""")) &&
    !LoadoutClient.IsCustomGame(JsonNode.Parse("""{"IsCustomGame":"FALSE"}""")) &&
    !LoadoutClient.IsCustomGame(JsonNode.Parse("""{"isCustomGame":false}""")));
Check("ambiguous explicit custom flag",LoadoutClient.IsCustomGame(JsonNode.Parse("""{"IsCustomGame":null}""")) &&
    LoadoutClient.IsCustomGame(JsonNode.Parse("""{"IsCustomGame":"unknown"}""")));

string root = Path.Combine(AppContext.BaseDirectory, "fixtures",Guid.NewGuid().ToString("N"));
string Page(int hero=1, string item="3001") => JsonSerializer.Serialize(new
{
    uid=LoadoutClient.OwnedUid, title="HexAram · "+hero,type="custom",map="any",mode="any",
    associatedMaps=new[]{12}, associatedChampions=new[]{hero},
    blocks=new[]{new{type="核心",items=new[]{new{id=item,count=1}}}}
});
LoadoutClient Create(Stub stub)
{
    stub.Backups=Path.Combine(root,Guid.NewGuid().ToString("N"));
    return new(stub,stub.Backups);
}

async Task Reject(string label, Stub stub, string? page=null, bool sent=false)
{
    using var client = Create(stub);
    bool refused = false;
    try { await client.ImportAsync(1,page??Page(),default); }
    catch (InvalidOperationException ex) { refused = !ex.Message.Contains("fixture"); }
    Check(label,refused && stub.Writes==(sent ? 1 : 0));
}

var ok = new Stub();
using (var client=Create(ok))
{
    var prep=await client.PollAsync(default);
    Check("selection",prep is {InSelect:true, HeroId:1, IsMayhem:true});
    var before = ok.Pages.DeepClone();
    await client.ImportAsync(1,Page(),default);
    Check("write only after backup and double read",ok.Writes==1 && ok.BackupReady && ok.Reads==3);
    Check("backed up original",JsonNode.DeepEquals(before,JsonNode.Parse(File.ReadAllText(Directory.GetFiles(ok.Backups).Single()))));
    Check("retained user set",JsonNode.DeepEquals(ok.Pages["itemSets"]![0],before["itemSets"]![0]));
    Check("preserved metadata",JsonNode.DeepEquals(ok.Pages["extras"],before["extras"]) &&
        JsonNode.DeepEquals(ok.Pages["timestamp"],before["timestamp"]));
    Check("new page",JsonNode.DeepEquals(ok.Pages["itemSets"]![1],JsonNode.Parse(Page())));
    await client.ImportAsync(1,Page(),default);
    Check("idempotent",ok.Writes==1 && Directory.GetFiles(ok.Backups).Length==1);
    var owned = ok.Pages["itemSets"]![1]!;
    owned["sortrank"]=42;
    owned["customMetadata"]="retained";
    owned["blocks"]![0]!["hideIfSummonerSpell"]="example";
    owned["blocks"]![0]!["items"]![0]!["tag"]="keep";
    await client.ImportAsync(1,Page(1,"3020"),default);
    owned = ok.Pages["itemSets"]![1]!;
    Check("own UID updated once",ok.Writes==2 && ok.Pages["itemSets"]!.AsArray().Count==2 &&
        owned["blocks"]![0]!["items"]![0]!["id"]!.ToString()=="3020");
    Check("preserve unknown owned fields",owned["sortrank"]!.ToString()=="42" &&
        owned["customMetadata"]!.ToString()=="retained" &&
        owned["blocks"]![0]!["hideIfSummonerSpell"]?.ToString()=="example" &&
        owned["blocks"]![0]!["items"]![0]!["tag"]?.ToString()=="keep");
}

var empty = new Stub();
empty.Pages["itemSets"]=new JsonArray();
using (var client=Create(empty))
{
    await client.ImportAsync(1,Page(),default);
    Check("explicit empty list with valid owner",empty.Writes==1 && empty.Pages["itemSets"]!.AsArray().Count==1);
}
var changed = new Stub();
using (var client=Create(changed))
{
    await client.PollAsync(default);
    changed.Account=45;
    changed.Pages["accountId"]=45;
    try { await client.ImportAsync(1,Page(),default); }
    catch (InvalidOperationException) { }
    Check("different login after poll",changed.Writes==0);
}

var existing = new Stub { Custom="\"False\"" };
var stock = JsonNode.Parse("""
    {"uid":"8aa8ecb2-a1ba-4532-bfc7-24ec9da7e5e7","title":"My saved build","type":"custom","map":"any","mode":"any",
     "associatedChampions":[42],"associatedMaps":[11,12],"sortrank":2,"startedFrom":"blank",
     "preferredItemSlots":[{"id":"3078","preferredItemSlot":3}],
     "blocks":[{"hideIfSummonerSpell":"","showIfSummonerSpell":"","type":"Boots","items":[{"id":"1001","count":1}]}]}
    """)!;
existing.Pages["itemSets"]!.AsArray().Add(stock.DeepClone());
existing.Pages["itemSets"]!.AsArray().Add(JsonNode.Parse(Page(103)));
using (var client=Create(existing))
{
    var next = JsonNode.Parse(Page())!;
    next["priority"]=true;
    next["blocks"]![0]!["recMath"]=false;
    next["blocks"]![0]!["recSteps"]=false;
    next["preferredItemSlots"]=new JsonArray();
    await client.ImportAsync(1,next.ToJsonString(),default);
    var sets = existing.Pages["itemSets"]!.AsArray();
    Check("stock item set unchanged",JsonNode.DeepEquals(stock,sets[1]));
    Check("switch champions under stable UID",sets.Count==3 && sets[2]!["associatedChampions"]![0]!.ToString()=="1" &&
        sets[2]!["uid"]!.ToString()==LoadoutClient.OwnedUid && existing.Writes==1);
    Check("file-only flags not sent",sets[2]!["priority"]==null && sets[2]!["blocks"]![0]!["recMath"]==null);
}
var custom = new Stub();
var previous = JsonNode.Parse(Page())!;
previous["blocks"]![0]!["items"]!.AsArray().Add(JsonNode.Parse("""{"id":"2003","count":2,"customNote":"retained"}"""));
custom.Pages["itemSets"]!.AsArray().Add(previous);
await Reject("never drop unknown fields when shrinking",custom);
var paused = new Stub { Phase="Lobby" };
using (var client=Create(paused))
    Check("zero in lobby",await client.PollAsync(default) is { InSelect:false, HeroId:0, IsMayhem:false });
foreach (var queue in new[]{0,450,420,2401})
{
    using var client=Create(new Stub{Queue=queue});
    Check($"queue {queue}",!(await client.PollAsync(default)).IsMayhem);
}
foreach (var marker in new[]{"true","\"True\"","\"TRUE\"","1"})
    await Reject("custom "+marker,new Stub{Custom=marker});
await Reject("non-Mayhem",new Stub{Queue=450});
await Reject("unconfirmed mode",new Stub{Queue=0});
await Reject("contradictory queue",new Stub{SelectionQueue=450});
await Reject("lobby",new Stub{Phase="Lobby"});
await Reject("not selected",new Stub{Hero=0});
await Reject("other champion",new Stub{Hero=22});
await Reject("missing account",new Stub{Account=0});
await Reject("login endpoint error",new Stub{OfflineLogin=true});
await Reject("other owner",new Stub{Account=33});
await Reject("wrong page champion",new Stub(),Page(22));
await Reject("wrong page uid",new Stub(),Page().Replace(LoadoutClient.OwnedUid,"somebody"));
await Reject("empty items",new Stub(),Page(1,""));
await Reject("empty body",new Stub{Raw=""});
await Reject("missing page list",new Stub{Raw="{}"});
await Reject("null list",new Stub{Raw="""{"accountId":44,"itemSets":null}"""});
await Reject("no account",new Stub{Raw="""{"itemSets":[]}"""});
await Reject("login error structure",new Stub{Raw="""{"accountId":44,"errorCode":"LOGIN","itemSets":[]}"""});
await Reject("duplicate fields",new Stub{Raw="""{"accountId":44,"itemSets":[],"itemSets":[]}"""});
await Reject("wrong type",new Stub{Raw="[]"});
await Reject("invalid json",new Stub{Raw="{"});
await Reject("empty entry",new Stub{Raw="""{"accountId":44,"itemSets":[null]}"""});
await Reject("reserved uid with unrelated title",new Stub{Raw=$$"""{"accountId":44,"itemSets":[{"uid":"{{LoadoutClient.OwnedUid}}","title":"Personal"}]}"""});
await Reject("duplicate owned uid",new Stub{Raw=$$"""{"accountId":44,"itemSets":[{{Page()}},{{Page()}}]}"""});
await Reject("unrelated same title",new Stub{Raw=$$"""{"accountId":44,"itemSets":[{{Page().Replace(LoadoutClient.OwnedUid,"other")}}]}"""});
await Reject("equipment changed",new Stub{MutatePages=true});
await Reject("game changed",new Stub{Change="game"});
await Reject("champion changed",new Stub{Change="hero"});
await Reject("queue changed",new Stub{Change="queue"});
await Reject("login changed",new Stub{Change="account"});
await Reject("summoner changed",new Stub{Change="summoner"});
await Reject("phase changed",new Stub{Change="phase"});
await Reject("write rejected",new Stub{RejectWrite=true},sent:true);
await Reject("server lost data",new Stub{LostData=true},sent:true);
await Reject("read back empty",new Stub{EmptyReadback=true},sent:true);
var blocked = new Stub();
Directory.CreateDirectory(root);
blocked.Backups = Path.Combine(root,"not-a-directory");
File.WriteAllText(blocked.Backups,"fixture");
using (var client=new LoadoutClient(blocked,blocked.Backups))
{
    try { await client.ImportAsync(1,Page(),default); }
    catch (InvalidOperationException) { }
    Check("failed backup blocks write",blocked.Writes==0);
}
Console.WriteLine($"{checks} offline loadout checks passed");
