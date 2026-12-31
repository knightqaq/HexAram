using Forms=System.Windows.Forms;
namespace HexAram;

public partial class MainWindow : Window
{
    private readonly Library _db;
    private readonly MonitorLoop _monitor;
    private Forms.NotifyIcon? _tray;
    private bool _enabled=true, _below;
    private Hero? _override;
    private int[] _sample=[1030,1045,1048];
    private bool[]? _uncertain;
    private bool _fromFile;
    private readonly string _settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HexAram","preferences.json");
    private readonly bool _test;
    internal MainWindow(bool test=false,LoadoutClient? client=null,string? testDatabase=null)
    {
        _test=test;
        _db=test && testDatabase!=null ? new(testDatabase,DatabaseFile.Packaged)
            : DatabaseFile.Open(test?null:DatabaseFile.UserFolder,DatabaseFile.Packaged);
        _client=client??new();
        InitializeComponent();
        _monitor=new(_db,Status);
        if (_db.External)
        {
            int max=_db.Cards.Values.GroupBy(a=>a.Rarity).Max(g=>g.Count());
            Three.IsEnabled=max>=3;
            Four.IsEnabled=max>=4;
            _sample=ExampleCards(3,false);
        }
        if (!test)
        {
            var area=SystemParameters.WorkArea;
            double ratio=Math.Min(1,Math.Min((area.Width-12)/Surface.Width,(area.Height-12)/Surface.Height));
            Width=Surface.Width*ratio; Height=Surface.Height*ratio;
            try
            {
                if (File.Exists(_settings))
                {
                    using var cfg=JsonDocument.Parse(File.ReadAllText(_settings));
                    _below=cfg.RootElement.GetProperty("below").GetBoolean();
                    _enabled=cfg.RootElement.GetProperty("enabled").GetBoolean();
                    _autoGear=cfg.RootElement.TryGetProperty("autoGear",out var auto) && auto.ValueKind==JsonValueKind.True;
                }
            }
            catch { _below=false; _enabled=true; }
        }
        string origin=(_db.ImportError==null?"":"导入失败，已用")+_db.Origin;
        Source.Text=$"{origin} {_db.Data.Patch}   ·   {_db.Heroes.Count} 位英雄   ·   {_db.Cards.Count} 枚强化   ·   {_db.Data.Through}";
        string active=_db.SourcePath??"内置备用数据";
        Source.ToolTip=_db.ImportError!=null?_db.ImportError+"\n当前使用 "+active:active;
        if (_db.ImportError!=null) Source.Foreground=UI.B("F1BB8A");
        Source.MaxWidth=622;
        Source.TextTrimming=TextTrimming.CharacterEllipsis;
        Loaded+=OnLoad; Closed+=OnClosed;
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape) Shade.Visibility=Visibility.Collapsed;};
        Apply(false);
    }
    private async void OnLoad(object sender,RoutedEventArgs args)
    {
        if (_test || _tray!=null) return;
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开 HexAram",null,(_,_)=>Restore());
        menu.Items.Add("退出",null,(_,_)=>Close());
        _tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??System.Drawing.SystemIcons.Application,
            Text="HexAram · 单击打开",ContextMenuStrip=menu,Visible=true};
        _tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left) Restore();};
        _=WatchSelection();
        try {await _monitor.Run();}
        catch(Exception ex){_monitor.Configure(false,null,false);Status("识别已停止 · "+ex.Message,true);}
    }
    private void OnClosed(object? sender,EventArgs args)
    {
        _gearStop.Cancel();
        _client.Dispose();
        _monitor.Dispose();
        if (_tray!=null)
        {
            _tray.Visible=false;_tray.ContextMenuStrip?.Dispose();
            _tray.Icon?.Dispose(); _tray.Dispose();
        }
        if (!_test) Application.Current.Shutdown();
    }
    internal void Restore()
    {
        if (!IsVisible) Show();
        WindowState=WindowState.Normal; Activate();
    }
    private void MoveHeader(object sender,MouseButtonEventArgs e){if(e.LeftButton==MouseButtonState.Pressed) DragMove();}
    private void Minimize(object s,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    private void Exit(object s,RoutedEventArgs e)=>Close();
    private void HidePanel(object s,RoutedEventArgs e){if(_tray?.Visible==true) Hide(); else WindowState=WindowState.Minimized;}
    private void Status(string value,bool error)
    {
        if (Live.Text==value && Live.Tag is bool previous && previous==error) return;
        Live.Text=value;Live.ToolTip=value;Live.Tag=error;
        Dot.Fill=UI.B(error?"FFB376":!_enabled?"8395AC":"65E3BF");
        if (_tray!=null) _tray.Text="HexAram · "+value[..Math.Min(45,value.Length)];
    }
    private static void SelectStyle(Button b,bool selected)
    {
        b.Foreground=UI.B(selected?"9AF2DA":"B6C7D7");
        b.Background=UI.B(selected?"1B413F":"D4152534");
        b.BorderBrush=UI.B(selected?"397768":"35475A");
    }
    private void Apply(bool save=true)
    {
        SelectStyle(Above,!_below);SelectStyle(Below,_below);
        HeroText.Text=_override==null?"自动识别":_override.Name+"  ·  手动指定";
        SwitchHint.Text=_enabled?"只在选卡时显示，选完自动收起":"已暂停识别，仍可在这里预览";
        Toggle.Background=UI.B(_enabled?"67EAC4":"506373");
        Knob.Fill=UI.B(_enabled?"0B3531":"E3EDF4");
        Knob.HorizontalAlignment=_enabled?HorizontalAlignment.Right:HorizontalAlignment.Left;
        _monitor.Configure(_enabled,_override,_below);
        RefreshStage();
        if (save) SavePreferences();
    }
    private void SavePreferences()
    {
        if (!_test)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_settings)!);
                File.WriteAllText(_settings,JsonSerializer.Serialize(new {enabled=_enabled,below=_below,autoGear=_autoGear}));
            }
            catch(Exception){ Status("偏好设置仅本次生效",true); }
        }
    }
    private void PlaceAbove(object s,RoutedEventArgs e){_below=false;Apply();}
    private void PlaceBelow(object s,RoutedEventArgs e){_below=true;Apply();}
    private void Switch(object s,RoutedEventArgs e){_enabled=!_enabled;Apply();}
    private void SetThree(object s,RoutedEventArgs e){ ChangeSize(3); }
    private void SetFour(object s,RoutedEventArgs e){ ChangeSize(4); }
    private void ChangeSize(int n)
    {
        if (n==_sample.Length) return;
        if (_fromFile) _sample=[];
        _uncertain=null; _fromFile=false;
        _sample=ExampleCards(n,false);
        RefreshStage();
    }
    private Hero PreviewHero => _override ?? (_fromFile?_db.Aggregate:_selectedHero??_db.Heroes.GetValueOrDefault(63)??_db.Data.Heroes[0]);
    private int[] ExampleCards(int n,bool shuffle)
    {
        var hero=PreviewHero;
        var groups=_db.Cards.Values.GroupBy(a=>a.Rarity).OrderByDescending(g=>g.Count()).ToArray();
        var enough=groups.Where(g=>g.Count()>=n).ToArray();
        var tier=shuffle && enough.Length>0 ? enough[Random.Shared.Next(enough.Length)] :
            enough.FirstOrDefault(g=>g.Any(a=>a.Id==_sample.FirstOrDefault()))??groups[0];
        var popular=tier.OrderByDescending(a=>hero.Stats.GetValueOrDefault(a.Id)?[0]??0)
            .Take(25).Select(a=>a.Id).ToArray();
        if (shuffle) Random.Shared.Shuffle(popular);
        var preferred=shuffle?Array.Empty<int>():_sample.Concat([1030,1045,1048,1195])
            .Where(id=>_db.Cards.GetValueOrDefault(id)?.Rarity==tier.Key && hero.Stats.ContainsKey(id));
        return preferred.Concat(popular).Distinct().Concat(Enumerable.Repeat(0,n)).Take(n).ToArray();
    }
    private void Shuffle(object s,RoutedEventArgs e)
    {
        _fromFile=false;_uncertain=null;
        _sample=ExampleCards(_sample.Length,true);
        RefreshStage();
    }
    private void RefreshStage()
    {
        SelectStyle(Three,_sample.Length==3); SelectStyle(Four,_sample.Length==4);
        var board=_db.Compare(PreviewHero,_sample);
        string tier=board.Rates.FirstOrDefault(r=>r.Card!=null)?.Card?.Rarity switch
            {"prismatic"=>"棱彩","silver"=>"白银","gold"=>"黄金",_=>"其他"};
        Example.Text=(_fromFile?"截图":"示例")+"  /  "+board.Basis+"  ·  "+tier;
        string metric=_db.Tencent?"组合胜率":"结算持有胜率";
        Caption.Text=_fromFile && _override==null?"截图仅识别卡名，手动指定英雄后可查看对应排名"
            :$"同英雄、同品阶的{metric}排名   ·   # 名次 / 上榜符文数   ·   高亮本组排名最靠前的一张";
        StageArt.Refresh(Stage,board,_below,_uncertain);
        RefreshGear();
    }
    private void ShowDialogPanel(string title,string text,bool selector=false)
    {
        Shade.Visibility=Visibility.Visible;
        DialogBox.Width=510;
        GearPanel.Visibility=Visibility.Collapsed;
        Note.Visibility=Visibility.Visible;
        DialogTitle.Text=title; Note.Text=text;
        Selector.Visibility=selector?Visibility.Visible:Visibility.Collapsed;
    }
    private void LeaveDialog(object s,MouseButtonEventArgs e)=>Shade.Visibility=Visibility.Collapsed;
    private void BlockDismiss(object s,MouseButtonEventArgs e)=>e.Handled=true;
    private void CloseDialog(object s,RoutedEventArgs e)=>Shade.Visibility=Visibility.Collapsed;
    private void Information(object s,RoutedEventArgs e)
    {
        string metric=_db.Tencent
            ?"使用腾讯 101 公布的英雄与符文组合胜率。全英雄模式使用符文总榜。相同公布值并列，统计日不代表单日样本。"
            :"使用结算时仍持有该符文的胜场与场次计算排名。";
        ShowDialogPanel("使用与数据说明",
            "将游戏设为无边框或窗口化，开启自动悬浮窗后即可收至托盘。选卡稳定出现时显示提示，切出游戏或收起选卡后自动隐藏。点击和按键由游戏接收。\n\n"+
            "对局中仅在游戏位于前台时，本机读取选卡区域和自己的英雄。不上传或保存画面。若英雄读取失败，将显示全英雄参考，也可手动指定。问号表示卡名识别不确定。\n\n"+
            "选人时通过本机客户端读取英雄。开启自动导入或点击导入后，只更新一页 HexAram 自定义装备，写入前备份到 %LOCALAPPDATA%\\HexAram\\Backups。\n\n"+
            metric+"同英雄、同品阶按胜率降序排名。样本少于 3,000 不上榜，组内并列第一不高亮。历史排名不能预测本局收益。\n\n"+
            $"{_db.Origin} {_db.Data.Patch}  ·  统计日 {_db.Data.Through}  ·  内置出装 {_gear.Patch}\n出装与备用库 CC BY-NC 4.0  ·  署名及来源见 data/README.md\n\n"+
            "HexAram is not endorsed by Riot Games and does not reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games and all associated properties are trademarks or registered trademarks of Riot Games, Inc.");
        DialogBox.Width=590;
    }
    private void PickHero(object s,RoutedEventArgs e)
    {
        ShowDialogPanel("对局英雄","搜索英雄名、称号或数字 ID。手动选择后，重启或改回自动才会恢复识别。",true);
        Search.Text=""; FillList();Search.Focus();
    }
    private void Filter(object s,TextChangedEventArgs e)=>FillList();
    private void FillList()
    {
        string q=Search.Text.Trim();
        Choices.Items.Clear();
        if (q.Length==0 || "自动识别".Contains(q)) Choices.Items.Add(UI.Text("自动识别",14,"78E7C8",true));
        var aliases=new Dictionary<string,int>{{"火男",63},{"瞎子",64},{"石头人",54},{"寒冰",22},{"提莫",17},{"女枪",21},{"大虫子",31},{"剑圣",11},{"小法",45},{"机器人",53},{"拉克丝",99},{"男枪",104},{"大嘴",96},{"ez",81},{"vn",67},{"卡莎",145},{"卡萨",145},{"小炮",18},{"日女",89},{"锤石",412},{"老鼠",29},{"女警",51},{"炸弹人",115}};
        foreach(var hero in _db.Data.Heroes.Where(h=>h.Name.Contains(q)||h.Title.Contains(q)||h.Id.ToString()==q||aliases.GetValueOrDefault(q.ToLowerInvariant())==h.Id).OrderBy(h=>h.Name))
        {
            var item=UI.Text(hero.Name+"     "+hero.Title+"     ·     "+hero.Id,14);
            item.Tag=hero; Choices.Items.Add(item);
        }
        if (Choices.Items.Count>0){Choices.SelectedIndex=0;Choices.ScrollIntoView(Choices.SelectedItem);}
    }
    private void FindHero(object s,KeyEventArgs e)
    {
        if(e.Key==Key.Down){Choices.Focus();e.Handled=true;}
        if(e.Key==Key.Enter){AcceptHero();e.Handled=true;}
    }
    private void ChooseKey(object s,KeyEventArgs e){ if(e.Key==Key.Enter) AcceptHero(); }
    private void SelectedHero(object s,MouseButtonEventArgs e)
    {
        if(e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(Choices,d) is ListBoxItem) AcceptHero();
    }
    private void AcceptHero()
    {
        if(Choices.SelectedItem is not TextBlock row)return;
        _override=row.Tag as Hero; Shade.Visibility=Visibility.Collapsed; Apply(false);
    }
    private async void OpenShot(object s,RoutedEventArgs e)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Title="选择完整的对局选卡截图",Filter="游戏截图|*.png;*.jpg;*.jpeg;*.bmp"};
        if(dialog.ShowDialog(this)!=true) return;
        CheckShot.IsEnabled=false;
        try
        {
            using var lens=new Lens();
            var file=dialog.FileName;
            if(file.StartsWith(@"\\") || new FileInfo(file).Length>45000000) throw new ArgumentException("需要不超过 45 MB 的本机图片。");
            using var source=System.Drawing.Image.FromFile(file);
            if((long)source.Width*source.Height>48000000) throw new ArgumentException("请使用未经拼接的完整对局截图。");
            var r=await lens.Ask(new{file},CancellationToken.None);
            var hand=Hand.FromLines(_db,r.Lines??[],source.Width,source.Height);
            if(hand==null || !string.IsNullOrEmpty(r.Error))
                ShowDialogPanel("没有检测到完整选卡区",string.IsNullOrWhiteSpace(r.Error)?"请使用原始比例的简体中文截图，确保卡名清楚可见。仅支持三选一和四选一。":r.Error);
            else { _sample=hand.Ids;_uncertain=hand.Uncertain;_fromFile=true; RefreshStage(); }
        }
        catch(Exception ex){ShowDialogPanel("无法读取这张截图",ex.Message);}
        finally{CheckShot.IsEnabled=true;}
    }
}
