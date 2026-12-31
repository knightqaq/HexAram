global using System.Text;
global using System.Text.Json;
using System.Buffers.Binary;
using System.Diagnostics;
using HexAram;

// dotnet run --project tools/tests/Comparison.Tests [-- --ocr D:\HexAram]
// Optional OCR reads only the PNG fixtures specified below, never the desktop.
var library = new Library();
int checks = 0, failures = 0;
void Check(string label, bool success)
{
    checks++;
    if (success) return;
    failures++;
    Console.Error.WriteLine($"FAIL {label}");
}

Check("metadata", library.Heroes.Count == 173 && library.Cards.Count == 238);
// The startup boundary is tested with temporary files, never the user's database.
var importDir=Directory.CreateTempSubdirectory("hexaram-stats-");
try
{
    string dbFile=Path.Combine(importDir.FullName,"database.json");
    Check("absent file uses built-in",new Library(dbFile) is { External:false,ImportError:null });
    using (var bundled=typeof(Library).Assembly.GetManifestResourceStream("stats.json")!)
    using (var copy=File.Create(dbFile)) bundled.CopyTo(copy);
    var copyDb=new Library(dbFile);
    Check("bundled stats round trip",copyDb.External && copyDb.Cards.Count==238 && copyDb.Heroes.Count==173
        && copyDb.Compare(copyDb.Heroes[63],[1045]).Rates[0].Rank==1);
    const string payload="""
        {"schemaVersion":1,"patch":"17.1","through":"2027-01-04",
         "heroes":[{"id":10001,"name":"示例英雄","stats":{"1045":[8000,4000],"9002":[5000,3000]}}],
         "augments":[{"id":1045,"name":"示例甲","rarity":"gold"},
                     {"id":9002,"name":"示例乙","rarity":"gold","tip":"示例短签"}]}
        """;
    File.WriteAllText(dbFile,payload);
    var external=new Library(dbFile);
    Check("custom dataset without baked-in IDs",external.External && external.Heroes.Count==1 &&
        external.Recognize("示例乙").Card?.Id==9002 && !external.Cards.ContainsKey(1048));
    Check("updated rankings and no old labels",external.Compare(external.Aggregate,[1045,9002]).Rates is
        [{Rank:2,Tip:"查看卡牌说明"},{Rank:1,Tip:"示例短签"}]);
    foreach (var broken in new[]{payload[..^1],"null","{}",
        payload.Replace("Version\":1","Version\":2"),
        payload.Replace("17.1\",","17.1\",\"patch\":\"2\","),
        payload.Replace("2027-01-04","2027-02-31"),payload.Replace("9002\":[","1234\":["),
        payload.Replace("9002\":[","09002\":["),payload.Replace("示例乙","示例甲"),
        payload.Replace("9002","1045"),payload.Replace("gold","unknown"),payload.Replace("8000,4000","1,2"),
        payload.Replace("8000,4000","8000"),payload.Replace("8000,4000","-1,0"),
        payload.Replace("8000,4000","8000,4000,0"),payload.Replace("[5000,3000]","null"),
        payload.Replace("示例英雄",""),payload.Replace("示例甲","  ")})
    {
        File.WriteAllText(dbFile,broken);
        var fallback=new Library(dbFile);
        Check("invalid snapshot reverts without modifying file",!fallback.External && fallback.ImportError!=null &&
            fallback.Cards.Count==238 && File.ReadAllText(dbFile)==broken);
    }
    using (var oversized=File.Create(dbFile)) oversized.SetLength(16*1024*1024+1);
    Check("bounded input",new Library(dbFile) is {External:false,ImportError:not null});
}
finally { importDir.Delete(true); }
var catalog=GearCatalog.Load();
Check("gear version",catalog.Patch==library.Data.Patch && catalog.Heroes.Count==library.Heroes.Count);
foreach (var h in library.Heroes.Values)
{
    var plan=catalog.Heroes[h.Id];
    using var json=JsonDocument.Parse(plan.ToItemSet(h,"unit-test"));
    var page=json.RootElement;
    var groups=page.GetProperty("blocks");
    Check($"gear structure {h.Name}",page.GetProperty("uid").GetString()=="unit-test"
        && page.GetProperty("associatedMaps")[0].GetInt32()==12
        && page.GetProperty("associatedChampions")[0].GetInt32()==h.Id
        && page.GetProperty("title").GetString()=="HexAram · "+h.Name && groups.GetArrayLength()==4);
    var expectedGroups=new[]{plan.Starter,plan.Boots,plan.Full,plan.Options};
    Check($"gear counts {h.Name}",plan.Full.Distinct().Count()==6 && plan.Full[^1]==plan.Boots[0]
        && plan.CoreCount==3 && plan.Options.Length==3 && plan.Boots.Length==3 && plan.Starter.Length>0);
    for(int i=0;i<4;i++)
    {
        var actual=groups[i].GetProperty("items").EnumerateArray()
            .SelectMany(item=>Enumerable.Repeat(int.Parse(item.GetProperty("id").GetString()!),item.GetProperty("count").GetInt32()));
        Check($"gear IDs {h.Name} block {i}",actual.SequenceEqual(expectedGroups[i])
            && expectedGroups[i].All(id=>!string.IsNullOrWhiteSpace(catalog.Items[id])));
    }
}
var auto=new SelectionImport();
auto.Observe(0);auto.Observe(0);
Check("no auto without a hero",!auto.ShouldImport);
auto.Observe(63);auto.Observe(1);
Check("skip unstable champion",!auto.ShouldImport);
auto.Observe(1);
Check("stable champion ready",auto.ShouldImport);
auto.MarkAttempted();auto.Observe(1);
Check("no repeated auto attempts",!auto.ShouldImport);
auto.Observe(63);auto.Observe(63);
Check("rearm on swap",auto.ShouldImport);
auto.MarkAttempted();auto.Observe(0);auto.Observe(63);auto.Observe(63);
Check("new session same hero",auto.ShouldImport);
var annie = library.Heroes[1];
Check("hero", annie.Name == "安妮" && annie.Title == "黑暗之女");
Check("build order", annie.Builds[0].SequenceEqual(["残疫", "瑞莱的冰晶节杖", "兰德里的折磨"]));
Check("card", library.Cards[1048].Name == "珠光护手");
Check("all canonical names", library.Cards.Values.All(c => library.Recognize(c.Name) == (c, true)));
Check("OCR whitespace", library.Recognize(" 珠 光  护 手 ") == (library.Cards[1048], true));
Check("OCR punctuation", library.Recognize("小蜜蜂!!!") == (library.Cards[3086], true));
Check("reject short fuzzy", library.Recognize("尤里狗").Card is null);
Check("one glyph", library.Recognize("炼狱导冒") == (library.Cards[1045], false));
// Patch 16.24 reference values independently calculated from stats.json with BigInt.
var comparison = library.Compare(annie, [1045,1048,1030]);
Check("sample", comparison.Rates[0] is { Games:81846, Reliable:true });
Check("ranks include unoffered cards", comparison.Rates is
    [{Rank:7,Total:36},{Rank:18,Total:36},{Rank:4,Total:36}]);
