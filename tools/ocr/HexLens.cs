using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using System.Web.Script.Serialization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

[assembly: AssemblyCompany("Paget")]
[assembly: AssemblyProduct("HexAram")]
[assembly: AssemblyTitle("HexAram · 本地识别")]
[assembly: AssemblyCopyright("Paget")]
[assembly: AssemblyVersion("1.0.0.0")]

// .NET Framework projects the system WinRT types directly. This process does
// not require an SDK, network access, or a separate model at runtime.
internal static class HexLens
{
    private sealed class Request
    {
        public int x { get; set; }
        public int y { get; set; }
        public int w { get; set; }
        public int h { get; set; }
        public string file { get; set; }
        public bool probe { get; set; }
    }

    private sealed class Hit
    {
        public string text { get; set; }
        public double x { get; set; }
        public double y { get; set; }
    }

    private sealed class Observation
    {
        public List<Hit> lines = new List<Hit>();
        public string error = "";
        public string scene = "unknown";
        public string[] fingerprints = new string[0];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out Bounds bounds);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref Point point);

    private static OcrEngine engine;
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 8192 };

    private static void Initialize()
    {
        if (engine != null) return;
        var language = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(l =>
            l.LanguageTag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) ||
            l.LanguageTag.Equals("zh-CN", StringComparison.OrdinalIgnoreCase));
        if (language != null) engine = OcrEngine.TryCreateFromLanguage(language);
        if (engine == null) throw new InvalidOperationException("请在 Windows 语言设置中安装简体中文 OCR 文字识别组件");
    }

    private static bool IsCurrentGame(IntPtr window, Request request)
    {
        // Recheck just before capture, since focus may have changed after the
        // parent sent the request. Refuse arbitrary desktop coordinates.
        int pid;
        if (window == IntPtr.Zero || IsIconic(window) ||
            GetWindowThreadProcessId(window, out pid) == 0 || pid <= 0) return false;
        try
        {
            using (var owner = Process.GetProcessById(pid))
                if (!String.Equals(owner.ProcessName, "League of Legends", StringComparison.OrdinalIgnoreCase)) return false;
        }
        catch (Win32Exception) { return false; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        Bounds rect;
        Point origin = Point.Empty;
        return GetClientRect(window, out rect) && ClientToScreen(window, ref origin)
            && request.x == origin.X && request.y == origin.Y
            && request.w == rect.Right && request.h == rect.Bottom && GetForegroundWindow() == window;
    }

    private static Rectangle TitleStrip(int width, int height)
    {
        int reference = Math.Min(width, (int)Math.Round(height * 16.0 / 9));
        int side = (width - reference) / 2 + (int)(reference * 0.12);
        int start = (int)(height * 0.36);
        return new Rectangle(side, start, width - 2 * side, (int)Math.Ceiling(height * 0.434) - start);
    }

    private static Observation Read(Request request)
    {
        Initialize();
        if (request.probe) return new Observation();
        if (request.file != null)
        {
            if (String.IsNullOrWhiteSpace(request.file) || request.file.StartsWith(@"\\"))
                throw new ArgumentException("测试需要本机图片路径");
            using (var source = new Bitmap(request.file))
            {
                return Analyze(source.Width, source.Height, r => source.Clone(r, PixelFormat.Format32bppRgb));
            }
        }
        if (request.w < 640 || request.h < 360 || request.w > 16384 || request.h > 8640)
            throw new ArgumentException("游戏窗口尺寸不正确");
        var window = GetForegroundWindow();
        return Analyze(request.w, request.h, region =>
        {
            var strip = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (var g = Graphics.FromImage(strip))
                {
                    if (IsCurrentGame(window, request))
                    {
                        g.CopyFromScreen(request.x + region.X, request.y + region.Y, 0, 0, strip.Size, CopyPixelOperation.SourceCopy);
                        if (GetForegroundWindow() == window) return strip;
                    }
                }
            }
            catch { strip.Dispose(); throw; }
            strip.Dispose();
            return null;
        });
    }

    private static readonly double[][] Layouts = {
        new double[] { .315, .5, .685 },
        new double[] { .212, .404, .596, .788 }
    };

    private static int Luma(Color c)
    {
        return (c.R * 3 + c.G * 4 + c.B) / 8;
    }

    // Test for a sustained, narrow vertical rim above the title. We sample
    // the same column for the entire run; scattered bright pixels don't count.
    private static bool Rim(Bitmap band, int cx, int dir, int guide, int scanHeight)
    {
        int inner = cx + dir * (int)(guide * .055);
        int[] baseLevel = new int[10];
        for (int i = 0; i < baseLevel.Length; i++)
            baseLevel[i] = Luma(band.GetPixel(inner, i * scanHeight / baseLevel.Length));
        if (baseLevel.Count(level => level < 73) < 7) return false;
        for (int offset = (int)(guide * .069); offset < guide * .089; offset++)
        {
            int x = cx + dir * offset;
            int hits = 0;
            for (int i = 0; i < baseLevel.Length; i++)
            {
                int rim = Luma(band.GetPixel(x, i * scanHeight / baseLevel.Length));
                if (rim > 78 && rim - baseLevel[i] > 50 && ++hits == 8) return true;
                if (i - hits >= 2) break;
            }
        }
        return false;
    }

    // The top bar spans almost the full width of a card. Verify both the
    // continuous horizontal edge and the dark panel directly beneath it.
    private static bool TopBar(Bitmap art, int cx, int guide, int height)
    {
        int unit = Math.Max(1, (int)Math.Round(guide * .007));
        int dark = 0;
        for (int k = -7; k <= 7; k++)
            if (Luma(art.GetPixel(cx + k * unit, (int)(height * .05))) < 78) dark++;
        if (dark < 10) return false;
        for (int y = 0; y < height * .032; y++)
        {
            int bright = 0;
            for (int k = -7; k <= 7; k++)
                if (Luma(art.GetPixel(cx + k * unit, y)) > 85) bright++;
            if (bright >= 13) return true;
        }
        return false;
    }

    // A 64-bit average hash over the icon only. No title, rarity frame or
    // player identifiers participate. Low-detail or covered art has no hash.
    private static string Fingerprint(Bitmap art, int cx, int height, int guide)
    {
        int side = Math.Min((int)(height * .106), (int)(guide * .060));
        var roi = new Rectangle(cx - side / 2, art.Height - side, side, side);
        var levels = new int[64];
        using (var tiny = new Bitmap(8, 8, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(tiny))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(art, new Rectangle(0, 0, 8, 8), roi, GraphicsUnit.Pixel);
            }
            for (int i = 0; i < 64; i++) levels[i] = Luma(tiny.GetPixel(i % 8, i / 8));
        }
        double average = levels.Average();
        if (levels.Max() - levels.Min() < 42 || average > 165) return "";
        ulong hash = 0;
        int ink = 0;
        for (int i = 0; i < 64; i++)
            if (levels[i] > average) { hash |= 1UL << i; ink++; }
        return ink < 5 || ink > 50 ? "" : hash.ToString("X16");
    }

    private static Observation Analyze(int width, int height, Func<Rectangle, Bitmap> capture)
    {
        if (width < 320 || height < 180) throw new ArgumentException("图片尺寸过小");
        var title = TitleStrip(width, height);
        int guide = Math.Min(width, (int)Math.Round(height * 16.0 / 9));
        int start = (int)(height * .332);
        var region = new Rectangle(title.X, start, title.Width, title.Bottom - start);
        var result = new Observation();
        using (var band = capture(region))
        {
            if (band == null) return result;
            int top = (int)(height * .155);
            int layouts = 0;
            result.scene = "absent";
            foreach (var layout in Layouts)
            {
                var centers = layout.Select(x => (int)Math.Round(band.Width / 2.0 + (x - .5) * guide)).ToArray();
                var framed = centers.Select(cx => Rim(band, cx, -1, guide, title.Y - start)
                                             && Rim(band, cx, 1, guide, title.Y - start)).ToArray();
                int count = framed.Count(f => f);
                if (count > 0 && layouts == 0) result.scene = "unknown";
                // Ordinary gameplay only reads the original title strip plus
                // a 2.8%-high guard. Only matched pairs justify an art capture.
                if (count < 2) continue;
                using (var art = capture(new Rectangle(title.X, top, title.Width, start - top)))
                {
                    if (art == null) return new Observation();
                    for (int i = 0; i < centers.Length; i++)
                        framed[i] = framed[i] && TopBar(art, centers[i], guide, height);
                    if (framed.Count(f => f) < 2) continue;
                    if (++layouts > 1)
                    {
                        result.scene = "unknown";
                        result.fingerprints = new string[0];
                        break;
                    }
                    result.scene = "present";
                    result.fingerprints = centers.Select((cx, i) =>
                        framed[i] ? Fingerprint(art, cx, height, guide) : "").ToArray();
                }
            }
            var localTitle = new Rectangle(0, title.Y - start, title.Width, title.Height);
            using (var strip = band.Clone(localTitle, PixelFormat.Format32bppRgb))
                result.lines = Recognize(strip, title, width, height);
        }
        return result;
    }

    private static byte[] pixels;
    private static List<Hit> Recognize(Bitmap strip, Rectangle crop, int width, int height)
    {
        // Normalize titles to roughly 40px per Chinese glyph (2.3% of the
        // reference screen height). A 720p strip scales by 2.4, 1080p by 1.6,
        // 1440p by 1.2 and 4K by 0.8, using the same filter for each card.
        double scale = Math.Min(3200.0 / strip.Width, 1728.0 / height);
        var size = new Size(Math.Max(64, (int)Math.Round(strip.Width * scale)),
                            Math.Max(48, (int)Math.Round(strip.Height * scale)));
        int length = size.Width * size.Height * 4;
        if (pixels == null || pixels.Length != length) pixels = new byte[length];
        using (var image = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(image))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(strip, new Rectangle(Point.Empty, size), new Rectangle(Point.Empty, strip.Size), GraphicsUnit.Pixel);
            }
            var map = image.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try { Marshal.Copy(map.Scan0, pixels, 0, length); }
            finally { image.UnlockBits(map); }
        }
        // Bright white or golden characters on dark cards. Suppress dim scenery,
        // retaining antialiasing at the edges of fine Chinese strokes.
        for (int pos = 0; pos < length; pos += 4)
        {
            int brightness = (pixels[pos] + 4 * pixels[pos + 1] + 3 * pixels[pos + 2]) / 8;
            byte ink = (byte)Math.Min(255, Math.Max(0, (217 - brightness) * 2));
            pixels[pos] = pixels[pos + 1] = pixels[pos + 2] = ink;
            pixels[pos + 3] = 255;
        }
        var rows = new List<Hit>();
        Windows.Storage.Streams.IBuffer buffer;
        using (var writer = new Windows.Storage.Streams.DataWriter())
        {
            writer.WriteBytes(pixels);
            buffer = writer.DetachBuffer();
        }
        using (var bmp = SoftwareBitmap.CreateCopyFromBuffer(buffer, BitmapPixelFormat.Bgra8,
                                                           size.Width, size.Height, BitmapAlphaMode.Ignore))
        {
            var operation = engine.RecognizeAsync(bmp);
            using (var ready = new ManualResetEventSlim())
            {
                operation.Completed = (sender, status) => ready.Set();
                ready.Wait();
            }
            var result = operation.GetResults();
            foreach (var line in result.Lines)
            {
                // Windows sometimes joins all cards into one line. Preserve
                // contiguous words and separate them at inter-card gaps.
                var words = line.Words.OrderBy(w => w.BoundingRect.X).ToList();
                for (int i = 0; i < words.Count; )
                {
                    var rect = words[i].BoundingRect;
                    var name = new StringBuilder(words[i++].Text);
                    while (i < words.Count && words[i].BoundingRect.Left - rect.Right < size.Width * 0.035)
                    {
                        rect.Union(words[i].BoundingRect);
                        name.Append(words[i++].Text);
                    }
                    string compact = String.Concat(name.ToString().Where(c => !Char.IsWhiteSpace(c)));
                    var y = (crop.Y + (rect.Top + rect.Height / 2) * crop.Height / size.Height) / height;
                    // Secondary category labels sit immediately below the name.
                    if (compact.Length < 2 || compact.Length > 32 || y < 0.371 || y > 0.418) continue;
                    rows.Add(new Hit {
                        text = compact,
                        x = Math.Round((crop.X + (rect.Left + rect.Width / 2) * crop.Width / size.Width) / width, 5),
                        y = Math.Round(y, 5)
                    });
                    if (rows.Count >= 16) return rows;
                }
            }
        }
        return rows;
    }

    [MTAThread]
    private static void Main()
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
        catch (EntryPointNotFoundException) { SetProcessDPIAware(); }
        using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
        using (var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true })
        {
            string line;
            while ((line = input.ReadLine()) != null)
            {
                string response;
                try
                {
                    var request = Json.Deserialize<Request>(line.TrimStart('\uFEFF'));
                    if (request == null) throw new ArgumentException("缺少识别参数");
                    response = Json.Serialize(Read(request));
                }
                catch (Exception ex)
                {
                    response = Json.Serialize(new Observation { error = ex.GetBaseException().Message });
                }
                finally
                {
                    if (pixels != null) Array.Clear(pixels, 0, pixels.Length);
                }
                try { output.WriteLine(response); }
                catch (IOException) { break; }
            }
        }
    }
}
