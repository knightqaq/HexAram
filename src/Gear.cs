using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace HexAram;

internal sealed record GearPlan(int[] Starter,int[] Boots,int[] Full,int[] Options,int CoreCount)
{
    private static object Block(string type,int[] ids) => new
    {
        type,recMath=false,recSteps=false,
        items=ids.GroupBy(i=>i).Select(g=>new { id=g.Key.ToString(CultureInfo.InvariantCulture), count=g.Count() })
    };

    private static readonly JsonSerializerOptions Output=new()
    {
        Encoder=JavaScriptEncoder.Create(UnicodeRanges.BasicLatin,UnicodeRanges.Latin1Supplement,UnicodeRanges.CjkUnifiedIdeographs),
        WriteIndented=true
    };

    // One page for the selected champion. Boots are shown separately as choices
    // and in the final six as a slot, not a suggestion to buy them last.
    public string ToItemSet(Hero hero,string uid,bool manualFile=false)=>JsonSerializer.Serialize(new
    {
        uid,title="HexAram · "+hero.Name+(manualFile?"（手动）":""),type="custom",map="any",mode="any",
        priority=true,sortrank=0,startedFrom="blank",
        associatedMaps=new[]{12},associatedChampions=new[]{hero.Id},preferredItemSlots=Array.Empty<object>(),
        blocks=new[]
        {
            Block("出门装",Starter),
            Block("鞋子 · 三选一，首推左侧",Boots),
            Block("六格成装 · 前三件为核心",Full),
            Block("局势备选 · 按需替换",Options)
        }
    },Output);
}

internal sealed record GearCatalog(string Patch,Dictionary<int,string> Items,Dictionary<int,GearPlan> Heroes)
{
    public static GearCatalog Load()
    {
        using var data=typeof(GearCatalog).Assembly.GetManifestResourceStream("gear.json")!;
        return JsonSerializer.Deserialize<GearCatalog>(data,Library.Json)!;
    }

    public string Names(IEnumerable<int> ids)=>string.Join("   ·   ",ids.Select(id=>Items[id]));
}

// Only a real, supported champion from two consecutive lobby polls can trigger
// an automatic write. Failed attempts need an explicit retry or a new selection.
internal sealed class SelectionImport
{
    private int _previous;
    private int _attempted;
    public int Current { get; private set; }
    public bool Stable => Current!=0 && Current==_previous;
    public bool ShouldImport => Stable && _attempted!=Current;

    public void Observe(int eligibleHero)
    {
        _previous=Current;
        Current=eligibleHero;
        if (Current!=_previous) _attempted=0;
    }
    public void MarkAttempted() => _attempted=Current;
}