Check("best in hand", comparison.Best == 2 && comparison.Rates[2].Card?.Id == 1030);
Check("slot is preserved", library.Compare(annie,[1030,1048,1045]).Best == 0);
Check("rate outranks larger sample", library.Compare(annie,[1048,1045,1195]).Best == 1);
var missing = library.Compare(annie,[1328,0,1030]);
Check("missing and unknown", missing.Best == -1 && missing.Rates is
    [{Rank:0,Games:0},{Rank:0,Card:null},{Rank:4,Total:36}]);
Check("unknown slot does not invent a tier", library.Compare(annie,[1048,0,1045]).Best == 2);
Check("known tier with no sample blocks mixed recommendation", library.Compare(annie,[1045,1328,1030]).Best == -1);
var aggregate = library.Compare(library.Aggregate,[1030,1045,1048]);
Check("aggregate fallback", aggregate.Basis == "全英雄");
Check("pooled, not an average of hero ranks", aggregate.Best == 1 && aggregate.Rates is
    [{Rank:24,Total:71,Games:31982687},{Rank:17,Total:71,Games:13151595},{Rank:44,Total:71,Games:45553096}]);
var mixed = library.Compare(library.Aggregate,[1045,1328,1030,1007]);
Check("mixed tiers have independent ranks but no best", mixed.Best == -1 && mixed.Rates is
    [{Rank:17,Total:71},{Rank:66,Total:96},{Rank:24,Total:71},{Rank:18,Total:71}]);
