using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Shade
{
    /// <summary>
    /// Per-pixel-alpha window. Everything is painted into a DIB and pushed with
    /// UpdateLayeredWindow: smooth antialiased shapes, and fully transparent pixels
    /// let the mouse fall through to whatever is underneath.
    /// </summary>
    class LayeredWindow : Form
    {
        IntPtr _dib, _dc, _old, _bits;
        int _bw, _bh;
        Bitmap _surface;
        public Rectangle WinRect { get; private set; }

        public LayeredWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Size = new Size(1, 1);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation => true;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Keep our own UI out of screenshots (Win10 2004+).
            if (Environment.GetEnvironmentVariable("SHADE_DEBUG") != "1")
                try { Native.SetWindowDisplayAffinity(Handle, 0x11); } catch { }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
            if (m.Msg == Native.WM_DPICHANGED) { m.Result = IntPtr.Zero; OnDpiChange(); return; }
            base.WndProc(ref m);
        }

        protected virtual void OnDpiChange() { }

        void Ensure(int w, int h)
        {
            if (_surface != null && w == _bw && h == _bh) return;
            Free();
            var bi = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            _dib = Native.CreateDIBSection(IntPtr.Zero, ref bi, 0, out _bits, IntPtr.Zero, 0);
            _dc = Native.CreateCompatibleDC(IntPtr.Zero);
            _old = Native.SelectObject(_dc, _dib);
            _surface = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, _bits);
            _bw = w; _bh = h;
        }

        void Free()
        {
            _surface?.Dispose(); _surface = null;
            if (_dc != IntPtr.Zero) { Native.SelectObject(_dc, _old); Native.DeleteDC(_dc); _dc = IntPtr.Zero; }
            if (_dib != IntPtr.Zero) { Native.DeleteObject(_dib); _dib = IntPtr.Zero; }
            _bw = _bh = 0;
        }

        /// <summary>Paint in screen coordinates; r is the window rectangle on screen.</summary>
        protected void Present(Rectangle r, Action<Graphics> draw)
        {
            if (!IsHandleCreated || r.Width <= 0 || r.Height <= 0) return;
            Ensure(r.Width, r.Height);
            using (var g = Graphics.FromImage(_surface))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.TranslateTransform(-r.X, -r.Y);
                draw(g);
            }
            Native.GdiFlush();
            var dst = new Native.POINT(r.X, r.Y);
            var size = new Native.SIZE(r.Width, r.Height);
            var src = new Native.POINT(0, 0);
            var bf = new Native.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, _dc, ref src, 0, ref bf, 2);
            WinRect = r;
        }

        protected override void Dispose(bool disposing)
        {
            Free();
            base.Dispose(disposing);
        }
    }
}
