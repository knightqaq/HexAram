namespace HexAram;

internal static class UI
{
    public static Color C(string value) => (Color)ColorConverter.ConvertFromString("#"+value);
    public static SolidColorBrush B(string value)
    {
        var brush = new SolidColorBrush(C(value)); brush.Freeze(); return brush;
    }
    public static LinearGradientBrush Gradient(string from,string to,double angle=90) => new(C(from),C(to),angle);
    public static TextBlock Text(string value,double size,string color="E7F2F7",bool bold=false,string font="Microsoft YaHei UI")
        =>new(){Text=value,FontFamily=new FontFamily(font),FontSize=size,Foreground=B(color),
        FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
        TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center};
    public static void Place(this Canvas canvas, UIElement child, double x,double y)
    { Canvas.SetLeft(child,x); Canvas.SetTop(child,y); canvas.Children.Add(child); }
    public static System.Windows.Shapes.Path Shape(string path,Brush? brush=null, Brush? stroke=null,double width=1)
        =>new(){Data=Geometry.Parse(path),Fill=brush,Stroke=stroke,StrokeThickness=width,
        StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
}

// The same visual is used for the built-in example, screenshot checks and the
// live strip. It deliberately contains no mouse handlers or interactive controls.
internal static class Badge
{
    public static FrameworkElement Draw(Comparison board,int index,bool uncertain=false)
    {
        var stat=board.Rates[index];
        bool best=board.Best==index;
        var panel=new Grid {Width=244,Height=72};
        var card=new Border{Background=best?UI.Gradient("FE17493F","FD0B2D2A"):UI.Gradient("FC152638","FC0D1927"),
            BorderBrush=UI.B(best?"6CF6CB":"476277"), BorderThickness=new(best?1.7:1),CornerRadius=new(9)};
        panel.Children.Add(card);
        if (best)
        {
            card.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=18,ShadowDepth=0,Opacity=.4,Color=UI.C("34F6BE")};
        }
        var face=new Canvas{Width=244,Height=72};
        panel.Children.Add(face);
        string first = stat.Card==null ? "未识别或未收录" : (uncertain?"? ":"")+stat.Card.Name;
        var title=UI.Text(first,first.Length>7?13:17,best?"D9FFF3":"EBF2F9",true);
        title.Width=136;face.Place(title,14,11);
        var tip=UI.Text(stat.Tip,stat.Tip.Length>8?13:14,best?"8DF5D7":"C0D1DF",true);
        tip.Width=132; face.Place(tip,14,41);
        if (stat.Reliable)
        {
            var strip=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            strip.Children.Add(UI.Text("#"+stat.Rank,20,best?"082F2B":"E9F3FA",true,"Segoe UI"));
            var total=UI.Text("/ "+stat.Total,13,best?"20564F":"ABC1D7",true,"Segoe UI");
            total.Margin=new Thickness(4,4,0,0); strip.Children.Add(total);
            face.Place(new Border{Width=79,Height=29,Background=UI.B(best?"78F6CF":"243A4E"),
                CornerRadius=new(6),Child=strip},152,7);
        }
        else
            face.Place(UI.Text(stat.Games==0?"暂无数据":"样本较少",13,"F2C382",true),168,14);
        var note = UI.Text(board.Basis,12,best?"B2E9DC":"A3B7CA");
        note.TextAlignment=TextAlignment.Right; note.Width=86; face.Place(note,144,43);
        return panel;
    }
}

internal sealed class PopupHud : Window
{
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] static extern nint GetStyle(nint hwnd,int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW")] static extern nint SetStyle(nint hwnd,int index,nint value);
    [DllImport("user32.dll", SetLastError=true)] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
    private nint _handle;
    private string? _key;
    public PopupHud()
    {
        WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize; AllowsTransparency=true;
        Background=Brushes.Transparent; Topmost=true; ShowInTaskbar=false;
        ShowActivated=false; Focusable=false; IsHitTestVisible=false;
        Width=1; Height=1; Title="HexAram · 选卡";
        SourceInitialized+=(_,_)=>{
            _handle=new WindowInteropHelper(this).Handle;
            // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_LAYERED
            SetStyle(_handle,-20,GetStyle(_handle,-20) | 0x080800A0);
        };
    }
    public static (Canvas Strip,RectI Bounds) Layout(RectI screen, Comparison board,bool below,bool[]? uncertain=null)
    {
        var width=Hand.GuideWidth(screen.Width,screen.Height);
        double scale=width/1600d;
        var centers=Hand.Centers(board.Rates.Length);
        var panel=new Canvas{Width=1600,Height=100,IsHitTestVisible=false};
        for (int i=0;i<centers.Length;i++)
            panel.Place(Badge.Draw(board,i,uncertain?[i]??false),centers[i]*1600-122,14);
        var bounds=new RectI(screen.Left+(screen.Width-width)/2,
            screen.Top+(int)Math.Round(screen.Height*(below?.715:.048)),width,(int)Math.Round(scale*100));
        return (panel,bounds);
    }
    public void Present(RectI screen, Comparison board,bool below,bool[] uncertain)
    {
        var key=board.Key + below + screen + string.Join("",uncertain.Select(u=>u?"1":"0"));
        if (key==_key && IsVisible) return;
        var (strip,bounds)=Layout(screen,board,below,uncertain);
        Content=new Viewbox{Stretch=Stretch.Fill,Child=strip};
        if (!IsVisible) Show();
        if (!SetWindowPos(_handle,-1,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x0010|0x0040)) {Dismiss();return;}
        _key=key;
    }
    public void Dismiss() {if(IsVisible) Hide(); _key=null;}
}