var kaisa = library.Compare(library.Heroes[145],[1001,1004,1030,1045]);
Check("hero specific ranks", kaisa.Best == 1 && kaisa.Rates is
    [{Rank:0,Games:1},{Rank:1,Total:43},{Rank:7,Total:43},{Rank:0,Games:34}]);

var mock = annie with {Games=10000,Wins=5000,Stats=new()
{
    [1030]=[3000,1600], [1045]=[2999,2999], [1048]=[3000,1599],
    [1195]=[5000,2400], [1007]=[9000,9000], [1328]=[1500,1500]
}};
Check("threshold", library.Compare(mock,[1030,1045]).Rates is
    [{Reliable:true,Rank:1,Total:3},{Reliable:false,Rank:0}]);
Check("only one reliable", library.Compare(mock,[1030,1045,0]).Best == -1);
Check("no reliable cards", library.Compare(mock,[1045,1004,0]).Best == -1);
Check("one win separates close results", library.Compare(mock,[1030,1048,1045]).Best == 0);
Check("ignore low sample outlier", library.Compare(mock,[1195,1030,1045]).Best == 1);
Check("known low sample tier blocks mixed recommendation", library.Compare(mock,[1195,1030,1328]).Best == -1);
Check("same wins, different denominators", library.Compare(mock with
    {Stats=new(){[1195]=[5000,1500],[1030]=[3000,1500]}},[1195,1030]).Best == 1);
var ties = mock with {Stats=new()
{
    [1195]=[4000,2000], [1030]=[3000,1500], [1045]=[5000,2400], [1048]=[4000,1800]
}};
var tied = library.Compare(ties,[1195,1030,1045,1048]);
Check("equal fractions share rank and skip", tied.Best == -1 && tied.Rates is
    [{Rank:1,Total:4},{Rank:1,Total:4},{Rank:3,Total:4},{Rank:4,Total:4}]);
Check("unoffered ties do not block a unique winner", library.Compare(ties,[1048,1045,1030]).Best == 2);
var lowerTies = ties with {Stats=new()
{
    [1195]=[4000,2000], [1030]=[3000,1500], [1045]=[5000,3000], [1048]=[4000,1800]
}};
Check("candidate tie below unoffered leader", library.Compare(lowerTies,[1030,1195,1048]).Best == -1);
Check("second place tie is allowed", library.Compare(lowerTies,[1030,1195,1045]).Best == 2);
// The cross-products differ by exactly one, beyond double precision and Int32 range.
var large = mock with {Games=2100000000,Wins=1100000000,Stats=new()
{
    [1030]=[2000000001,1000000000], [1045]=[1999999999,999999999], [1048]=[2000000000,1000000000]
}};
var precise = library.Compare(large,[1045,1030]);
Check("exact large fractions", precise.Best == 1 && precise.Rates is [{Rank:3,Total:3},{Rank:2,Total:3}]);

// Check every hero and every known card against a separate decimal ordering.
foreach (var hero in library.Heroes.Values)
{
    bool valid = true;
    foreach (var tier in library.Cards.Values.GroupBy(c=>c.Rarity))
    {
        int[] ids = tier.Select(c=>c.Id).ToArray();
        var eligible = ids.Where(id=>hero.Stats.TryGetValue(id,out var pair) && pair[0]>=3000)
            .ToDictionary(id=>id,id=>(decimal)hero.Stats[id][1]/hero.Stats[id][0]);
        var ordered = eligible.Values.OrderByDescending(v=>v).ToArray();
        foreach (var handIds in ids.Chunk(4))
        {
            var board = library.Compare(hero,handIds);
            int[] expected = handIds.Select(id=>eligible.TryGetValue(id,out var fraction)
                ? Array.IndexOf(ordered,fraction)+1 : 0).ToArray();
            valid &= board.Rates.Length == handIds.Length && board.Rates.Select((r,i)=>
                r.Card?.Id == handIds[i] && r.Rank == expected[i] &&
                (expected[i] == 0 || r.Total == ordered.Length)).All(ok=>ok);
            var ranked = expected.Where(r=>r>0).Order().ToArray();
            int best = ranked.Length<2 || ranked[0]==ranked[1] ? -1 : Array.IndexOf(expected,ranked[0]);
            valid &= board.Best == best;
        }
    }
    Check($"all tiers / {hero.Name}",valid);
}

