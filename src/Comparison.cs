namespace HexAram;

internal sealed record Hero(int Id, string Name, string Title, int Games, int Wins,
    string[][] Builds, Dictionary<int,int[]> Stats, Equipment[]? Destiny = null);
internal sealed record Equipment(string Name, int Games, int Wins);
internal sealed record Augment(int Id, string Name, string Rarity, string? Tip=null);
// Legacy JSON stores [samples, wins]. The 101 feed supplies [samples, win_bp]
// for both hero pairs and its own all-champion table, never exact pair wins.
internal sealed record Snapshot(string Patch, string Through, int Matches, Hero[] Heroes, Augment[] Augments,
    [property: System.Text.Json.Serialization.JsonIgnore] Dictionary<int,int[]>? PublishedTotals=null);
internal sealed record Rate(Augment? Card, int Games, int Rank, int Total, string Tip)
{
    public const int MinimumGames = 3000;
    public bool Reliable => Games >= MinimumGames;
}
internal sealed record Comparison(Hero Hero, Rate[] Rates, int Best, string Basis)
{
    public string Key => Hero.Id + ":" + string.Join(",", Rates.Select(r=> r.Card?.Id ?? -1));
    public string[] Builds => Hero.Builds.FirstOrDefault() ?? [];
}
internal sealed class Library
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public readonly Snapshot Data;
    public bool External => SourcePath!=null;
    public bool Tencent => Data.PublishedTotals!=null;
    public string Origin => Tencent?"腾讯 101":External?"外部数据":"内置数据";
    public readonly string? SourcePath;
    public readonly string? ImportError;
    public readonly Dictionary<int,Hero> Heroes;
    public readonly Dictionary<int,Augment> Cards;
    public readonly Hero Aggregate;
    private readonly Dictionary<string,Augment> _byText;
    private readonly Dictionary<string,Augment> _unique;
    private readonly Dictionary<int,string> _tips;
    public Library(string? databasePath=null,string? packagedPath=null)
    {
        using var s = typeof(Library).Assembly.GetManifestResourceStream("stats.json")!;
        using var labels = typeof(Library).Assembly.GetManifestResourceStream("tips.json");
        _tips = labels==null ? new() : JsonSerializer.Deserialize<Dictionary<int,string>>(labels,Json)!;
        var bundled=JsonSerializer.Deserialize<Snapshot>(s, Json)!;
        Data=bundled;
        foreach (var path in new[]{databasePath,packagedPath})
        {
            if (path==null) continue;
            bool sqlite=Path.GetExtension(path).Equals(".sqlite",StringComparison.OrdinalIgnoreCase);
            try
            {
                Data=sqlite ? TencentDatabase.Read(path) : DatabaseFile.Read(path);
                SourcePath=path;
                break;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            { if (path==packagedPath) ImportError??="随附的腾讯数据库缺失"; }
            catch (InvalidDataException e) { ImportError??=e.Message; }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            { ImportError??="系统 SQLite 组件不可用"; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
                or InvalidOperationException or ArgumentException or FormatException or OverflowException)
            { ImportError??=sqlite?"SQLite 数据库不可读":"文件不可读或 JSON 格式错误"; }
        }
        if (External)
        {
            var original=bundled.Augments.ToDictionary(a=>a.Id,a=>a.Name);
            original[1337]="尊我为王";
            foreach (var card in Data.Augments)
            {
                if (card.Tip!=null) _tips[card.Id]=card.Tip;
                else if (original.GetValueOrDefault(card.Id)!=card.Name) _tips.Remove(card.Id);
            }
        }
        Heroes = Data.Heroes.ToDictionary(h=>h.Id);
        Cards = Data.Augments.ToDictionary(h=>h.Id);
        _byText = Data.Augments.ToDictionary(a=>a.Name);
        _unique = Data.Augments.GroupBy(a=>Clean(a.Name)).Where(g=>g.Count()==1)
            .ToDictionary(g=>g.Key, g=>g.First());
        Aggregate = new(0, "全英雄", "未读取到英雄", 0, 0, [], Data.PublishedTotals??SumHoldings());
    }

    private Dictionary<int,int[]> SumHoldings()
    {
        var sums=new Dictionary<int,int[]>();
        foreach (var hero in Heroes.Values)
        foreach (var (id,pair) in hero.Stats)
        {
            if (!sums.TryGetValue(id, out var arr)) sums[id] = arr = [0,0];
            arr[0] += pair[0];
            arr[1] += pair[1];
        }
        return sums;
    }

    private static string Clean(string text) => new(text.Normalize(NormalizationForm.FormKC)
        .Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    // Short titles and ambiguous names require an exact match. A fuzzy reading
    // can fill a slot only after two independent exact anchors establish the hand.
    public (Augment? Card, bool Exact) Recognize(string text)
    {
        var raw = string.Concat(text.Where(c=>!char.IsWhiteSpace(c))).Replace('!', '！').Replace(':','：');
        if (_byText.TryGetValue(raw, out var a)) return (a,true);
        var key = Clean(raw);
        if (key.Length < 2) return (null,false);
        if (_unique.TryGetValue(key, out a)) return (a,true);
        if (key.Length < 4 || key.Length > 12) return (null,false);
        Augment? match = null;
        foreach (var (name, candidate) in _unique)
        {
            if (name.Length != key.Length) continue;
            int misses = 0;
            for (int i=0; i<key.Length && misses<2; i++) if (key[i] != name[i]) misses++;
            if (misses != 1) continue;
            if (match != null) return (null,false);
            match = candidate;
        }
        return (match,false);
    }
    public Comparison Compare(Hero hero, IEnumerable<int> ids)
    {
        // For 101, equally published values must tie even when sample counts
        // differ. JSON v1 continues to compare exact ratios without rounding.
        Rate[] rates = ids.Select(id=>{
            if (!Cards.TryGetValue(id,out var a)) return new Rate(null,0,0,0,"请核对卡名");
            var hint=_tips.GetValueOrDefault(id)??"查看卡牌说明";
            if (!hero.Stats.TryGetValue(id,out var g)) return new Rate(a,0,0,0,hint);
            if (g[0]<Rate.MinimumGames) return new Rate(a,g[0],0,0,hint);
            int rank=1, total=0;
            foreach (var (otherId, pair) in hero.Stats)
            {
                if (pair[0]<Rate.MinimumGames || Cards[otherId].Rarity!=a.Rarity) continue;
                total++;
                if (Tencent ? pair[1]>g[1] : (long)pair[1]*g[0] > (long)g[1]*pair[0]) rank++;
            }
            return new Rate(a,g[0],rank,total,hint);
        }).ToArray();
        var sorted = rates.Select((rate,index)=>(rate,index)).Where(p=>p.rate.Reliable)
            .OrderBy(p=>p.rate.Rank).ToArray();
        bool tied = sorted.Length>=2 && sorted[0].rate.Rank==sorted[1].rate.Rank;
        bool mixed=rates.Where(r=>r.Card!=null).Select(r=>r.Card!.Rarity).Distinct().Count()>1;
        var best = sorted.Length < 2 || tied || mixed ? -1 : sorted[0].index;
        string basis = hero.Id==0 ? "全英雄" : hero.Name;
        return new(hero,rates,best,basis);
    }
}

internal sealed record Reading(string Text, double X, double Y);
internal sealed record Response(Reading[]? Lines, string? Error, string? Scene=null, string[]? Fingerprints=null);
internal sealed record Hand(int[] Ids, bool[] Uncertain)
{
    public static double[] Centers(int count) => count==4 ? [.212, .404, .596, .788] : [.315, .5, .685];
    public static int GuideWidth(int width, int height) => Math.Min(width, (int)Math.Round(height*16.0/9));
    public string Key => string.Join(",",Ids);
    public static Hand? FromLines(Library library, Reading[] lines, int width, int height, int? knownLayout=null)
    {
        double scale = (double)width / GuideWidth(width,height);
        Hand? result = null;
        int top = 0;
        foreach (int count in knownLayout.HasValue ? new[]{knownLayout.Value} : new[]{3,4})
        {
            var centers = Centers(count);
            int[] found = new int[count];
            bool[] fuzzy = new bool[count];
            var fits = new double[count];
            for (int i=0; i<count; i++)
            {
                double x = centers[i];
                var parts = lines.Where(l=>!string.IsNullOrWhiteSpace(l.Text) &&
                    Math.Abs(l.Y-.399)<.032 && Math.Abs((l.X-.5)*scale+.5-x)<.072).OrderBy(l=>l.X).ToArray();
                var reads = parts.AsEnumerable();
                if (parts.Length>=2)
                    reads = reads.Append(new Reading(string.Concat(parts.Select(p=>p.Text)),parts.Average(p=>p.X),parts.Average(p=>p.Y)));
                foreach (var line in reads)
                {
                    double dist = Math.Abs((line.X-.5)*scale+.5-x);
                    if (dist>.051) continue;
                    var (card,exact) = library.Recognize(line.Text);
                    if (card==null) continue;
                    double quality = (exact?2:1)-dist*5;
                    if (quality<=fits[i]) continue;
                    found[i]=card.Id;
                    fits[i]=quality;
                    fuzzy[i]=!exact;
                }
            }
            int hits = found.Count(v=>v>0);
            // Sparse reads can veto a cached card, never acquire a new hand.
            if (knownLayout.HasValue) return new(found,fuzzy);
            if (hits < count-1 || found.Where(v=>v>0).Distinct().Count()!=hits) continue;
            int exacts = hits-fuzzy.Count(v=>v);
            if (exacts<2) continue;
            int rank = exacts*3+hits;
            if (rank>top) {top=rank; result=new(found,fuzzy);}
        }
        return result;
    }
}

// Require two identical frames to avoid displaying stale data during a reroll.
// Incomplete frames never inherit an old card's ID.
internal sealed class Stability
{
    private string? _previous;
    public Hand? Next(Hand? observation)
    {
        bool stable = observation!=null && observation.Key==_previous;
        _previous=observation?.Key;
        return stable ? observation : null;
    }
}
