#if DEBUG
using System.Windows.Media.Imaging;
namespace HexAram;

public partial class App
{
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] private static extern nint GetStyles(nint hwnd,int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd,out NativeRect r);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect {public int X,Y,R,B;}
    private static void Assert(bool condition,string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void Render(FrameworkElement view,string path,int width,int height)
    {
        view.Measure(new Size(width,height));
        view.Arrange(new Rect(0,0,width,height));view.UpdateLayout();
        var target=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        target.Render(view);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using var file=File.Create(path); png.Save(file);
    }
    private async void Verify(string dest)
    {
        Directory.CreateDirectory(dest);
        using var log=new StreamWriter(Path.Combine(dest,"ui.txt")){AutoFlush=true};
        try
        {
            var lobby=new Stub{Hero=63,Backups=Path.Combine(Path.GetFullPath(dest),"fixtures",Guid.NewGuid().ToString("N"))};
            var window=new MainWindow(true,new LoadoutClient(lobby,lobby.Backups));
            Assert(window.Source.Text.StartsWith("腾讯 101 16.24") && window.Source.Text.Contains("235 枚强化")
                && window.Source.Text.EndsWith("2026-12-30"),"default source: "+window.Source.Text+" / "+window.Source.ToolTip);
            log.WriteLine("Default: "+window.Source.Text);
            void Preview(string name)=>Render(window.Surface,Path.Combine(dest,name+".png"),(int)window.Surface.Width,(int)window.Surface.Height);
            Preview("preview");
            void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            var fixture=Path.Combine(dest,"test-database.json");
            File.WriteAllText(fixture,"""
                {"schemaVersion":1,"patch":"17.1","through":"2027-01-04",
                 "heroes":[{"id":10001,"name":"示例英雄","stats":{"9101":[4000,2000],"9102":[5000,3000]}}],
                 "augments":[{"id":9101,"name":"示例甲","rarity":"silver"},
                             {"id":9102,"name":"示例乙","rarity":"silver"},
                             {"id":9103,"name":"示例丙","rarity":"silver"},
                             {"id":9104,"name":"示例丁","rarity":"silver"}]}
                """);
            var custom=new MainWindow(test:true,testDatabase:fixture);
            Click(custom.Four);
            Assert(custom.Source.Text.Contains("外部数据 17.1") && custom.Example.Text.Contains("示例英雄") &&
                !custom.GearDetails.IsEnabled && custom.Stage.Children.Count>0,"custom data startup");
            Click(custom.Three);
            custom.Close();
            File.WriteAllText(fixture,"{");
            var rejected=new MainWindow(test:true,testDatabase:fixture);
            Assert(rejected.Source.Text.Contains("导入失败") && rejected.Source.Text.Contains("腾讯 101")
                && rejected.Slots.Children.Count==6,"invalid file fallback");
            rejected.Close();
            log.WriteLine("External JSON startup, changed champion and augment IDs, 3/4 cards and bad-file fallback OK");
            Click(window.GearDetails);
            Preview("gear");
            Assert(window.GearRows.Children.Count==6 && window.Slots.Children.Count==6,"gear sections");
            window.Shade.Visibility=Visibility.Collapsed;
            Click(window.Four); Click(window.Below);
            Preview("preview4");
            Click(window.Toggle);
            Assert(window.Live.Text=="已暂停","pause");
            Click(window.Toggle);
            Click(window.HeroButton);
            window.Search.Text="火男";
            Assert(window.Choices.Items.Count==1,"hero alias");
            Preview("hero");
            window.Shade.Visibility=Visibility.Collapsed;
            Task Poll()=>window.CheckSelection(default);
            await Poll(); await Poll();
            Assert(lobby.Writes==0 && window.ImportGear.IsEnabled,"automatic import off by default");
            Click(window.ImportGear); await Poll();
            Assert(lobby.Writes==1 && lobby.BackupReady && lobby.Pages["itemSets"]![1]!["blocks"]![2]!["items"]!.AsArray().Count==6,
                "manual complete build: "+window.GearStatus.Text);
            Click(window.AutoGear);
            lobby.Hero=1;
            await Poll();
            Assert(lobby.Writes==1,"unconfirmed swap");
            await Poll();await Poll();
            Assert(lobby.Writes==2 && lobby.Pages["itemSets"]!.AsArray().Count==2 &&
                lobby.Pages["itemSets"]![0]!["uid"]!.ToString()=="user" &&
                lobby.Pages["itemSets"]![1]!["associatedChampions"]![0]!.ToString()=="1","swap: "+window.GearStatus.Text);
            Preview("import-simulation");
            lobby.Queue=450; await Poll(); await Poll();
            Assert(lobby.Writes==2 && !window.ImportGear.IsEnabled,"other queue");
            lobby.Queue=2400; lobby.Hero=63; lobby.RejectWrite=true;
            await Poll();await Poll();await Poll();
            Assert(lobby.Writes==3 && (string)window.ImportGear.Content=="重试导入","no retry loop");
            lobby.RejectWrite=false;
            Click(window.ImportGear);
            lobby.Hero=22; await Poll();
            Assert(lobby.Writes==3,"cancel stale manual request on swap");
            Click(window.AutoGear);
            Click(window.ImportGear); await Poll();
            Assert(lobby.Writes==4 && lobby.Pages["itemSets"]![1]!["associatedChampions"]![0]!.ToString()=="22","manual retry");
            log.WriteLine("Offline WPF + client: manual, auto, swap, existing page, non-Mayhem, failed write, retry OK");
            var db=DatabaseFile.Open(null,DatabaseFile.Packaged); var hero=db.Heroes[63];
            var board=db.Compare(hero,[1030,1045,1048]);
            Assert(board.Best==1 && board.Rates.All(r=>r.Tip!="查看卡牌说明"),"stats/tips");
            Assert(board.Rates.Select(r=>r.Rank).SequenceEqual([16,1,25]) &&
                board.Rates.All(r=>r.Total==41),"Brand same-tier ranks");
            Assert(db.Compare(hero,db.Cards.Keys).Rates.All(r=>!string.IsNullOrWhiteSpace(r.Tip)&&r.Tip!="查看卡牌说明"),"all labels");
            var (panel,bounds)=PopupHud.Layout(new RectI(0,0,1920,1080),board,false);
            Render(panel,Path.Combine(dest,"strip.png"),1600,100);
            static IEnumerable<string> Strings(DependencyObject parent)
            {
                if (parent is TextBlock block) yield return block.Text;
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
                    foreach (string t in Strings(VisualTreeHelper.GetChild(parent,i))) yield return t;
            }
            var labels=Strings(panel).ToArray();
            Assert(!labels.Any(x=>x.Contains('%') || x.Contains('％') || x.Contains("常用"))
                && labels.Count(x=>x=="/ 41")==3 && labels.Contains("#1") && labels.Contains("#16") && labels.Contains("#25"),"rank labels");
            log.WriteLine("Live badge labels: "+string.Join(" | ",labels));
            log.WriteLine($"WPF render, hero search, settings, {db.Cards.Count} labels OK");
            using var lens = new Lens();
            var probe=await lens.Ask(new{probe=true},CancellationToken.None);
            Assert(string.IsNullOrEmpty(probe.Error),"OCR: "+probe.Error);
            var hud=new PopupHud();var tracker=new SelectionTracker();
            var viewport=new RectI(-12000,-10000,1920,1080);
            var active=GetForegroundWindow();
            foreach(var (name,expected,ids) in new (string,bool,string?)[]{
                ("blank",false,null),("3",false,null),("3",true,"1045,1048,1030"),
                ("3-hover",true,"1045,1048,1030"),("3-hover",true,"1045,1048,1030"),
                ("3-changed",false,null),("3-changed",true,"1004,1048,1030"),
                ("4",false,null),("4",true,"1045,1048,1030,1195"),("4-hover",true,"1045,1048,1030,1195"),("blank",false,null)})
            {
                string file=Path.GetFullPath(Path.Combine(dest,"frames","1920x1080-"+name+".png"));
                var response=await lens.Ask(new{file},CancellationToken.None);
                if (name.EndsWith("hover"))
                {
                    Assert(response.Scene=="present" && (response.Lines?.Length??0)<ids!.Split(',').Length,"occlusion setup");
                    await Task.Delay(1050);
                }
                var hand=tracker.Read(db,response,1920,1080,Environment.TickCount64);
                Assert(hand?.Key==ids,name+" IDs "+hand?.Key);
                if (hand==null) hud.Dismiss();
                else
                {
                    var compare=db.Compare(hero,hand.Ids);
                    var lower=hand.Ids.Length==4;
                    hud.Present(viewport,compare,lower,hand.Uncertain);
                    await Task.Delay(75);
                    var h=new WindowInteropHelper(hud).Handle;
                    var flags=GetStyles(h,-20);
                    Assert((flags&0x080800A8)==0x080800A8,"click-through/noactivate/toolwindow/topmost flags "+flags.ToString("X"));
                    Assert(GetWindowRect(h,out var r),"rect");
                    var wanted=PopupHud.Layout(viewport,compare,lower).Bounds;
                    var actual=new RectI(r.X,r.Y,r.R-r.X,r.B-r.Y);
                    log.WriteLine("native "+actual+" ex="+flags.ToString("X"));
                    Assert(actual==wanted,"native position expected "+wanted);
                    Assert(GetForegroundWindow()!=h,"stole focus");
                }
                Assert(hud.IsVisible==expected,"visibility "+name);
                log.WriteLine(name+" visible="+hud.IsVisible);
            }
            hud.Close(); window.Close();
            log.WriteLine("PASS");
            Shutdown(0);
        }
        catch(Exception ex){ log.WriteLine(ex);Shutdown(1); }
    }
}
#endif
