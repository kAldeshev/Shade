using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Shade
{
    /// <summary>
    /// Eyedropper over a frozen frame with a pixel loupe that follows the cursor.
    /// Click / Enter picks, arrow keys nudge by one pixel, Esc / right click cancels.
    /// </summary>
    sealed class ColorPicker : Form
    {
        const int N = 13;            // pixels across the loupe
        readonly ScreenGrab _g;
        readonly float _k;
        readonly int _cell;
        readonly Font _font, _fontSm;
        readonly string _hint;
        Point _p = new Point(-1, -1);
        bool _done;

        public event Action<Color> Picked;

        public ColorPicker(ScreenGrab g, Rectangle bounds, float k, string hint)
        {
            _g = g; _k = k; _hint = hint;
            _cell = Math.Max(8, (int)(9 * k));
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            Bounds = bounds;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            _font = new Font("Segoe UI Semibold", 13f * k, GraphicsUnit.Pixel);
            _fontSm = new Font("Segoe UI", 11.5f * k, GraphicsUnit.Pixel);
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_TOOLWINDOW; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int one = 1;
            try { Native.DwmSetWindowAttribute(Handle, 13, ref one, 4); } catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _p = PointToClient(Cursor.Position);
            Update();
            int zero = 0;
            try { Native.DwmSetWindowAttribute(Handle, 13, ref zero, 4); } catch { }
            Activate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_DPICHANGED) { m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }

        Rectangle LoupeRect(Point p)
        {
            int size = N * _cell, lh = (int)(30 * _k), off = (int)(22 * _k);
            int x = p.X + off, y = p.Y + off;
            if (x + size > ClientSize.Width) x = p.X - off - size;
            if (y + size + lh > ClientSize.Height) y = p.Y - off - size - lh;
            return new Rectangle(x, y, size, size + lh);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var clip = e.ClipRectangle;
            IntPtr hdc = g.GetHdc();
            try
            {
                Native.BitBlt(hdc, clip.X, clip.Y, clip.Width, clip.Height, _g.DC, clip.X, clip.Y, 0x00CC0020);
                if (_p.X >= 0)
                {
                    var lr = LoupeRect(_p);
                    Native.SetStretchBltMode(hdc, 3); // COLORONCOLOR: crisp pixels
                    Native.StretchBlt(hdc, lr.X, lr.Y, N * _cell, N * _cell, _g.DC, _p.X - N / 2, _p.Y - N / 2, N, N, 0x00CC0020);
                }
            }
            finally { g.ReleaseHdc(hdc); }
            if (_p.X < 0) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var l = LoupeRect(_p);
            int size = N * _cell;
            using (var pen = new Pen(Color.FromArgb(40, 0, 0, 0), 1))
                for (int i = 1; i < N; i++)
                {
                    g.DrawLine(pen, l.X + i * _cell, l.Y, l.X + i * _cell, l.Y + size);
                    g.DrawLine(pen, l.X, l.Y + i * _cell, l.X + size, l.Y + i * _cell);
                }
            var c = _g.Pixel(_p.X, _p.Y);
            var center = new Rectangle(l.X + N / 2 * _cell, l.Y + N / 2 * _cell, _cell, _cell);
            using (var pen = new Pen(Color.White, 2)) g.DrawRectangle(pen, center);
            using (var pen = new Pen(Color.FromArgb(160, 0, 0, 0), 1)) g.DrawRectangle(pen, Rectangle.Inflate(center, 2, 2));

            var lab = new RectangleF(l.X, l.Y + size, size, l.Height - size);
            using (var b = new SolidBrush(Color.FromArgb(235, 24, 24, 26))) g.FillRectangle(b, lab);
            var sw = new RectangleF(lab.X + 8 * _k, lab.Y + 7 * _k, lab.Height - 14 * _k, lab.Height - 14 * _k);
            Gfx.Fill(g, sw, 3 * _k, c);
            Gfx.Text(g, Gfx.Hex(c), _font, Color.White, new RectangleF(sw.Right + 8 * _k, lab.Y, lab.Width, lab.Height), F.Left);
            using (var pen = new Pen(Color.FromArgb(200, 255, 255, 255), 1.5f)) g.DrawRectangle(pen, l.X, l.Y, l.Width - 1, l.Height - 1);

            if (!string.IsNullOrEmpty(_hint))
            {
                var sz = g.MeasureString(_hint, _fontSm, PointF.Empty, StringFormat.GenericTypographic);
                float pw = sz.Width + 28 * _k, ph = 30 * _k;
                var r = new RectangleF((ClientSize.Width - pw) / 2, 28 * _k, pw, ph);
                Gfx.Fill(g, r, ph / 2, Color.FromArgb(200, 28, 28, 30));
                Gfx.Text(g, _hint, _fontSm, Color.White, r, F.Center);
            }
        }

        void MoveTo(Point p)
        {
            var old = _p;
            _p = new Point(Math.Max(0, Math.Min(ClientSize.Width - 1, p.X)), Math.Max(0, Math.Min(ClientSize.Height - 1, p.Y)));
            if (old.X >= 0) { var r = LoupeRect(old); r.Inflate(4, 4); Invalidate(r); }
            var n = LoupeRect(_p); n.Inflate(4, 4); Invalidate(n);
        }

        protected override void OnMouseMove(MouseEventArgs e) => MoveTo(e.Location);

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) Cancel();
            else if (e.Button == MouseButtons.Left) Pick();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int dx = 0, dy = 0;
            switch (e.KeyCode)
            {
                case Keys.Escape: Cancel(); return;
                case Keys.Enter: case Keys.Space: Pick(); return;
                case Keys.Left: dx = -1; break;
                case Keys.Right: dx = 1; break;
                case Keys.Up: dy = -1; break;
                case Keys.Down: dy = 1; break;
                default: return;
            }
            int step = e.Shift ? 10 : 1;
            Cursor.Position = new Point(Cursor.Position.X + dx * step, Cursor.Position.Y + dy * step);
            e.Handled = true;
        }

        protected override bool IsInputKey(Keys keyData) => true;
        protected override bool ProcessDialogKey(Keys keyData) => false;

        void Pick()
        {
            if (_done || _p.X < 0) return;
            _done = true;
            var c = _g.Pixel(_p.X, _p.Y);
            Hide();
            Picked?.Invoke(c);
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
            _g.Dispose();
            _font.Dispose();
            _fontSm.Dispose();
            base.OnFormClosed(e);
        }
    }
}
