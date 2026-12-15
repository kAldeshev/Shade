using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Shade
{
    sealed class Theme
    {
        public bool Dark;
        public Color Bg, Sidebar, Card, CardHover, Text, Text2, Text3, Accent, Hairline, Sel, Thumb, ToggleOff, Green, Red, Pill, PillBorder;

        public static Theme Current { get; private set; } = Make(IsDark());
        public static void Refresh() => Current = Make(IsDark());

        static bool IsDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k?.GetValue("AppsUseLightTheme") is int i && i == 0;
            }
            catch { return false; }
        }

        static Theme Make(bool dark)
        {
            if (dark) return new Theme
            {
                Dark = true,
                Bg = Color.FromArgb(255, 38, 38, 41),
                Sidebar = Color.FromArgb(255, 29, 29, 31),       // heavier material = structure
                Card = Color.FromArgb(16, 255, 255, 255),
                CardHover = Color.FromArgb(28, 255, 255, 255),
                Text = Color.FromArgb(245, 245, 247),
                Text2 = Color.FromArgb(160, 160, 167),
                Text3 = Color.FromArgb(108, 108, 115),
                Accent = Color.FromArgb(10, 132, 255),
                Hairline = Color.FromArgb(30, 255, 255, 255),
                Sel = Color.FromArgb(30, 255, 255, 255),
                Thumb = Color.FromArgb(255, 99, 99, 104),
                ToggleOff = Color.FromArgb(255, 70, 70, 75),
                Green = Color.FromArgb(48, 209, 88),
                Red = Color.FromArgb(255, 69, 58),
                Pill = Color.FromArgb(215, 36, 36, 40),
                PillBorder = Color.FromArgb(110, 255, 255, 255),
            };
            return new Theme
            {
                Dark = false,
                Bg = Color.FromArgb(255, 252, 252, 253),
                Sidebar = Color.FromArgb(255, 241, 241, 244),
                Card = Color.FromArgb(10, 0, 0, 0),
                CardHover = Color.FromArgb(18, 0, 0, 0),
                Text = Color.FromArgb(29, 29, 31),
                Text2 = Color.FromArgb(110, 110, 115),
                Text3 = Color.FromArgb(165, 165, 170),
                Accent = Color.FromArgb(0, 122, 255),
                Hairline = Color.FromArgb(24, 0, 0, 0),
                Sel = Color.FromArgb(16, 0, 0, 0),
                Thumb = Color.White,
                ToggleOff = Color.FromArgb(255, 226, 226, 231),
                Green = Color.FromArgb(52, 199, 89),
                Red = Color.FromArgb(255, 59, 48),
                Pill = Color.FromArgb(200, 30, 30, 33),
                PillBorder = Color.FromArgb(150, 255, 255, 255),
            };
        }
    }

    /// <summary>Fonts in logical pixels (drawing is done under a scale transform).</summary>
    static class F
    {
        public static readonly Font Title = new Font("Segoe UI Semibold", 20f, GraphicsUnit.Pixel);
        public static readonly Font Body = new Font("Segoe UI", 13.5f, GraphicsUnit.Pixel);
        public static readonly Font BodySb = new Font("Segoe UI Semibold", 13.5f, GraphicsUnit.Pixel);
        public static readonly Font Small = new Font("Segoe UI", 12.5f, GraphicsUnit.Pixel);
        public static readonly Font SmallSb = new Font("Segoe UI Semibold", 12.5f, GraphicsUnit.Pixel);
        public static readonly Font Caption = new Font("Segoe UI", 11.5f, GraphicsUnit.Pixel);
        public static readonly Font Value = new Font("Segoe UI", 14.5f, GraphicsUnit.Pixel);
        public static readonly Font Num = new Font("Segoe UI Semibold", 19f, GraphicsUnit.Pixel);
        public static readonly Font Key = new Font("Segoe UI Semibold", 10.5f, GraphicsUnit.Pixel);
        static readonly string IconFamily = FindIcons();
        public static readonly Font Icon = new Font(IconFamily, 16f, GraphicsUnit.Pixel);
        public static readonly Font IconSm = new Font(IconFamily, 14f, GraphicsUnit.Pixel);
        public static readonly Font IconXs = new Font(IconFamily, 11f, GraphicsUnit.Pixel);
        public static readonly Font IconLg = new Font(IconFamily, 30f, GraphicsUnit.Pixel);

        public static readonly StringFormat Left = Make(StringAlignment.Near, true);
        public static readonly StringFormat Center = Make(StringAlignment.Center, true);
        public static readonly StringFormat Right = Make(StringAlignment.Far, true);
        public static readonly StringFormat Edit = Make(StringAlignment.Near, false);
        public static readonly StringFormat Measure = MakeMeasure();

        static string FindIcons()
        {
            using (var ifc = new InstalledFontCollection())
                foreach (var f in ifc.Families)
                    if (f.Name == "Segoe Fluent Icons") return f.Name;
            return "Segoe MDL2 Assets";
        }

        static StringFormat Make(StringAlignment h, bool trim)
        {
            var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.Alignment = h;
            sf.LineAlignment = StringAlignment.Center;
            sf.FormatFlags |= StringFormatFlags.NoWrap;
            if (trim) sf.Trimming = StringTrimming.EllipsisCharacter;
            else { sf.Trimming = StringTrimming.None; sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces; }
            return sf;
        }

        static StringFormat MakeMeasure()
        {
            var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return sf;
        }
    }

    static class Gfx
    {
        public static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
        public static float Clamp(float v, float a, float b) => v < a ? a : v > b ? b : v;
        public static float Lerp(float a, float b, float t) => a + (b - a) * t;
        public static float Smooth(float t) { t = Clamp01(t); return t * t * (3 - 2 * t); }

        public static RectangleF Lerp(RectangleF a, RectangleF b, float t) =>
            new RectangleF(Lerp(a.X, b.X, t), Lerp(a.Y, b.Y, t), Lerp(a.Width, b.Width, t), Lerp(a.Height, b.Height, t));

        public static Color Mix(Color a, Color b, float t)
        {
            t = Clamp01(t);
            return Color.FromArgb((int)Lerp(a.A, b.A, t), (int)Lerp(a.R, b.R, t), (int)Lerp(a.G, b.G, t), (int)Lerp(a.B, b.B, t));
        }

        public static Color Alpha(Color c, float k) => Color.FromArgb((int)Clamp(c.A * k, 0, 255), c);

        public static RectangleF ScaleAbout(RectangleF r, float s)
        {
            float w = r.Width * s, h = r.Height * s;
            return new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        }

        public static Rectangle Out(RectangleF r) =>
            Rectangle.FromLTRB((int)Math.Floor(r.Left), (int)Math.Floor(r.Top), (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            rad = Math.Max(0.1f, Math.Min(rad, Math.Min(r.Width, r.Height) / 2));
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            if (c.A == 0 || r.Width <= 0 || r.Height <= 0) return;
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float width)
        {
            if (c.A == 0) return;
            using (var p = Round(r, rad)) using (var pen = new Pen(c, width)) g.DrawPath(pen, p);
        }

        /// <summary>Soft layered shadow; bigger surfaces get a deeper one.</summary>
        public static void Shadow(Graphics g, RectangleF r, float rad, float spread, float strength)
        {
            if (spread < 0.5f || strength <= 0.003f) return;
            const int n = 7;
            for (int i = n; i >= 1; i--)
            {
                float t = i / (float)n;
                var rr = RectangleF.Inflate(r, spread * t * 0.6f, spread * t * 0.6f);
                rr.Y += spread * 0.3f * t;
                int a = (int)(255 * strength / n * (1 - t * 0.8f));
                if (a > 0) Fill(g, rr, rad + spread * t * 0.6f, Color.FromArgb(a, 0, 0, 0));
            }
        }

        public static void Text(Graphics g, string s, Font f, Color c, RectangleF r, StringFormat sf)
        {
            if (c.A == 0 || string.IsNullOrEmpty(s)) return;
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, r, sf);
        }

        public static float MeasureW(Graphics g, string s, Font f) =>
            string.IsNullOrEmpty(s) ? 0 : g.MeasureString(s, f, PointF.Empty, F.Measure).Width;

        static readonly System.Collections.Generic.Dictionary<string, float> _ink = new System.Collections.Generic.Dictionary<string, float>();

        /// <summary>
        /// Where the drawn letters really end (ink, not advance width) for text drawn with the F.* formats
        /// at this scale: grid-fitting shifts glyphs by a pixel or two, so the text is drawn once off-screen
        /// exactly as the panel draws it and its rightmost inked column is found. Cached.
        /// </summary>
        public static float InkRight(string s, Font f, float scale)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            string key = f.Name + "|" + f.Size + "|" + f.Style + "|" + scale + "|" + s;
            if (_ink.TryGetValue(key, out float r)) return r;
            float lw = MeasureW(s, f) + 8, lh = f.Size * 2;
            int w = (int)Math.Ceiling(lw * scale) + 2, h = (int)Math.Ceiling(lh * scale) + 2;
            r = lw - 8;
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(scale, scale);
                g.DrawString(s, f, Brushes.Black, new RectangleF(0, 0, lw, lh), F.Left);
                for (int x = w - 1; x >= 0; x--)
                {
                    bool ink = false;
                    for (int y = 0; y < h && !ink; y++) ink = bmp.GetPixel(x, y).R < 160;
                    if (ink) { r = (x + 1) / scale; break; }
                }
            }
            if (_ink.Count > 64) _ink.Clear();
            _ink[key] = r;
            return r;
        }

        // Device-independent measuring surface (fonts are in logical px, so results are logical px).
        static readonly Bitmap _mb = new Bitmap(1, 1);
        static readonly Graphics _mg = MakeMG();
        static Graphics MakeMG() { var g = Graphics.FromImage(_mb); g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; return g; }
        public static float MeasureW(string s, Font f) => MeasureW(_mg, s, f);

        /// <summary>Greedy word wrap. Fills line starts/lengths (indices into text, newlines excluded).</summary>
        public static void Wrap(string text, Font f, float width, System.Collections.Generic.List<int> starts, System.Collections.Generic.List<int> lens)
        {
            starts.Clear(); lens.Clear();
            int n = text.Length, i = 0;
            while (true)
            {
                int pEnd = text.IndexOf('\n', i);
                if (pEnd < 0) pEnd = n;
                int ls = i;
                if (ls == pEnd) { starts.Add(ls); lens.Add(0); }
                while (ls < pEnd)
                {
                    int lo = ls + 1, hi = pEnd, fit = ls + 1;
                    while (lo <= hi)
                    {
                        int mid = (lo + hi) / 2;
                        if (MeasureW(text.Substring(ls, mid - ls), f) <= width) { fit = mid; lo = mid + 1; }
                        else hi = mid - 1;
                    }
                    int end = fit;
                    if (end < pEnd)
                    {
                        int sp = text.LastIndexOf(' ', end - 1, end - ls);
                        if (sp > ls) end = sp + 1;
                    }
                    starts.Add(ls); lens.Add(end - ls);
                    ls = end;
                }
                if (pEnd >= n) break;
                i = pEnd + 1;
                if (i == n) { starts.Add(n); lens.Add(0); break; }
            }
        }

        public static string Hex(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");

        public static Color FromHex(string h)
        {
            try { return Color.FromArgb(255, Convert.ToInt32(h.Substring(1, 2), 16), Convert.ToInt32(h.Substring(3, 2), 16), Convert.ToInt32(h.Substring(5, 2), 16)); }
            catch { return Color.Gray; }
        }

        public static Bitmap Load24(string path)
        {
            using (var ms = new MemoryStream(File.ReadAllBytes(path)))
            using (var img = new Bitmap(ms))
            {
                var b = new Bitmap(img.Width, img.Height, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(b)) g.DrawImage(img, 0, 0, img.Width, img.Height);
                return b;
            }
        }

        /// <summary>Fill a rounded rect with an image (aspect fill), antialiased edges.</summary>
        public static void FillImage(Graphics g, RectangleF r, float rad, Bitmap img, float alpha, ref TextureBrush cache)
        {
            if (img == null || alpha <= 0.01f) return;
            float s = Math.Max(r.Width / img.Width, r.Height / img.Height);
            float x = r.X + (r.Width - img.Width * s) / 2, y = r.Y + (r.Height - img.Height * s) / 2;
            TextureBrush tb; bool temp = false;
            if (alpha >= 0.995f) tb = cache ?? (cache = new TextureBrush(img, WrapMode.Clamp));
            else
            {
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
                    tb = new TextureBrush(img, new Rectangle(0, 0, img.Width, img.Height), ia);
                }
                tb.WrapMode = WrapMode.Clamp; temp = true;
            }
            tb.ResetTransform();
            tb.TranslateTransform(x, y);
            tb.ScaleTransform(s, s);
            using (var p = Round(r, rad)) g.FillPath(tb, p);
            if (temp) tb.Dispose();
        }

        /// <summary>Center-cropped copy that exactly fills w×h (premultiplied for fast drawing).</summary>
        public static Bitmap CoverCrop(Image src, int w, int h)
        {
            var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            float s = Math.Max(w / (float)src.Width, h / (float)src.Height);
            float sw = w / s, sh = h / s;
            using (var g = Graphics.FromImage(b))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingMode = CompositingMode.SourceCopy;
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(src, new Rectangle(0, 0, w, h), (src.Width - sw) / 2, (src.Height - sh) / 2, sw, sh, GraphicsUnit.Pixel, ia);
                }
            }
            return b;
        }

        public static Bitmap LoadPArgb(string path)
        {
            using (var ms = new MemoryStream(File.ReadAllBytes(path)))
            using (var img = Image.FromStream(ms))
            {
                var b = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(b)) g.DrawImage(img, 0, 0, img.Width, img.Height);
                return b;
            }
        }
    }

    static class Clip
    {
        public static bool Image(Image img, byte[] png)
        {
            try
            {
                var d = new DataObject();
                d.SetData(DataFormats.Bitmap, true, img);
                if (png != null) d.SetData("PNG", false, new MemoryStream(png));
                Clipboard.SetDataObject(d, true, 8, 60);
                return true;
            }
            catch { return false; }
        }

        public static bool Text(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            try { Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, s), true, 8, 60); return true; }
            catch { return false; }
        }
    }
}
