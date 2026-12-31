using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using HexAram;

// Run offline with dotnet run --project tools/tests/GameClient.Tests
int checks = 0;
void Check(string label, bool valid)
{
    if (!valid) throw new Exception(label);
    checks++;
}

void Expect(string label, int? expected, string json)
{
    using var doc = JsonDocument.Parse(json);
    var value = GameClient.ResolveHero(doc.RootElement);
    Check($"{label}: expected {expected}, got {value}", value == expected);
}

Expect("Riot ID outranks name", 897, """
    {"activePlayer":{"summonerName":"Test","riotId":"Test#EUW"},
     "allPlayers":[{"summonerName":"Test","championName":"Ahri"},
                   {"riotIdGameName":"Test","riotIdTagLine":"euw","rawChampionName":"game_character_displayname_KSante"}]}
    """);
Expect("same name different tag", null, """
    {"activePlayer":{"summonerName":"Test","riotId":"Test#UK"},
     "allPlayers":[{"summonerName":"Test","riotId":"Test#CN","championName":"Annie"}]}
    """);
Expect("ambiguous legacy identity", null, """
    {"activePlayer":{"summonerName":"Test"},
     "allPlayers":[{"summonerName":"Test","championName":"Jinx"},{"summonerName":"Test","championName":"Ahri"}]}
    """);
Expect("legacy Chinese", 103, """
    {"activePlayer":{"summonerName":"测试"},"allPlayers":[null,{"summonerName":"测试","championName":"九尾妖狐"}]}
    """);
Expect("mixed client", 222, """
    {"activePlayer":{"riotId":"测试#CN"},"allPlayers":[{"summonerName":"测试","championName":"金克丝"}]}
    """);
Expect("tag in summoner name", 222, """
    {"activePlayer":{"summonerName":"测试#CN"},"allPlayers":[{"riotId":"测试#EU","championName":"Lux"},
    {"riotId":"测试#CN","championName":"金克丝"}]}
    """);
Expect("untagged riot ID", 222, """
    {"activePlayer":{"riotId":"测试"},"allPlayers":[{"riotIdGameName":"测试","championName":"金克丝"}]}
    """);
Expect("no champion", null, """{"activePlayer":{"riotId":"测试#CN"},"allPlayers":[]}""");
Expect("new champion numeric", 9999, """{"activePlayer":{"championId":9999}}""");
Expect("numeric string", 157, """{"activePlayer":{"championID":"157"}}""");
Expect("invalid numeric", null, """{"activePlayer":{"championId":-1}}""");
Expect("prefer raw", 62, """{"activePlayer":{"rawChampionName":"game_character_displayname_MonkeyKing","championName":"이지"}}""");
Expect("alias", 62, """{"activePlayer":{"championName":"Wukong"}}""");
Expect("fallback", 145, """{"activePlayer":{"rawChampionName":"unknown","championName":"Kai’Sa"}}""");
Expect("future unknown", null, """{"activePlayer":{"championName":"unknown"}}""");
Expect("null", null, "null");
Expect("malformed player", null, """{"activePlayer":[],"allPlayers":[0]}""");
Expect("spectator", null, """{"allPlayers":[{"championName":"Lux"}]}""");
using var handler = GameClient.CreateHandler();
Check("local connection", !handler.UseProxy && !handler.AllowAutoRedirect && !handler.UseCookies);
var policy = handler.SslOptions.CertificateChainPolicy;
Check("private Riot root", policy?.TrustMode == X509ChainTrustMode.CustomRootTrust &&
    policy.CustomTrustStore.Count == 1 &&
    policy.CustomTrustStore[0].Subject.Contains("LoL Game Engineering Certificate Authority") &&
    policy.DisableCertificateDownloads && handler.SslOptions.RemoteCertificateValidationCallback == null);
Check("cancelled request", await GameClient.HeroIdAsync(new CancellationToken(true)) is null);
Check("safe bounds", await Task.Run(() => GameClient.TryGetGame(out var r)
    ? r.Width > 0 && r.Height > 0 : r.IsEmpty));
Console.WriteLine($"{checks} offline checks passed");