Reading[] three = [new("炼狱导管",.315,.4),new("珠光护手",.5,.4),new("尤里卡",.685,.4)];
Reading[] four = [new("炼狱导管",.212,.4),new("珠光护手",.404,.4),new("尤里卡",.596,.4),new("巨人杀手",.788,.4)];
Hand? Parse(params Reading[] lines) => Hand.FromLines(library,lines,1920,1080);
Check("blank / one anchor", Parse() is null && Parse(three[0]) is null);
Check("out of band", Parse(three.Select(c=>c with {Y=.7}).ToArray()) is null);
Check("OCR shuffled", Parse(three[2],three[0],three[1])?.Ids is [1045,1048,1030]);
Check("two of three", Parse(three[0],three[2])?.Ids is [1045,0,1030]);
Check("two of four rejected", Parse(four[0],four[2]) is null);
Check("three of four", Parse(four[3],four[0],four[2])?.Ids is [1045,0,1030,1195]);
Check("all four", Parse(four)?.Ids is [1045,1048,1030,1195]);
Check("split title", Parse(new("珠光",.48,.399),three[0],new("护手",.52,.399),three[2])?.Ids is [1045,1048,1030]);
Check("no duplicates", Parse(three[0],three[1],three[2] with {Text="珠光护手"}) is null);
var fuzzy = three[0] with {Text="炼狱导冒"};
Check("one fuzzy one exact", Parse(fuzzy,three[1]) is null);
Check("two anchors and fuzzy", Parse(fuzzy,three[1],three[2])?.Uncertain is [true,false,false]);

var stable = new Stability();
Check("wait for confirmation", stable.Next(Parse(three)) is null);
Check("locked three", stable.Next(Parse(three))?.Ids is [1045,1048,1030]);
Check("partial reroll", stable.Next(Parse(three[1],three[2])) is null);
Check("new card", stable.Next(Parse(three[0] with {Text="回归基本功"},three[1],three[2])) is null);
Check("reroll confirmed", stable.Next(Parse(three[0] with {Text="回归基本功"},three[1],three[2]))?.Ids is [1004,1048,1030]);
Check("three to four", stable.Next(Parse(four)) is null && stable.Next(Parse(four))?.Ids is [1045,1048,1030,1195]);
Check("vanish", stable.Next(null) is null);
Check("same hand after blank needs confirmation", stable.Next(Parse(four)) is null);
Check("new hand confirmed", stable.Next(Parse(four))?.Ids is [1045,1048,1030,1195]);
var tracker=new SelectionTracker();
string[] hashes=["0011001100110011","0033003300330033","1111111111111111","0000FFFF0000FFFF"];
Response Frame(Reading[] r,int n=3)=>new(r,"","present",hashes[..n]);
long clock=0;
string? Observe(Response r,int delay=200)=>tracker.Read(library,r,1920,1080,clock+=delay)?.Key;
var full=Frame(three);
var key3="1045,1048,1030";
var covered=Frame(three[1..]) with { Fingerprints=["",hashes[1],hashes[2]] };
var hidden=Frame([]);
var other=Frame([three[0] with {Text="回归基本功"},three[1],three[2]]);
var unknown=new Response([],"","unknown",[]);
Check("layout alone cannot start HUD",Observe(hidden)==null && Observe(hidden)==null);
Check("lock on two matching frames",Observe(full)==null && Observe(full)==key3);
for(int i=0;i<25;i++) Check($"hold tooltip {i}",Observe(covered)==key3);
Check("no title, same icons",Observe(hidden,1500)==key3 && Observe(hidden,1500)==key3);
Check("partial card art change ignored once",Observe(covered with {Fingerprints=hashes[1..]})==key3);
Check("icon recovery",Observe(full)==key3);
Check("short loss",Observe(unknown,900)==key3);
Check("timeout not refreshed by guesses",Observe(unknown,100)==null);
Check("fresh lock",Observe(full)==null && Observe(full)==key3);
var changedIcon=covered with {Fingerprints=[hashes[3],hashes[1],hashes[2]]};
Check("hidden reroll discards old ID",Observe(changedIcon)==key3 && Observe(changedIcon)=="0,1048,1030");
Check("relearn replacement",Observe(other)=="0,1048,1030" && Observe(other)=="1004,1048,1030");
Check("known title reroll",Observe(full)==null && Observe(full)==key3);
Check("sparse title change",Observe(Frame([other.Lines![0]]))==null);
Check("lock four",Observe(Frame(four,4))==null && Observe(Frame(four,4))=="1045,1048,1030,1195");
Check("two of four covered",Observe(Frame(four[2..],4) with {Fingerprints=["","",hashes[2],hashes[3]]},1800)=="1045,1048,1030,1195");
Check("switch layout",Observe(full)==null && Observe(full)==key3);
Check("exit clears at once",Observe(new([],"","absent",[]))==null && Observe(covered)==null);
Check("lock with missing slot",Observe(covered)=="0,1048,1030");
Check("regain missing slot",Observe(full)=="0,1048,1030" && Observe(full)==key3);
tracker.Reset();
Check("focus loss invalidates cache",Observe(hidden)==null && Observe(full)==null && Observe(full)==key3);
Check("worker error clears",Observe(new([],"OCR failed"))==null);
Check("ultrawide area", Hand.GuideWidth(3440,1440) == 2560);
foreach (var (left,top,width,height) in new[]{(-3440,-240,3440,1440),(2560,-1080,1920,1080),(0,1440,1280,720)})
{
    int guide = Math.Min(width,height*16/9);
    // HexLens converts physical pixels to client-relative normalized coordinates.
    var readings = four.Select(r => {
        var x = left + (width-guide)/2 + Math.Round(r.X*guide);
        var y = top + Math.Round(r.Y*height);
        return new Reading(r.Text,(x-left)/width,(y-top)/height);
    }).ToArray();
    Check($"screen {left},{top}", Hand.FromLines(library,readings,width,height)?.Ids is [1045,1048,1030,1195]);
}

