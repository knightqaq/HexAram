using System.Windows.Shapes;
using static HexAram.UI;
namespace HexAram;

// A lightweight, self-contained backdrop for the preview. Nothing in this scene
// is captured from the game or painted over it.
internal static class StageArt
{
    private static DrawingBrush? _background;
    private static RadialGradientBrush Glow(string color,double alpha=1)
    {
        var brush = new RadialGradientBrush(C(color), C("00"+color)){Opacity=alpha};
        return brush;
    }
    private static DrawingBrush Landscape()
    {
        var image=new DrawingGroup();
        using (var p=image.Open())
        {
            p.PushClip(new RectangleGeometry(new Rect(0,0,908,362),12,12));
            p.DrawRectangle(Gradient("0B1729","365C7A"),null,new Rect(0,0,908,362));
            p.DrawEllipse(Glow("5270D9",.6),null,new Point(285,134),330,208);
            p.DrawEllipse(Glow("15CCC3",.43),null,new Point(605,175),340,208);
            var rng=new Random(640);
            for (int i=0;i<490;i++)
            {
                var x=rng.NextDouble()*908; var y=rng.NextDouble()*227; var radius=.15+rng.NextDouble()*.9;
                p.DrawEllipse(B(i%7==0?"ACDAF4FF":"58A5C9FB"),null,new Point(x,y),radius,radius);
            }
            for(int i=0;i<160;i++)
            {
                double x=i*6.2;
                double y=113+28*Math.Sin(x/114)+14*Math.Cos(x/68);
                p.DrawLine(new Pen(Gradient("00248EA9","0A81FAEE"),5),new Point(x-70,y-118),new Point(x,y));
            }
            for(int i=0;i<3;i++)
            {
                double r=250+i*23;
                p.DrawEllipse(null,new Pen(B("214EC1EB"),1),new Point(454,300),r,r);
            }
            void Fill(string path,string color)=>p.DrawGeometry(B(color),null,Geometry.Parse(path));
            Fill("M0,184 L42,128 78,166 136,121 182,164 228,146 264,193 314,124 358,179 422,142 507,219 601,134 648,165 716,136 810,189 869,120 908,157 V362 H0Z","425C7B");
            Fill("M0,147 L42,110 55,141 91,181 108,176 132,204 170,176 218,214 269,208 330,167 388,224 471,213 555,231 672,184 776,218 829,172 850,174 908,107 V362 H0Z","294866");
            Fill("M0,147 L42,110 55,141 91,181 54,159 41,131 32,155 31,133 Z M782,215 L829,172 850,174 908,107 902,147 882,169 886,151 856,193 826,184 Z","6080A0");
            Fill("M0,116 L34,154 46,158 57,176 84,190 123,225 215,245 252,218 406,262 550,264 736,228 806,224 835,204 876,192 908,147 V362 H0Z","19334B");
            Fill("M0,116 L34,154 46,158 57,176 84,190 123,225 53,194 22,159 Z M835,205 L876,192 908,147 906,174 884,207 Z","3E5E7C");
            p.DrawEllipse(Glow("8DD8EE",.53),null,new Point(449,226),555,60);
            for (int i=0;i<165;i++)
            {
                double x=rng.Next(909);
                double y=236+Math.Cos((x-454)*.009)*36+rng.Next(38);
                var h=rng.Next(16,88);
                var pine = Geometry.Parse("M0,0 L5,18 2,17 8,31 4,29 11,45 5,42 13,57 1,54 1,65 -1,65 -1,54 -13,57 -5,42 -11,45 -4,29 -8,31 -2,17 -5,18Z");
                p.PushTransform(new TranslateTransform(x,y));
                p.PushTransform(new ScaleTransform(h*.011,h*.015));
                p.DrawGeometry(B(i%2==0?"102940":"17324A"),null,pine);
                p.Pop();p.Pop();
            }
            for(int j=0;j<2;j++)
            {
                p.PushTransform(new MatrixTransform(j==0?1:-1,0,0,1,j==0?0:908,0));
                Fill("M0,196 L30,224 53,249 100,273 160,285 225,298 310,323 474,327 V362 H0Z","0D1D2E");
                Fill("M0,196 L30,224 53,249 100,273 160,285 76,272 25,238 18,220 Z","244360");
                // Beacons flank the distant valley.
                Fill("M51,263 L62,186 72,201 86,186 91,269 Z M48,230 L73,249 98,230 93,252 72,267 53,250 Z","0B1B2A");
                Fill("M62,186 L72,201 72,236 57,223 Z M48,230 L73,249 71,258 53,246 Z","3B5770");
                Fill("M77,210 L86,186 87,224 77,236 Z M88,243 L98,230 93,247 77,259 Z","203F55");
                p.DrawEllipse(Glow("50FFE9",.56),null,new Point(74,173),41,57);
                Fill("M64,176 L74,144 83,176 74,194 Z","49E8E0");
                Fill("M64,176 L74,144 74,182 Z","C2FFF3");
                Fill("M74,182 L83,176 74,194 Z","2687D5");
                p.Pop();
            }
            p.DrawRectangle(Gradient("00101A2A","EA0A1521"),null,new Rect(0,250,908,112));
            p.DrawRectangle(Gradient("C50A1421","000A1421"),null,new Rect(0,0,908,102));
            p.Pop();
        }
        image.Freeze();
        var brush=new DrawingBrush(image){Stretch=Stretch.Fill}; brush.Freeze(); return brush;
    }
    private static Canvas Relic(Rate rate, bool best, bool below)
    {
        var c=new Canvas{Width=162,Height=155};
        var card=rate.Card; var id=card?.Id??0;
        var edge = card?.Rarity switch {"gold"=>"F2C077","silver"=>"AECCDE",_=>"C9B4FF"};
        var accent = id switch {1045=>"FFA060",1030=>"64D6FF",1048=>"E3A2FF",1195=>"F8DC7A",_=>edge};
        var rim = Gradient(edge,card?.Rarity=="prismatic"?"75DBFF":"6E7D86",55);
        var outline = "M2,16 L16,2 68,2 81,7 94,2 146,2 160,16 160,140 147,153 15,153 2,140 Z";
        var body=Shape(outline,Gradient("F2222844","FD091420"),rim,1.6);
        body.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=C(best?"37EFC9":"06121B"),ShadowDepth=0,Opacity=best?.44:.83,BlurRadius=19};
        c.Children.Add(body);
        c.Children.Add(Shape("M7,35 V19 L19,7 H44 M118,7 H143 L155,19 V35 M7,124 V138 L17,148 H45 M117,148 H145 L155,138 V124",null,B("8B"+edge)));
        c.Place(new Ellipse{Width=144,Height=117,Fill=Glow(accent,.32)},9,0);
        c.Place(new Ellipse{Width=82,Height=82,Stroke=B("58"+accent),StrokeThickness=1},40,18);
        c.Place(new Ellipse{Width=74,Height=74,Stroke=B("9A"+accent),StrokeDashArray=new DoubleCollection([1,3]),StrokeThickness=1.4},44,22);
        c.Children.Add(Shape("M23,59 H31 L35,55 39,59 35,63 31,59 M139,59 H131 L127,55 123,59 127,63 131,59 M76,17 L81,11 86,17 81,22 Z",B(accent),B(accent),.7));
        string[] glyphs=[
            "M31,2 L57,18 57,42 31,59 5,42 5,18Z M31,9 L13,21 13,39 31,50 49,39 49,21Z M31,14 L43,29 31,45 19,29Z",
            "M30,1 L40,21 59,27 41,37 30,60 20,37 1,27 21,21Z M30,16 L24,29 30,44 36,29Z",
            "M9,5 L30,15 51,5 54,31 44,46 30,58 16,46 6,31Z M30,21 L14,14 13,29 21,42 30,49Z",
            "M51,3 L55,7 48,26 33,35 30,45 23,41 14,55 7,50 19,38 11,30 22,29 31,12Z M45,12 L25,31 31,29Z",
            "M5,18 L21,23 30,4 39,23 55,18 48,43 30,55 12,43Z M30,26 L22,36 30,46 38,36Z"
        ];
        string glyph=id switch {
          1045=>"M26,1 C44,12 30,23 43,28 Q49,24 47,15 C68,44 46,57 34,59 Q48,46 31,28 Q31,38 22,42 Q16,50 26,59 C9,55 0,36 16,19 Q15,30 21,29 C29,23 32,13 26,1Z",
          1030=>"M35,1 H53 L33,23 51,21 13,60 24,33 5,36Z M9,12 L12,4 14,12 21,14 14,16 12,24 9,16 3,14Z",
          1048=>"M4,20 L16,7 H44 L56,20 30,55 Z M10,21 L27,46 20,23Z M23,22 L30,44 37,22Z M40,23 L34,44 51,21Z M21,18 L27,10 17,10 10,18Z M25,18 H36 L30,10Z M40,18 H50 L43,10 34,10Z",
          _=>glyphs[id%glyphs.Length]};
        var crest=Shape(glyph,Gradient("FFF9DF",accent,60));
        crest.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=C(accent),BlurRadius=13,ShadowDepth=0,Opacity=.64};
        c.Place(crest,51,29);
        var title=Text(card?.Name??"未收录",card?.Name.Length>7?13:17,"F3EEE4",true);
        title.Width=144; title.TextAlignment=TextAlignment.Center;
        c.Place(title,9,110);
        c.Children.Add(Shape("M51,141 H75 L81,138 87,141 H111 M75,141 L81,144 87,141",null,B(edge),1));
        return c;
    }
    public static void Refresh(Canvas canvas, Comparison comp,bool below,bool[]? uncertain=null)
    {
        canvas.Background = _background??=Landscape();
        canvas.Children.Clear();
        var n=comp.Rates.Length;
        double gap=n==4?217:249;
        double factor=n==4?.822:.948;
        for (var i=0;i<n;i++)
        {
            double cx=454+(i-(n-1)*.5)*gap;
            var miniature=Relic(comp.Rates[i],comp.Best==i,below);
            canvas.Place(miniature,cx-81,below?66:152);
            var badge=Badge.Draw(comp,i,uncertain?[i]??false);
            badge.RenderTransform=new ScaleTransform(factor,factor);
            canvas.Place(badge,cx-122*factor,below?238:66);
            if(comp.Best==i)
            {
                var notch=Shape(below?"M0,7 L8,0 16,7 Z":"M0,0 L8,7 16,0 Z",B("75FBD3"));
                canvas.Place(notch,cx-8,below?232:65+72*factor);
            }
        }
    }
}
