using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;

internal sealed class Stub : HttpMessageHandler
{
    public string Phase="ChampSelect",Custom="false",Change="",Backups="";
    public int Queue=2400, SelectionQueue=0, Hero=1, Account=44, Reads=0, Writes=0, Flows=0;
    public bool OfflineLogin=false, MutatePages=false, RejectWrite=false, LostData=false, EmptyReadback=false, BackupReady=false;
    public string? Raw=null;
    public JsonObject Pages = JsonNode.Parse("""
        {"accountId":44,"timestamp":567890,"extras":{"retain":[true,1,null,1234567890123456789]},
         "itemSets":[{"uid":"user","title":"My set","blocks":[{"items":[]}],"extra":"保留"}]}
        """)!.AsObject();
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var uri = request.RequestUri!;
        if (uri.GetLeftPart(UriPartial.Authority)!="https://127.0.0.1:1" || request.Headers.Authorization!=null)
            throw new Exception("Unexpected target");
        HttpResponseMessage Reply(string value,HttpStatusCode code=HttpStatusCode.OK) => new(code){Content=new StringContent(value)};
        bool Changed(string field)=>Flows>=2 && Change==field;
        if (request.Method == HttpMethod.Get)
        {
            switch (uri.AbsolutePath)
            {
                case "/lol-gameflow/v1/session":
                    Flows++;
                    return Reply(JsonSerializer.Serialize(new {phase=Changed("phase")?"Lobby":Phase,
                        gameData=new{gameId=Changed("game")?64:63,queue=new{id=Changed("queue")?450:Queue},
                            isCustomGame=JsonNode.Parse(Custom)}}));
                case "/lol-champ-select/v1/session":
                    return Reply(JsonSerializer.Serialize(new{queueId=SelectionQueue,localPlayerCellId=0,
                        myTeam=new[]{new{cellId=1,championId=103},new{cellId=0,championId=Changed("hero")?10:Hero}}}));
                case "/lol-summoner/v1/current-summoner":
                    if (OfflineLogin) return Reply("fixture",HttpStatusCode.Unauthorized);
                    return Reply(JsonSerializer.Serialize(new{accountId=Changed("account")?33:Account,summonerId=Changed("summoner")?8:7}));
                case "/lol-item-sets/v1/item-sets/7/sets":
                    Reads++;
                    if (MutatePages && Reads==2) Pages["timestamp"]=567891;
                    if (EmptyReadback && Writes>0) return Reply("");
                    return Reply(Raw??Pages.ToJsonString());
            }
        }
        if (request.Method==HttpMethod.Put && uri.AbsolutePath=="/lol-item-sets/v1/item-sets/7/sets")
        {
            Writes++;
            BackupReady=Directory.Exists(Backups) && Directory.GetFiles(Backups).Length==Writes;
            if (RejectWrite) return Reply("fixture",HttpStatusCode.Forbidden);
            Pages=JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
            if (LostData) Pages["itemSets"]![0]!["title"]="server changed this";
            return Reply("",HttpStatusCode.NoContent);
        }
        throw new Exception("Unexpected simulated endpoint");
    }
}
