using System.Globalization;

namespace HexAram;

// Read one local snapshot at startup. Prefer a user-supplied SQLite file,
// accept the original JSON interface, and never merge statistics across dates.
internal static class DatabaseFile
{
    public static string UserFolder=>Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"HexAram");
    public static string Packaged=>Path.Combine(AppContext.BaseDirectory,"data","HexAram.sqlite");

    public static Library Open(string? userFolder,string packaged)
    {
        string? custom=null;
        if (userFolder!=null)
        {
            var sqlite=Path.Combine(userFolder,"HexAram.sqlite");
            var json=Path.Combine(userFolder,"database.json");
            custom=File.Exists(sqlite)?sqlite:File.Exists(json)?json:null;
        }
        return new Library(custom,packaged);
    }

    public static Snapshot Read(string path)
    {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        Require(file.Length is >0 and <=16*1024*1024,"文件为空或超过 16 MiB");
        using var document=JsonDocument.Parse(file,new JsonDocumentOptions{MaxDepth=16});
        var root=document.RootElement;
        UniqueKeys(root);
        Require(root.ValueKind==JsonValueKind.Object &&
            (!root.TryGetProperty("schemaVersion",out var v) ||
             v.ValueKind==JsonValueKind.Number && v.TryGetInt32(out var version) && version==1),
             "仅支持 schemaVersion 1");
        var data=root.Deserialize<Snapshot>(new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase})
            ?? throw new InvalidDataException("缺少数据");
        Require(Label(data.Patch,24) && DateOnly.TryParseExact(data.Through,"yyyy-MM-dd",
            CultureInfo.InvariantCulture,DateTimeStyles.None,out _) && data.Matches>=0,"版本、统计日期或场次无效");
        Require(data.Augments is {Length:>0} && data.Heroes is {Length:>0},"缺少英雄或符文");
        var cards=new HashSet<int>();
        var names=new HashSet<string>();
        foreach (var a in data.Augments)
        {
            Require(a!=null && a.Id>0 && cards.Add(a.Id) && Label(a.Name,64) && names.Add(a.Name) &&
                a.Rarity is "silver" or "gold" or "prismatic" &&
                (a.Tip==null || Label(a.Tip,24)),"符文 ID、名称、品阶或短签无效");
        }
        var heroes=new HashSet<int>();
        var totals=new Dictionary<int,long>();
        for (int i=0;i<data.Heroes.Length;i++)
        {
            var h=data.Heroes[i];
            Require(h!=null && h.Id>0 && heroes.Add(h.Id) && Label(h.Name,48) &&
                (h.Title==null || h.Title.Length==0 || Label(h.Title,64)) &&
                h.Games>=0 && h.Wins>=0 && h.Wins<=h.Games && h.Stats!=null,"英雄信息或统计无效");
            foreach (var (id,pair) in h.Stats)
            {
                Require(cards.Contains(id) && pair is [>0,>=0] && pair[1]<=pair[0] &&
                    (h.Games==0 || pair[0]<=h.Games),"统计须引用已定义的符文并提供有效的 [场次, 胜场]");
                long total=totals.GetValueOrDefault(id)+pair[0];
                Require(total<=int.MaxValue,"汇总场次超出范围");
                totals[id]=total;
            }
            data.Heroes[i]=h with {Title=h.Title??"",Builds=h.Builds??[]};
        }
        Require(totals.Count>0,"没有英雄与符文的统计记录");
        return data;
    }

    private static bool Label(string? value,int max)=>!string.IsNullOrWhiteSpace(value) &&
        value.Length<=max && value.Trim()==value && !value.Any(char.IsControl);

    private static void UniqueKeys(JsonElement value)
    {
        if (value.ValueKind==JsonValueKind.Object)
        {
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in value.EnumerateObject())
            {
                Require(seen.Add(field.Name),"JSON 含重复字段");
                if (field.Name=="stats" && field.Value.ValueKind==JsonValueKind.Object)
                    foreach (var key in field.Value.EnumerateObject())
                        Require(int.TryParse(key.Name,NumberStyles.None,CultureInfo.InvariantCulture,out int id)
                            && id>0 && key.Name==id.ToString(CultureInfo.InvariantCulture),"统计键须为规范的正整数 ID");
                UniqueKeys(field.Value);
            }
        }
        else if (value.ValueKind==JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) UniqueKeys(item);
    }

    private static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool valid,string reason)
    {
        if (!valid) throw new InvalidDataException(reason);
    }
}
