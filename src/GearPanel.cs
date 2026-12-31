namespace HexAram;

public partial class MainWindow
{
    private readonly GearCatalog _gear=GearCatalog.Load();
    private readonly LoadoutClient _client;
    private readonly SelectionImport _import=new();
    private readonly CancellationTokenSource _gearStop=new();
    private readonly SemaphoreSlim _wake=new(0,1);
    private PrepState _lobby=new(false,0,"等待英雄联盟客户端",false);
    private Hero? _selectedHero;
    private bool _autoGear, _busy, _failed;
    private int _requested;
    private string? _result;
    private Hero GearHero=>_selectedHero??PreviewHero;

    private void SwitchGear(object sender,RoutedEventArgs args)
    {
        _autoGear=!_autoGear;
        SavePreferences();
        GearControls();
        if (_wake.CurrentCount==0) _wake.Release();
    }
    private void ManualGear(object sender,RoutedEventArgs args)
    {
        if (_busy || _selectedHero==null || _requested!=0) return;
        _requested=_selectedHero.Id;
        GearControls();
        if (_wake.CurrentCount==0) _wake.Release();
    }

    // All state transitions run on the UI dispatcher. The client does I/O off
    // the UI thread. Polling, manual import and automatic import are serialized.
    private async Task WatchSelection()
    {
        var ct=_gearStop.Token;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await CheckSelection(ct);
                await _wake.WaitAsync(_lobby.InSelect?850:2500,ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) {}
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            SetLobby(new(false,0,"选人服务已暂停，可从方案详情导出文件",false));
        }
    }

    internal async Task CheckSelection(CancellationToken ct)
    {
        var state=await _client.PollAsync(ct);
        ct.ThrowIfCancellationRequested();
        SetLobby(state);
        int requested=_requested;
        _requested=0;
        if (requested!=0 && requested!=_import.Current)
        {
            _failed=true;
            _result="选人已变化，取消了这次手动导入";
            GearControls();
        }
        else if (_selectedHero is Hero hero && (requested!=0 || (_autoGear && _import.ShouldImport)))
        {
            _import.MarkAttempted();
            _busy=true;
            _failed=false;
            GearControls();
            try
            {
                string page=_gear.Heroes[hero.Id].ToItemSet(hero,LoadoutClient.OwnedUid);
                _result=await _client.ImportAsync(hero.Id,page,ct);
            }
            catch (InvalidOperationException ex) { _failed=true; _result=ex.Message; }
            finally { _busy=false; }
            ct.ThrowIfCancellationRequested();
            GearControls();
        }
    }

    private void SetLobby(PrepState state)
    {
        _lobby=state;
        var hero=state.InSelect && state.IsMayhem && _gear.Heroes.ContainsKey(state.HeroId)
            ? _db.Heroes.GetValueOrDefault(state.HeroId) : null;
        _import.Observe(hero?.Id??0);
        if (hero!=_selectedHero)
        {
            _selectedHero=hero;
            _result=null;
            _failed=false;
            RefreshStage();
            if (Shade.IsVisible && GearPanel.IsVisible && GearHero.Id!=0) ShowGear(GearHero);
        }
        else GearControls();
    }

    private void GearControls()
    {
        AutoGear.Background=UI.B(_autoGear?"67EAC4":"506373");
        AutoGear.IsEnabled=!_busy;
        GearKnob.Fill=UI.B(_autoGear?"0B3531":"E3EDF4");
        GearKnob.HorizontalAlignment=_autoGear?HorizontalAlignment.Right:HorizontalAlignment.Left;
        ImportGear.IsEnabled=_selectedHero!=null && !_busy && _requested==0;
        ImportGear.Content=_busy?"正在导入…":_failed && _selectedHero!=null?"重试导入":"导入当前英雄";
        string status=_lobby.Status;
        if (_lobby is {InSelect:true,IsMayhem:true,HeroId:>0} && _selectedHero==null)
            status="未收录当前英雄，无法导入";
        else if (_selectedHero!=null)
            status=_selectedHero.Name+"  ·  "+(_busy?"正在核对客户端装备页":_requested!=0?"正在确认选人":
                _result??(_autoGear?"等待英雄选择稳定":"可导入商店的自定义装备页"));
        else if (!_lobby.InSelect) status+="  ·  仅在海克斯大乱斗选人时导入";
        GearStatus.Text=status;
        GearStatus.ToolTip=status;
        GearStatus.Foreground=UI.B(_failed?"F1BB8A":_selectedHero!=null?"90E9D3":"9FB5C9");
    }

    private void RefreshGear()
    {
        GearControls();
        Slots.Children.Clear();
        var hero=GearHero;
        bool found=_gear.Heroes.TryGetValue(hero.Id,out var plan);
        GearDetails.IsEnabled=found;
        if (!found)
        {
            BuildText.Text=hero.Id==0?"请在下方「对局英雄」中选择一位英雄":"内置出装尚未收录该英雄";
            return;
        }
        BuildText.Text=hero.Name+"  /  "+(_selectedHero!=null?"客户端选人":_override!=null?"手动预览":"示例")+"   ·   前三件为核心"+
            (_db.External?"   ·   内置出装 "+_gear.Patch:"");
        for (int i=0;i<plan!.Full.Length;i++)
        {
            string name=_gear.Items[plan.Full[i]];
            var row=new Grid();
            row.ColumnDefinitions.Add(new(){Width=new GridLength(25)});
            row.ColumnDefinitions.Add(new());
            var slot=UI.Text(i==5?"鞋":(i+1).ToString("00"),12,i<plan.CoreCount?"EDC784":"90ABC2",true);
            row.Children.Add(slot);
            var label=UI.Text(name,14,i<plan.CoreCount?"F1DDB9":"D2E0ED");
            label.TextTrimming=TextTrimming.None;
            var fit=new Viewbox{Child=label,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left};
            Grid.SetColumn(fit,1);
            row.Children.Add(fit);
            Slots.Children.Add(new Border{Child=row,Padding=new Thickness(10,0,7,0),CornerRadius=new(6),
                Margin=new(3,0,3,0),Background=UI.B(i<plan.CoreCount?"282622":"172432"),
                ToolTip=name+"  ·  "+(i==5?"首选鞋子，可提前购买":i<plan.CoreCount?"核心装备":"补充装备")});
        }
    }

    private void OpenGear(object sender,RoutedEventArgs args)
    {
        if (_gear.Heroes.ContainsKey(GearHero.Id)) ShowGear(GearHero);
    }
    private void ShowGear(Hero hero)
    {
        var plan=_gear.Heroes[hero.Id];
        ShowDialogPanel(hero.Name+"  ·  推荐出装","");
        DialogBox.Width=630;
        Note.Visibility=Visibility.Collapsed;
        GearPanel.Visibility=Visibility.Visible;
        GearPanel.Tag=hero;
        GearRows.Children.Clear();
        void Row(string label,int[] items,bool core=false)
        {
            var row=new Grid();
            row.ColumnDefinitions.Add(new(){Width=new GridLength(90)});
            row.ColumnDefinitions.Add(new());
            row.Children.Add(UI.Text(label,13,core?"F2CB88":"9EB9CF",true));
            var values=UI.Text(_gear.Names(items),14,core?"F6DFB8":"E4F0F9",core);
            values.TextWrapping=TextWrapping.Wrap;
            Grid.SetColumn(values,1);
            row.Children.Add(values);
            GearRows.Children.Add(new Border{Child=row,Padding=new Thickness(15,13,10,13),
                Margin=new Thickness(0,3,0,3),CornerRadius=new(7),Background=UI.B(core?"302C25":"0F1B28")});
        }
        Row("出门装",plan.Starter);
        Row("核心三件",plan.Full[..plan.CoreCount],true);
        Row("后续两件",plan.Full[plan.CoreCount..^1]);
        Row("首选鞋子",[plan.Full[^1]]);
        Row("备选鞋子",plan.Boots[1..]);
        Row("局势备选",plan.Options);
        GearSource.Text=$"国服 {_gear.Patch}  ·  核心三件来自历史组合。后两件及鞋子按同英雄的单件持有数据补齐。鞋子可提前买，备选用于替换。六件组合未单独统计胜率。";
        ExportStatus.Text="也可导出单页文件，在客户端的装备方案中手动导入。";
    }
    private void ExportGear(object sender,RoutedEventArgs args)
    {
        if (GearPanel.Tag is not Hero hero) return;
        var save=new Microsoft.Win32.SaveFileDialog{Title="导出单个自定义装备页",Filter="装备页 JSON|*.json",
            DefaultExt=".json",FileName="HexAram-"+hero.Name+".json",OverwritePrompt=true};
        if (save.ShowDialog(this)!=true) return;
        try
        {
            // Give manually exported pages a distinct ID so later automatic
            // imports can never silently take ownership of a user's saved copy.
            File.WriteAllText(save.FileName,_gear.Heroes[hero.Id].ToItemSet(hero,Guid.NewGuid().ToString(),true),new UTF8Encoding(false));
            ExportStatus.Text="已导出 "+hero.Name+" 的装备页文件";
        }
        catch(Exception) { ExportStatus.Text="无法保存文件，请选择其他位置"; }
    }
}
