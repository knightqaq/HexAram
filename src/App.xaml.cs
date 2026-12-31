namespace HexAram;
public partial class App : Application
{
    private EventWaitHandle? _signal;
    private RegisteredWaitHandle? _listener;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
#if DEBUG
        if (e.Args is ["--verify",var dest])
        {
            Verify(dest);
            return;
        }
#endif
        _signal = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Paget.HexAram.Open.01",out var first);
        if (!first) { _signal.Set(); Shutdown();return; }
        var window=new MainWindow();
        MainWindow=window;
        _listener=ThreadPool.RegisterWaitForSingleObject(_signal,(_,_)=>Dispatcher.BeginInvoke(window.Restore),null,-1,false);
        window.Show();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _listener?.Unregister(null); _signal?.Dispose(); base.OnExit(e);
    }
}
