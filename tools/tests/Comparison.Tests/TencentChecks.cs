using HexAram;
using System.Buffers.Binary;

internal static class TencentChecks
{
    internal static void Run(string root,Action<string,bool> check)
    {
        string path=Path.Combine(root,"data","tencent","16.24","20261230","HexAram.sqlite");
        var before=File.ReadAllBytes(path);
        var db=DatabaseFile.Open(null,path);
        if (!db.Tencent || db.ImportError!=null)
            throw new InvalidOperationException("Tencent snapshot failed to load: "+db.ImportError);
        check("snapshot",db.Data.Patch=="16.24" && db.Data.Through=="2026-12-30" && db.Heroes.Count==173
            && db.Cards.Count==235 && db.Heroes.Values.Sum(h=>h.Stats.Count)==23082);
        check("published rarities",db.Cards[2010].Rarity=="gold" && db.Cards[2078].Rarity=="prismatic");
        check("new card",db.Recognize("尊我为王").Card?.Id==1337 && db.Recognize("罪恶快感").Card?.Id==1322
            && db.Recognize("罪恶快感!").Card?.Id==3004 && !db.Cards.ContainsKey(3170));
        check("tips and canonical names",db.Compare(db.Aggregate,db.Cards.Keys).Rates.All(r=>
            r.Tip!="查看卡牌说明" && db.Recognize(r.Card!.Name).Card==r.Card));
        var gear=GearCatalog.Load();
        check("gear alignment",db.Heroes.Keys.All(id=>gear.Heroes[id].Full.Distinct().Count()==6));
        int[] sample=[1030,1045,1048,1195];
        var brand=db.Heroes[63];
        var rates=db.Compare(brand,sample);
        check("published units",brand.Stats[1045] is [2140811,5526] && rates.Best==1 &&
            rates.Rates.All(r=>r.Total==41) && rates.Rates.Select(r=>r.Rank).SequenceEqual([16,1,25,2]));
        check("published global leaderboard",db.Compare(db.Aggregate,sample).Rates.Select(r=>r.Rank)
            .SequenceEqual([24,16,44,17]));
        var tied=db.Compare(db.Heroes[7],[1062,1389,1156]);
        check("ties at published precision",tied.Best==-1 && tied.Rates.Select(r=>r.Rank).SequenceEqual([1,1,3]));
        check("missing pairs are unknown",db.Heroes.Values.All(hero=>db.Compare(hero,db.Cards.Keys.Except(hero.Stats.Keys))
            .Rates.All(r=>r is {Games:0,Rank:0,Total:0})));
        var dir=Directory.CreateTempSubdirectory("HexAram-数据库-");
        try
        {
            string copy=Path.Combine(dir.FullName,"HexAram.sqlite");
            string json=Path.Combine(dir.FullName,"database.json");
            using (var bundled=typeof(Library).Assembly.GetManifestResourceStream("stats.json")!)
            using (var file=File.Create(json)) bundled.CopyTo(file);
            var v1=DatabaseFile.Open(dir.FullName,path);
            check("legacy JSON override",v1.External && !v1.Tencent && v1.Cards.Count==238 && v1.SourcePath==json);
            File.Copy(path,copy);
            var custom=DatabaseFile.Open(dir.FullName,path);
            check("SQLite overrides v1",custom.Tencent && custom.SourcePath==copy && custom.ImportError==null);
            var invalidVersion=(byte[])before.Clone();
            BinaryPrimitives.WriteInt32BigEndian(invalidVersion.AsSpan(60),999);
            foreach (var data in new[]{invalidVersion,before[..(before.Length/2)],"bad file"u8.ToArray(),Array.Empty<byte>()})
            {
                File.WriteAllBytes(copy,data);
                var fallback=DatabaseFile.Open(dir.FullName,path);
                check("invalid override uses packaged snapshot",fallback.ImportError!=null && fallback.Tencent &&
                    fallback.SourcePath==path && data.SequenceEqual(File.ReadAllBytes(copy)));
            }
            var embedded=DatabaseFile.Open(null,copy);
            check("unreadable packaged file uses embedded data",embedded.ImportError!=null &&
                !embedded.External && !embedded.Tencent && embedded.Cards.Count==238);
        }
        finally { dir.Delete(true); }
        check("source unchanged",before.SequenceEqual(File.ReadAllBytes(path)));
        // Compared independently with SQLite window functions by ranks.test.mjs.
        string output=Path.Combine(root,".qa","tencent-ranks.csv");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using var csv=new StreamWriter(output,false,new UTF8Encoding(false));
        csv.WriteLine("hero_id,augment_id,samples,win_bp,rank,total");
        foreach(var hero in db.Heroes.Values.Append(db.Aggregate))
        {
            var board=db.Compare(hero,hero.Stats.Keys);
            foreach(var rate in board.Rates)
            {
                var id=rate.Card!.Id;
                csv.WriteLine(FormattableString.Invariant($"{hero.Id},{id},{rate.Games},{hero.Stats[id][1]},{rate.Rank},{rate.Total}"));
            }
        }
        Console.WriteLine("Tencent SQLite client results: "+output);
    }
}
