using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace HexAram;

// Read a single immutable snapshot produced by tools/tencent/database.mjs.
// Never open a writable connection, follow source URLs, or mix in legacy data.
internal static class TencentDatabase
{
    private const int HeroLimit = 512, CardLimit = 1024, PairLimit = 200_000;
    private static readonly UTF8Encoding Utf8 = new(false,true);

    public static Snapshot Read(string path)
    {
        try
        {
            string file = Path.GetFullPath(path);
            Require(file.Length>=3 && char.IsAsciiLetter(file[0]) && file[1]==':' &&
                new DriveInfo(file[..3]).DriveType is DriveType.Fixed or DriveType.Removable,
                "仅支持本地数据库文件");
            // Deny writers and replacement while SQLite uses immutable mode.
            using var guard = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            Require(guard.Length is >=512 and <=16*1024*1024,"数据库为空、过小或超过 16 MiB");
            Span<byte> header = stackalloc byte[20];
            guard.ReadExactly(header);
            Require(header[..16].SequenceEqual("SQLite format 3\0"u8),"不是 SQLite 数据库");
            Require(header[18]==1 && header[19]==1,"请使用独立的非 WAL 统计快照");
            Require(sqlite3_libversion_number()>=3_037_000,"系统 SQLite 低于 3.37，无法读取 STRICT 表");

            const int readOnly = 1, uri = 0x40, privateCache = 0x40000;
            int budget = 2500;
            Progress stop = _ => --budget<=0 ? 1 : 0;
            // Escape each Windows path component once, including literal '%' and '#'.
            string filename = "file:///"+file[..2]+"/"+
                string.Join("/",file[3..].Split('\\').Select(Uri.EscapeDataString))+"?mode=ro&immutable=1";
            int rc = sqlite3_open_v2(filename, out nint db, readOnly | uri | privateCache, 0);
            try
            {
                Require(rc==0 && sqlite3_db_readonly(db,"main")==1,"无法以只读方式打开数据库");
                sqlite3_limit(db,0,64*1024); // SQLITE_LIMIT_LENGTH
                sqlite3_limit(db,2,64);      // SQLITE_LIMIT_COLUMN
                sqlite3_limit(db,7,0);       // SQLITE_LIMIT_ATTACHED
                sqlite3_progress_handler(db,10_000,stop,0);
                Rows(db,"PRAGMA trusted_schema=OFF",0,_=>{});
                Rows(db,"PRAGMA query_only=ON",0,_=>{});
                Rows(db,"PRAGMA temp_store=MEMORY",0,_=>{});
                CheckSchema(db);
                return Load(db);
            }
            finally
            {
                if (db!=0) sqlite3_close_v2(db);
                GC.KeepAlive(stop);
            }
        }
        // The caller distinguishes an absent optional file from a corrupt snapshot.
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
        { throw; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { throw new InvalidDataException("系统缺少兼容的 Windows SQLite 组件",e); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or FormatException or OverflowException or NotSupportedException)
        { throw new InvalidDataException("腾讯数据库不可读或数据格式错误",e); }
    }

    private static void CheckSchema(nint db)
    {
        Require(Rows(db,"PRAGMA main.user_version",1,s=>Require(Int(s,0)==1,"仅支持腾讯数据库版本 1"))==1,
            "缺少数据库版本");
        // All SELECTs use ordinary, strict tables, never a supplied query or view.
        var tables = new Dictionary<string,string>
        {
            ["snapshot"]="patch stat_date captured_utc source author",
            ["sources"]="name url fetched_utc",
            ["heroes"]="#hero_id name title alias #samples #wins #win_bp #pick_bp tier #rank page",
            ["augments"]="#augment_id name rarity #samples #coverage #win_bp #pick_bp #gain_bp #lift_bp",
            ["pairs"]="#hero_id #augment_id #samples #win_bp #pick_bp #gain_bp #lift_bp #upper_bp tier #source_rank #gain_type"
        };
        var seen = new HashSet<string>();
        Rows(db,"PRAGMA main.table_list",64,s=>{
            var name = Text(s,1,64);
            if (tables.ContainsKey(name))
                Require(Text(s,2,16)=="table" && Int(s,5)==1 && seen.Add(name),"统计表必须为独立的 STRICT 表");
        });
        Require(seen.Count==tables.Count,"缺少腾讯数据库统计表");
        foreach (var (table,fields) in tables)
        {
            var columns = fields.Split(' ');
            int i = 0;
            Rows(db,$"PRAGMA main.table_xinfo({table})",columns.Length,s=>{
                var spec = columns[i++];
                Require(Text(s,1,32)==spec.TrimStart('#') && Text(s,2,16)==(spec[0]=='#'?"INTEGER":"TEXT") &&
                    Int(s,6)==0,"数据库列名或类型有误");
            });
            Require(i==columns.Length,"缺少数据库字段");
        }
        Require(Rows(db,"PRAGMA main.integrity_check(1)",1,s=>Require(Text(s,0,128)=="ok","数据库完整性检查失败"))==1,
            "缺少数据库完整性信息");
    }

    private sealed class Board(int samples, int coverage, int win, int gain, int lift)
    {
        private long _games, _weightedWin, _weightedGain, _weightedLift;
        private int _heroes;
        public void Add(int n,int bp,int gainBp,int liftBp)
        {
            _heroes++;
            _games+=n;
            Require(_games<=samples,"组合样本量超过总榜");
            _weightedWin+=(long)n*bp;
            _weightedGain+=(long)n*gainBp;
            _weightedLift+=(long)n*liftBp;
        }
        public void Validate()
        {
            // The source rounds the weighted result to the nearest basis point.
            bool Matches(long total,int published) => 2*Math.Abs(total-_games*published)<=_games;
            Require(_games==samples && _heroes==coverage,"符文覆盖数或样本合计与总榜不符");
            Require(Matches(_weightedWin,win) && Matches(_weightedGain,gain) && Matches(_weightedLift,lift),
                "组合加权统计与总榜不符");
        }
    }

    private static Snapshot Load(nint db)
    {
        string patch="", through="", captured="";
        int count = Rows(db,"SELECT patch,stat_date,captured_utc,source,author FROM main.snapshot",1,s=>{
            patch=Text(s,0,7);
            through=Text(s,1,10);
            captured=Text(s,2,32);
            var parts=patch.Split('.');
            Require(parts.Length==2 && parts.All(p=>p.Length is >=1 and <=3 && p.All(char.IsAsciiDigit)) &&
                DateOnly.TryParseExact(through,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _) &&
                ValidTime(captured) && Text(s,3,32)=="腾讯 101 数据站","快照版本、日期或来源有误");
            Text(s,4,64);
        });
        Require(count==1,"缺少腾讯快照信息");

        var heroes = new Dictionary<int,Hero>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var ranks = new HashSet<int>();
        Rows(db,"SELECT hero_id,name,title,samples,wins,win_bp,pick_bp,rank FROM main.heroes",HeroLimit,s=>{
            int id=Int(s,0,1), n=Int(s,3,1), wins=Int(s,4,0,n), bp=Int(s,5,0,10000);
            var name=Text(s,1,48);
            Int(s,6,0,10000);
            Require(2*Math.Abs(10000L*wins-(long)n*bp)<=n+2L && ranks.Add(Int(s,7,1,HeroLimit)),
                "英雄样本、胜场或排名有误");
            Require(names.Add(name) && heroes.TryAdd(id,new Hero(id,name,Text(s,2,64),n,wins,[],new())),
                "英雄编号或名称重复");
        });
        Require(heroes.Count>0 && ranks.Max()==heroes.Count,"英雄榜不完整");
        CheckSources(db,heroes,patch,captured);

        var cards = new List<Augment>();
        var published = new Dictionary<int,int[]>();
        var boards = new Dictionary<int,Board>();
        names.Clear();
        Rows(db,"SELECT augment_id,name,rarity,samples,coverage,win_bp,pick_bp,gain_bp,lift_bp FROM main.augments",
            CardLimit,s=>{
                int id=Int(s,0,1), n=Int(s,3,1), covered=Int(s,4,1,heroes.Count), bp=Int(s,5,0,10000);
                var name=Text(s,1,64);
                var rarity=Text(s,2,16);
                Int(s,6,0,10000);
                int gain=Int(s,7,-10000,10000), lift=Int(s,8,-10000,10000);
                // Preserve punctuation: 1322 罪恶快感 and 3004 罪恶快感！ are distinct.
                Require(names.Add(name) && published.TryAdd(id,[n,bp]),"符文编号或名称重复");
                Require(rarity is "silver" or "gold" or "prismatic" && gain<=lift,"符文品阶或收益无效");
                cards.Add(new Augment(id,name,rarity));
                boards.Add(id,new Board(n,covered,bp,gain,lift));
            });
        Require(cards.Count>0,"没有常规符文");

        Rows(db,"SELECT hero_id,augment_id,samples,win_bp,pick_bp,gain_bp,lift_bp,upper_bp,source_rank,gain_type FROM main.pairs",
            PairLimit,s=>{
                int heroId=Int(s,0,1), cardId=Int(s,1,1);
                Require(heroes.TryGetValue(heroId,out var hero),"组合引用了未知英雄");
                Require(boards.TryGetValue(cardId,out var board),"组合引用了未知符文");
                int n=Int(s,2,1,hero.Games), bp=Int(s,3,0,10000), pick=Int(s,4,0,10000);
                int gain=Int(s,5,-10000,10000), lift=Int(s,6,-10000,10000), upper=Int(s,7,-10000,10000);
                Int(s,8,1);
                Int(s,9);
                Require(gain<=lift && lift<=upper && (20000L*n+hero.Games)/(2L*hero.Games)==pick,
                    "组合收益或选取比例有误");
                Require(hero.Stats.TryAdd(cardId,[n,bp]),"英雄与符文组合重复");
                board.Add(n,bp,gain,lift);
            });
        Require(heroes.Values.All(h=>h.Stats.Count!=0),"英雄缺少常规符文统计");
        foreach (var board in boards.Values) board.Validate();
        return new Snapshot(patch,through,0,heroes.Values.OrderBy(h=>h.Id).ToArray(),
            cards.OrderBy(a=>a.Id).ToArray(),published);
    }

    private static bool ValidTime(string text) => DateTime.TryParseExact(text,"yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
        CultureInfo.InvariantCulture,DateTimeStyles.None,out _);

    private static void CheckSources(nint db, Dictionary<int,Hero> heroes, string patch, string captured)
    {
        var expected = new HashSet<string> {"heroes","augments","champions","kiwi"};
        foreach (int id in heroes.Keys)
        {
            expected.Add("overview-"+id);
            expected.Add("pairs-"+id);
        }
        bool hasLast = false;
        Rows(db,"SELECT name,url,fetched_utc FROM main.sources",HeroLimit*2+4,s=>{
            string key=Text(s,0,32), url=Text(s,1,512), time=Text(s,2,32);
            Require(expected.Remove(key) && ValidTime(time) && string.CompareOrdinal(time,captured)<=0,
                "来源记录或采集时间有误");
            hasLast |= captured==time;
            bool predefined = key is "champions" or "kiwi";
            Require(predefined ? url.StartsWith("https://game.gtimg.cn/",StringComparison.Ordinal)
                : url.StartsWith("https://mlol.qt.qq.com/",StringComparison.Ordinal) &&
                    url.Split('?', '&').Contains("version_id="+patch), "来源与快照版本不符");
        });
        Require(hasLast && expected.Count==0,"快照来源不完整");
    }

    private static int Rows(nint db,string sql,int limit,Action<nint> visit)
    {
        int prepared=sqlite3_prepare_v2(db,sql,-1,out nint stmt,0);
        Require(prepared==0 && stmt!=0,"腾讯数据库表结构无效");
        try
        {
            int count=0, status;
            while ((status=sqlite3_step(stmt))==100)
            {
                Require(++count<=limit,"腾讯数据库记录数量超出限制");
                visit(stmt);
            }
            Require(status==101,"腾讯数据库损坏或读取超限");
            return count;
        }
        finally { sqlite3_finalize(stmt); }
    }

    private static int Int(nint s,int index,int min=0,int max=int.MaxValue)
    {
        Require(sqlite3_column_type(s,index)==1,"数据库缺少整数");
        long value=sqlite3_column_int64(s,index);
        Require(value>=min && value<=max,"数据库统计数值超出范围");
        return (int)value;
    }

    private static string Text(nint s,int index,int max)
    {
        Require(sqlite3_column_type(s,index)==3,"数据库缺少文本");
        nint ptr=sqlite3_column_text(s,index);
        int length=sqlite3_column_bytes(s,index);
        Require(ptr!=0 && length>0 && length<=max*4,"数据库文本为空或过长");
        byte[] bytes=new byte[length];
        Marshal.Copy(ptr,bytes,0,length);
        var value=Utf8.GetString(bytes);
        Require(value.Length<=max && value.Trim()==value && !value.Any(char.IsControl),"数据库文本格式有误");
        return value;
    }

    private static void Require([DoesNotReturnIf(false)] bool valid,string reason)
    {
        if (!valid) throw new InvalidDataException(reason);
    }

    private const string Dll = "winsqlite3.dll";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Progress(nint context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int sqlite3_libversion_number();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string file, out nint db, int flags, nint vfs);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int sqlite3_db_readonly(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int sqlite3_limit(nint db,int category,int size);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern void sqlite3_progress_handler(nint db,int interval,Progress callback,nint context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int bytes, out nint statement, nint tail);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int sqlite3_step(nint statement);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int sqlite3_column_type(nint statement,int column);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern long sqlite3_column_int64(nint statement,int column);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern nint sqlite3_column_text(nint statement,int column);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int sqlite3_column_bytes(nint statement,int column);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int sqlite3_finalize(nint statement);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
    private static extern int sqlite3_close_v2(nint db);
}