if (args is ["--ocr" or "--tencent",var projectRoot])
    TencentChecks.Run(Path.GetFullPath(projectRoot),Check);
if (args is ["--ocr",var root])
{
    root = Path.GetFullPath(root);
    var utf8 = new UTF8Encoding(false);
    using var process = Process.Start(new ProcessStartInfo(Path.Combine(root,"tools","ocr","HexLens.exe"))
    {
        RedirectStandardInput=true, RedirectStandardOutput=true, StandardInputEncoding=utf8,
        StandardOutputEncoding=utf8, UseShellExecute=false, CreateNoWindow=true
    })!;
    try
    {
        var fixtures = new Dictionary<string,int[]>();
        foreach (string size in new[]{"1280x720","1920x1080","2560x1440","3440x1440"})
        {
            fixtures[$"frames/{size}-3.png"] = [1045,1048,1030];
            fixtures[$"frames/{size}-4.png"] = [1045,1048,1030,1195];
        }
        fixtures["frames/1920x1080-3-changed.png"] = [1004,1048,1030];
        fixtures["frames/1920x1080-4-changed.png"] = [1004,1048,1030,1195];
        fixtures["frames/1920x1080-blank.png"] = [];
        // The demo has 心灵净化, absent from patch 16.24. Never substitute a different card.
        if (File.Exists(Path.Combine(root,".qa","demo.png"))) fixtures["demo.png"] = [0,1328,1029];
        else Console.WriteLine("Optional external demo image not supplied; running synthetic fixtures.");
        foreach (var (relative,expected) in fixtures)
        {
            string file = Path.GetFullPath(Path.Combine(root,".qa",relative));
            byte[] png = new byte[24];
            using (var input = File.OpenRead(file)) input.ReadExactly(png);
            int width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
            int height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { file }));
            await process.StandardInput.FlushAsync();
            string? json = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(12));
            var response = JsonSerializer.Deserialize<Response>(json!,Library.Json)!;
            if (!string.IsNullOrEmpty(response.Error)) throw new Exception(response.Error);
            Reading[] lines = response.Lines ?? [];
            var hand = Hand.FromLines(library,lines,width,height);
            Console.WriteLine($"{relative} | {string.Join("/",lines.Select(l=>l.Text))} | {hand?.Key ?? "(none)"}");
            Check(relative,(hand?.Ids ?? []).SequenceEqual(expected));
            if (relative == "demo.png") Check("demo text",lines.OrderBy(l=>l.X).Select(x=>x.Text).SequenceEqual(["心灵净化","暴击律动","虚幻武器"]));
        }
    }
    finally
    {
        process.StandardInput.Close();
        if (!process.WaitForExit(2000)) process.Kill();
    }
}
else if (args.Length!=0 && args is not ["--tencent",_]) throw new ArgumentException("Specify --ocr or --tencent followed by the project root.");
Console.WriteLine($"{checks-failures}/{checks} checks passed");
return failures == 0 ? 0 : 1;
