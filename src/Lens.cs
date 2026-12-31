namespace HexAram;

internal sealed class Lens : IDisposable
{
    private Process? _process;
    private readonly SemaphoreSlim _gate = new(1,1);
    public async Task<Response> Ask(object message,CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_process is not {HasExited:false})
            {
                Dispose();
                _process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"HexLens.exe")){
                    UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
                    RedirectStandardOutput=true, StandardInputEncoding=new UTF8Encoding(false),
                    StandardOutputEncoding=Encoding.UTF8
                })!;
            }
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(3500);
            var input = _process.StandardInput;
            await input.WriteLineAsync(JsonSerializer.Serialize(message,Library.Json).AsMemory(),limit.Token);
            await input.FlushAsync(limit.Token);
            var line = await _process.StandardOutput.ReadLineAsync(limit.Token);
            return JsonSerializer.Deserialize<Response>(line??"",Library.Json) ?? new([],"识别未返回内容");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException
            or System.ComponentModel.Win32Exception or JsonException)
        {
            Dispose();
            return new([], ex is OperationCanceledException ? "识别超时" : "请检查 HexLens.exe 是否可用");
        }
        finally { _gate.Release(); }
    }
    public void Dispose()
    {
        var p=_process;
        _process=null;
        if (p==null) return;
        try { p.StandardInput.Close(); } catch {}
        try { if (!p.HasExited) p.Kill(); } catch {}
        p.Dispose();
    }
}

internal sealed class MonitorLoop(Library db,Action<string,bool> update) : IDisposable
{
    private readonly Lens _lens=new();
    private readonly CancellationTokenSource _lifetime=new();
    private readonly SelectionTracker _tracker=new();
    private readonly PopupHud _hud = new();
    private readonly DispatcherTimer _guard=new(){Interval=TimeSpan.FromMilliseconds(75)};
    private bool _enabled=true;
    private int _revision;
    private Hero? _detected;
    private Task<int?>? _readingHero;
    private long _refreshAt;
    private long _lastConfirmed;
    private RectI _bounds;
    public Hero? Manual {get;private set;}
    public bool Below {get;private set;}
    public bool Enabled => _enabled;
    public void Configure(bool running,Hero? manual,bool below)
    {
        _enabled=running; Manual=manual; Below=below;
        _revision++;
        _hud.Dismiss();
        _tracker.Reset();
        if (!running) { _detected=null; _refreshAt=0; _readingHero=null; }
        update(!running?"已暂停": "等待对局",false);
    }

    public async Task Run()
    {
        var token=_lifetime.Token;
        _guard.Tick+=(_,_)=>{
            if (_hud.IsVisible && (Environment.TickCount64-_lastConfirmed>1200 || !GameClient.TryGetGame(out var now) || now!=_bounds))
            { _revision++; _hud.Dismiss(); _tracker.Reset(); }
        };
        _guard.Start();
        try
        {
            while (!token.IsCancellationRequested)
            {
                var ready=await _lens.Ask(new{probe=true},token);
                if (!string.IsNullOrEmpty(ready.Error))
                {
                    update(ready.Error,true); await Task.Delay(5000,token); continue;
                }
                while (!token.IsCancellationRequested)
                {
                    if (!_enabled || !GameClient.TryGetGame(out var rect))
                    {
                        _detected=null; _readingHero=null; _refreshAt=0;
                        _hud.Dismiss(); _tracker.Reset();
                        update(!_enabled?"已暂停":"等待对局",false);
                        await Task.Delay(450,token);
                        continue;
                    }
                    int revision=_revision;
                    if (rect!=_bounds) { _hud.Dismiss(); _tracker.Reset(); }
                    _bounds=rect;
                    if (Manual==null)
                    {
                        if (_readingHero is {IsCompleted:true})
                        {
                            int? id=await _readingHero;
                            _readingHero=null;
                            _detected=db.Heroes.GetValueOrDefault(id??0);
                            _refreshAt=Environment.TickCount64+(_detected==null ? 2200 : 15000);
                        }
                        if (_readingHero==null && Environment.TickCount64>=_refreshAt)
                            _readingHero=GameClient.HeroIdAsync(token);
                    }
                    var hero=Manual??_detected??db.Aggregate;
                    if (!_hud.IsVisible) update(hero.Name+" · 等待选卡",false);
                    var response=await _lens.Ask(new{x=rect.X,y=rect.Y,w=rect.Width,h=rect.Height},token);
                    token.ThrowIfCancellationRequested();
                    if (revision!=_revision || !GameClient.TryGetGame(out var current) || current!=rect)
                    {
                        _hud.Dismiss(); _tracker.Reset(); continue;
                    }
                    if (!string.IsNullOrEmpty(response.Error))
                    {
                        _hud.Dismiss(); _tracker.Reset();
                        update(response.Error,true); await Task.Delay(1800,token); break;
                    }
                    var confirmed=_tracker.Read(db,response,rect.Width,rect.Height,Environment.TickCount64);
                    if (confirmed==null)
                    {
                        _hud.Dismiss();
                        update(hero.Name+" · 等待选卡",false);
                    }
                    else
                    {
                        var result=db.Compare(hero,confirmed.Ids);
                        _lastConfirmed=Environment.TickCount64;
                        _hud.Present(rect,result,Below,confirmed.Uncertain);
                        update(hero.Name+" · 正在选卡",false);
                    }
                    await Task.Delay(confirmed!=null?155:(_tracker.Acquiring?55:340),token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) {}
    }

    public void Dispose()
    {
        _lifetime.Cancel(); _guard.Stop(); _hud.Close(); _lens.Dispose();
    }
}
