using System.Globalization;
using System.Numerics;

namespace HexAram;

// OCR locks a new hand. Only evidence from the same menu can keep it alive.
internal sealed class SelectionTracker
{
    private const int GraceMs=950;
    private readonly Stability _gate=new();
    private Hand? _locked;
    private string[] _icons=[];
    private int _suspect;
    private long _lastEvidence;
    public bool Acquiring { get; private set; }

    public void Reset()
    {
        _gate.Next(null);
        _locked=null;
        _icons=[];
        _suspect=0;
        Acquiring=false;
    }

    private static int Difference(string? a,string? b)
    {
        static bool Parse(string? s,out ulong n) =>
            ulong.TryParse(s,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out n);
        return a?.Length==16 && b?.Length==16 && Parse(a,out var x) && Parse(b,out var y)
            ? BitOperations.PopCount(x^y) : -1;
    }

    public Hand? Read(Library db,Response frame,int width,int height,long now)
    {
        if (!string.IsNullOrEmpty(frame.Error)) { Reset(); return null; }
        var lines=frame.Lines??[];
        var observed=Hand.FromLines(db,lines,width,height);
        var icons=frame.Fingerprints??[];
        bool menu=frame.Scene=="present" && icons.Length is 3 or 4;
        if (menu && observed!=null && observed.Ids.Length!=icons.Length) observed=null;
        if (frame.Scene=="absent" && observed==null) { Reset(); return null; }
        if (_locked!=null && ((menu && icons.Length!=_locked.Ids.Length)
            || (observed!=null && observed.Ids.Length!=_locked.Ids.Length))) Reset();

        if (_locked!=null)
        {
            int n=_locked.Ids.Length;
            var partial=observed??Hand.FromLines(db,lines,width,height,n)!;
            int matchingIcons=0, changed=0;
            bool conflict=false;
            for(int i=0;i<n;i++)
            {
                int previous=_locked.Ids[i], current=partial.Ids[i];
                if (previous!=0 && current!=0 && current!=previous && !partial.Uncertain[i])
                    conflict=true;
                if (!menu) continue;
                int distance=Difference(_icons[i],icons[i]);
                if (distance is >=0 and <=5) matchingIcons++;
                // A visible exact title is stronger than a changing glow or animation.
                if (previous!=0 && distance>=9 && (current==0 || partial.Uncertain[i])) changed|=1<<i;
            }
            if (conflict) Reset();
            else
            {
                var stable=_gate.Next(observed);
                int invalid=changed&_suspect;
                _suspect=changed;
                if (invalid!=0)
                {
                    // Do not carry the old ID through a reroll with a hidden title.
                    var ids=(int[])_locked.Ids.Clone();
                    for(int i=0;i<n;i++) if ((invalid&(1<<i))!=0) { ids[i]=0; _icons[i]=""; }
                    if (ids.Count(id=>id!=0)<n-1) { Reset(); return null; }
                    _locked=new(ids,_locked.Uncertain);
                    _gate.Next(null);
                    stable=null;
                }
                bool same=observed?.Key==_locked.Key;
                if (same || (menu && (observed!=null || matchingIcons>=2))) _lastEvidence=now;
                if (stable!=null && (same || stable.Ids.Count(id=>id!=0)>_locked.Ids.Count(id=>id!=0)))
                {
                    // Replenish missing names only after two matching observations.
                    for(int i=0;i<n;i++)
                        if (menu && (_locked.Ids[i]==0 || string.IsNullOrEmpty(_icons[i]))) _icons[i]=icons[i];
                    _locked=stable;
                    _lastEvidence=now;
                }
                if (now-_lastEvidence<=GraceMs) return _locked;
                if (stable!=null) return Lock(stable,menu?icons:[],now);
                Reset();
                return null;
            }
        }
        Acquiring=observed!=null;
        var confirmed=_gate.Next(observed);
        return confirmed==null ? null : Lock(confirmed,menu?icons:[],now);
    }

    private Hand Lock(Hand hand,string[] icons,long now)
    {
        _lastEvidence=now;
        _icons=icons.Length==hand.Ids.Length ? (string[])icons.Clone() : new string[hand.Ids.Length];
        _suspect=0;
        Acquiring=false;
        return _locked=hand;
    }
}
