using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Shade
{
    /// <summary>A frozen copy of one monitor, held in a GDI DIB (fast BitBlt for painting).</summary>
    sealed class ScreenGrab : IDisposable
    {
        public readonly int W, H;
        public IntPtr DC;
        readonly IntPtr _bmp, _old, _bits;

        public ScreenGrab(Rectangle b)
        {
            W = b.Width; H = b.Height;
            var bi = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32 };
            IntPtr scr = Native.GetDC(IntPtr.Zero);
            try
            {
                _bmp = Native.CreateDIBSection(scr, ref bi, 0, out _bits, IntPtr.Zero, 0);
                if (_bmp == IntPtr.Zero) throw new OutOfMemoryException();
                DC = Native.CreateCompatibleDC(scr);
                _old = Native.SelectObject(DC, _bmp);
                Native.BitBlt(DC, 0, 0, W, H, scr, b.X, b.Y, 0x00CC0020 | 0x40000000); // SRCCOPY | CAPTUREBLT
            }
            finally { Native.ReleaseDC(IntPtr.Zero, scr); }
        }

        /// <summary>Pixel color of the frozen frame.</summary>
        public Color Pixel(int x, int y)
        {
            Native.GdiFlush();
            x = Math.Max(0, Math.Min(W - 1, x)); y = Math.Max(0, Math.Min(H - 1, y));
            int v = System.Runtime.InteropServices.Marshal.ReadInt32(_bits, (y * W + x) * 4);
            return Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
        }

        public Bitmap Crop(Rectangle r)
        {
            Native.GdiFlush();
            r.Intersect(new Rectangle(0, 0, W, H));
            using (var view = new Bitmap(W, H, W * 4, PixelFormat.Format32bppRgb, _bits))
                return view.Clone(r, PixelFormat.Format24bppRgb);
        }

        public void Dispose()
        {
            if (DC == IntPtr.Zero) return;
            Native.SelectObject(DC, _old);
            Native.DeleteObject(_bmp);
            Native.DeleteDC(DC);
            DC = IntPtr.Zero;
        }
    }

    /// <summary>What to do with a captured area: chosen by the key held when the selection is released.</summary>
    enum CaptureAction { Copy, Edit, Text }

    /// <summary>
    /// Full-screen area picker over a frozen frame. It appears instantly but
    /// looks identical to the screen for the first ~200 ms, so a quick second
    /// hotkey press (full screen) produces no visible flash. The dim fades in
    /// afterwards, or immediately when the user starts dragging.
    /// </summary>
    sealed class CaptureOverlay : Form
    {
        readonly ScreenGrab _g;
        readonly IntPtr _bdc, _bbmp, _bold;
        readonly float _k;
        readonly Font _font;
        readonly string _hint;
        readonly Stopwatch _sw = Stopwatch.StartNew();
        readonly Timer _t = new Timer { Interval = 15 };
        Point _start;
        Rectangle _sel;
        bool _down, _done;
        float _dim;

        public event Action<Bitmap, CaptureAction> Captured;
        public bool Busy => _down || _sel.Width > 0;

        public CaptureOverlay(ScreenGrab g, Rectangle bounds, float k, string hint)
        {
            _g = g; _k = k; _hint = hint;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            Bounds = bounds;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            BackColor = Color.Black;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            _font = new Font("Segoe UI Semibold", 12.5f * k, GraphicsUnit.Pixel);

            // 1×1 black source for AlphaBlend dimming (zero-filled DIB = black)
            var bi = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = 1, biHeight = 1, biPlanes = 1, biBitCount = 32 };
            _bbmp = Native.CreateDIBSection(IntPtr.Zero, ref bi, 0, out _, IntPtr.Zero, 0);
            _bdc = Native.CreateCompatibleDC(IntPtr.Zero);
            _bold = Native.SelectObject(_bdc, _bbmp);

            _t.Tick += (s, e) => Tick();
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_TOOLWINDOW; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int one = 1; // cloak until the first frame is painted: no flash
            try { Native.DwmSetWindowAttribute(Handle, 13, ref one, 4); } catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Update();
            int zero = 0;
            try { Native.DwmSetWindowAttribute(Handle, 13, ref zero, 4); } catch { }
            Activate();
            _t.Start();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_DPICHANGED) { m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }

        void Tick()
        {
            float target = _down ? 1 : Gfx.Clamp01((_sw.ElapsedMilliseconds - 200) / 140f);
            if (target != _dim) { _dim = target; Invalidate(); }
            if (_dim >= 1) _t.Stop();
        }

        Rectangle[] Outside()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            if (_sel.Width <= 0 || _sel.Height <= 0) return new[] { new Rectangle(0, 0, w, h) };
            return new[]
            {
                new Rectangle(0, 0, w, _sel.Top),
                new Rectangle(0, _sel.Bottom, w, h - _sel.Bottom),
                new Rectangle(0, _sel.Top, _sel.Left, _sel.Height),
                new Rectangle(_sel.Right, _sel.Top, w - _sel.Right, _sel.Height),
            };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var clip = e.ClipRectangle;
            IntPtr hdc = g.GetHdc();
            try
            {
                Native.BitBlt(hdc, clip.X, clip.Y, clip.Width, clip.Height, _g.DC, clip.X, clip.Y, 0x00CC0020);
                if (_dim > 0)
                {
                    var bf = new Native.BLENDFUNCTION { SourceConstantAlpha = (byte)(_dim * 115) };
                    foreach (var r in Outside())
                    {
                        var ri = Rectangle.Intersect(r, clip);
                        if (ri.Width > 0 && ri.Height > 0)
                            Native.AlphaBlend(hdc, ri.X, ri.Y, ri.Width, ri.Height, _bdc, 0, 0, 1, 1, bf);
                    }
                }
            }
            finally { g.ReleaseHdc(hdc); }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            if (_sel.Width > 0 && _sel.Height > 0)
            {
                g.SmoothingMode = SmoothingMode.None;
                using (var pen = new Pen(Color.FromArgb(230, 255, 255, 255), Math.Max(1, (int)_k)))
                    g.DrawRectangle(pen, _sel.X, _sel.Y, _sel.Width - 1, _sel.Height - 1);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                DrawLabel(g, _sel.Width + " × " + _sel.Height, LabelRect());
            }
            else if (_dim > 0.01f && !_down && !string.IsNullOrEmpty(_hint))
            {
                var sz = g.MeasureString(_hint, _font, PointF.Empty, StringFormat.GenericTypographic);
                float pw = sz.Width + 28 * _k, ph = 32 * _k;
                var r = new RectangleF((ClientSize.Width - pw) / 2, 28 * _k, pw, ph);
                Gfx.Fill(g, r, ph / 2, Color.FromArgb((int)(190 * _dim), 28, 28, 30));
                Gfx.Text(g, _hint, _font, Color.FromArgb((int)(255 * _dim), 255, 255, 255), r, F.Center);
            }
        }

        RectangleF LabelRect()
        {
            float lw = 96 * _k, lh = 26 * _k, gap = 8 * _k;
            float x = Math.Max(0, _sel.Right - lw);
            float y = _sel.Bottom + gap;
            if (y + lh > ClientSize.Height) y = Math.Max(0, _sel.Bottom - lh - gap);
            return new RectangleF(x, y, lw, lh);
        }

        void DrawLabel(Graphics g, string s, RectangleF r)
        {
            Gfx.Fill(g, r, r.Height / 2, Color.FromArgb(200, 20, 20, 22));
            Gfx.Text(g, s, _font, Color.White, r, F.Center);
        }

        static Rectangle Norm(Point a, Point b) =>
            Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

        void InvalidateSel(Rectangle a, Rectangle b)
        {
            var u = Rectangle.Union(a, b);
            u.Inflate((int)(110 * _k), (int)(50 * _k));
            Invalidate(u);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { Cancel(); return; }
            if (e.Button != MouseButtons.Left) return;
            _down = true;
            _start = e.Location;
            _sel = Rectangle.Empty;
            _dim = 1; _t.Stop();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!_down) return;
            var p = new Point(Math.Max(0, Math.Min(ClientSize.Width, e.X)), Math.Max(0, Math.Min(ClientSize.Height, e.Y)));
            var old = _sel;
            _sel = Norm(_start, p);
            InvalidateSel(old, _sel);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !_down) return;
            _down = false;
            if (_sel.Width >= 4 && _sel.Height >= 4) Finish(_sel, ActionFromKeys());
            else { _sel = Rectangle.Empty; Invalidate(); }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Cancel();
            else if (e.KeyCode == Keys.Enter) Finish(Full, ActionFromKeys());
        }

        /// <summary>Ctrl on release copies the text of the area (see ShadeForm.TextOnRelease).</summary>
        public bool TextOnCtrl;

        /// <summary>
        /// Shift → the editor, Ctrl → copy the text. AltGr reaches us as Ctrl + Alt, so holding it is
        /// not Ctrl.
        /// </summary>
        CaptureAction ActionFromKeys()
        {
            var m = ModifierKeys;
            if (TextOnCtrl && (m & (Keys.Control | Keys.Alt)) == Keys.Control) return CaptureAction.Text;
            return (m & Keys.Shift) != 0 ? CaptureAction.Edit : CaptureAction.Copy;
        }

        Rectangle Full => new Rectangle(0, 0, _g.W, _g.H);

        /// <summary>The whole screen, from the hotkey pressed again: its own modifier keys mean nothing here.</summary>
        public void CaptureFull() => Finish(Full, CaptureAction.Copy);

        /// <summary>Recording mode: report the chosen rectangle (monitor-relative) instead of cropping.</summary>
        public bool RegionOnly;
        public event Action<Rectangle> RegionPicked;

        void Finish(Rectangle r, CaptureAction act)
        {
            if (_done) return;
            _done = true;
            if (RegionOnly)
            {
                Hide();
                RegionPicked?.Invoke(r);
                Close();
                return;
            }
            Bitmap bmp = null;
            try { bmp = _g.Crop(r); } catch { }
            Hide();
            if (bmp != null) Captured?.Invoke(bmp, act);
            Close();
        }

        void Cancel()
        {
            if (_done) return;
            _done = true;
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _t.Dispose();
            _g.Dispose();
            _font.Dispose();
            Native.SelectObject(_bdc, _bold);
            Native.DeleteObject(_bbmp);
            Native.DeleteDC(_bdc);
            base.OnFormClosed(e);
        }
    }
}
