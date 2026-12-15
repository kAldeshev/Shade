using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Shade
{
    /// <summary>
    /// Quick markup before sending a screenshot: arrow, box, marker, pen, text, blur.
    /// Keys: 1–6 tools, Ctrl+Z undo, Enter / Ctrl+C copy, Esc close.
    /// Shapes are kept in image pixels, so the copy is rendered at full resolution.
    /// </summary>
    sealed class Annotator : Form
    {
        enum Tool { Arrow, Rect, Marker, Pen, Text, Blur }

        abstract class Shape
        {
            public Color C; public float W;
            public abstract void Draw(Graphics g);
            public virtual void Dispose() { }
        }

        sealed class LineS : Shape
        {
            public PointF A, B;
            public override void Draw(Graphics g)
            {
                float dx = B.X - A.X, dy = B.Y - A.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
                if (len < 1) return;
                float ux = dx / len, uy = dy / len, head = Math.Min(len, W * 4.2f);
                var tip = B; var bas = new PointF(B.X - ux * head, B.Y - uy * head);
                using (var pen = new Pen(C, W) { StartCap = LineCap.Round, EndCap = LineCap.Flat })
                    g.DrawLine(pen, A, new PointF(bas.X + ux * 1, bas.Y + uy * 1));
                float hw = head * 0.62f;
                var p1 = new PointF(bas.X - uy * hw, bas.Y + ux * hw);
                var p2 = new PointF(bas.X + uy * hw, bas.Y - ux * hw);
                using (var b = new SolidBrush(C)) g.FillPolygon(b, new[] { tip, p1, p2 });
            }
        }

        sealed class BoxS : Shape
        {
            public RectangleF R; public bool Dashed;
            public override void Draw(Graphics g)
            {
                if (R.Width < 1 || R.Height < 1) return;
                using (var path = Gfx.Round(R, W * 1.2f))
                using (var pen = new Pen(C, W) { LineJoin = LineJoin.Round })
                {
                    if (Dashed) pen.DashStyle = DashStyle.Dash;
                    g.DrawPath(pen, path);
                }
            }
        }

        sealed class StrokeS : Shape
        {
            public readonly List<PointF> P = new List<PointF>();
            public bool Marker;
            public override void Draw(Graphics g)
            {
                if (P.Count < 2) return;
                var c = Marker ? Color.FromArgb(110, C) : C;
                using (var pen = new Pen(c, Marker ? W * 4.5f : W) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, P.ToArray());
            }
        }

        sealed class TextS : Shape
        {
            public PointF At; public string S = ""; public float Size;
            public override void Draw(Graphics g)
            {
                if (S.Length == 0) return;
                using (var path = new GraphicsPath())
                {
                    path.AddString(S, new FontFamily("Segoe UI Semibold"), 0, Size, At, StringFormat.GenericTypographic);
                    bool light = C.R * 0.3 + C.G * 0.59 + C.B * 0.11 > 150;
                    using (var pen = new Pen(light ? Color.FromArgb(200, 0, 0, 0) : Color.FromArgb(220, 255, 255, 255), Size / 7f) { LineJoin = LineJoin.Round })
                        g.DrawPath(pen, path);
                    using (var b = new SolidBrush(C)) g.FillPath(b, path);
                }
            }
            public SizeF Measure()
            {
                using (var f = new Font("Segoe UI Semibold", Size, GraphicsUnit.Pixel))
                    return new SizeF(Gfx.MeasureW(S, f), Size * 1.3f);
            }
        }

        sealed class PixS : Shape
        {
            public Rectangle R; public Bitmap B;
            public override void Draw(Graphics g)
            {
                var im = g.InterpolationMode; var po = g.PixelOffsetMode;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(B, R);
                g.InterpolationMode = im; g.PixelOffsetMode = po;
            }
            public override void Dispose() => B?.Dispose();
        }

        static readonly Color[] Cols =
        {
            Color.FromArgb(255, 59, 48), Color.FromArgb(255, 204, 0), Color.FromArgb(52, 199, 89),
            Color.FromArgb(0, 122, 255), Color.White,
        };

        readonly Bitmap _img;
        readonly Settings _cfg;
        readonly List<Shape> _shapes = new List<Shape>();
        Shape _cur; PointF _origin;
        TextS _typing;
        Tool _tool = Tool.Arrow;
        int _col;
        readonly float _k, _d, _w;
        readonly int _tb;
        readonly Rectangle _ir;
        string _hover;
        readonly List<KeyValuePair<string, RectangleF>> _btns = new List<KeyValuePair<string, RectangleF>>();
        bool _done;

        public event Action<Bitmap> Done;

        public Annotator(Bitmap img, Settings cfg)
        {
            _img = img; _cfg = cfg;
            var scr = Screen.FromPoint(Cursor.Position);
            var wa = scr.WorkingArea;
            _d = Native.ScaleOf(scr.Bounds);
            _tb = (int)(56 * _d);
            float maxW = wa.Width * 0.9f, maxH = wa.Height * 0.9f - _tb;
            _k = Math.Min(1f, Math.Min(maxW / img.Width, maxH / img.Height));
            int iw = Math.Max(1, (int)(img.Width * _k)), ih = Math.Max(1, (int)(img.Height * _k));
            int w = Math.Max(iw, (int)(660 * _d)), h = Math.Max(ih, (int)(120 * _d)) + _tb;
            _ir = new Rectangle((w - iw) / 2, _tb + (h - _tb - ih) / 2, iw, ih);
            _w = Math.Max(3f, (float)Math.Sqrt(img.Width * (double)img.Width + img.Height * (double)img.Height) / 360f);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Text = "Shade";
            ShowInTaskbar = true;
            TopMost = true;
            KeyPreview = true;
            Bounds = new Rectangle(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            Cursor = Cursors.Cross;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2, dark = Theme.Current.Dark ? 1 : 0;
            try { Native.DwmSetWindowAttribute(Handle, 33, ref round, 4); Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4); } catch { }
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_DPICHANGED) { m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }

        string L(string en, string ru) => _cfg.L(en, ru);

        // ───────── painting ─────────

        protected override void OnPaint(PaintEventArgs e)
        {
            var T = Theme.Current;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(T.Dark ? Color.FromArgb(24, 24, 26) : Color.FromArgb(232, 232, 236));

            g.InterpolationMode = _k < 1 ? InterpolationMode.HighQualityBilinear : InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(_img, _ir);

            var st = g.Save();
            g.SetClip(_ir);
            g.TranslateTransform(_ir.X, _ir.Y);
            g.ScaleTransform(_k, _k);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            foreach (var s in _shapes) s.Draw(g);
            _cur?.Draw(g);
            if (_typing != null)
            {
                _typing.Draw(g);
                var sz = _typing.Measure();
                using (var pen = new Pen(_typing.C, Math.Max(1.5f, _w * 0.5f)))
                    g.DrawLine(pen, _typing.At.X + sz.Width + _w * 0.4f, _typing.At.Y, _typing.At.X + sz.Width + _w * 0.4f, _typing.At.Y + sz.Height);
            }
            g.Restore(st);

            DrawToolbar(g, T);
        }

        void DrawToolbar(Graphics g, Theme T)
        {
            _btns.Clear();
            float d = _d;
            using (var b = new SolidBrush(T.Sidebar)) g.FillRectangle(b, 0, 0, ClientSize.Width, _tb);
            using (var p = new Pen(T.Hairline)) g.DrawLine(p, 0, _tb - 0.5f, ClientSize.Width, _tb - 0.5f);

            float x = 12 * d, y = (_tb - 36 * d) / 2, s = 36 * d;
            for (int i = 0; i < 6; i++)
            {
                var r = new RectangleF(x, y, s, s);
                string id = "t" + i;
                if ((int)_tool == i) Gfx.Fill(g, r, 9 * d, Gfx.Alpha(T.Accent, 0.18f));
                else if (_hover == id) Gfx.Fill(g, r, 9 * d, T.Sel);
                DrawToolIcon(g, (Tool)i, r, (int)_tool == i ? T.Accent : T.Text);
                _btns.Add(new KeyValuePair<string, RectangleF>(id, r));
                x += s + 4 * d;
            }
            x += 10 * d;
            using (var p = new Pen(T.Hairline)) g.DrawLine(p, x, y + 6 * d, x, y + s - 6 * d);
            x += 14 * d;
            for (int i = 0; i < Cols.Length; i++)
            {
                var r = new RectangleF(x, (_tb - 22 * d) / 2, 22 * d, 22 * d);
                if (i == _col) Gfx.Stroke(g, RectangleF.Inflate(r, 3.5f * d, 3.5f * d), 14 * d, T.Accent, 2 * d);
                Gfx.Fill(g, r, 11 * d, Cols[i]);
                Gfx.Stroke(g, r, 11 * d, Color.FromArgb(60, 0, 0, 0), 1);
                _btns.Add(new KeyValuePair<string, RectangleF>("c" + i, RectangleF.Inflate(r, 4 * d, 4 * d)));
                x += 30 * d;
            }

            using (var fi = new Font(F.Icon.FontFamily, 15 * d, GraphicsUnit.Pixel))
            using (var fb = new Font("Segoe UI Semibold", 13 * d, GraphicsUnit.Pixel))
            {
                float rx = ClientSize.Width - 12 * d;
                var close = new RectangleF(rx - s, y, s, s);
                if (_hover == "close") Gfx.Fill(g, close, 9 * d, T.Sel);
                Gfx.Text(g, "\uE711", fi, T.Text2, close, F.Center);
                _btns.Add(new KeyValuePair<string, RectangleF>("close", close));

                string cl = L("Copy", "Копировать");
                float cw = g.MeasureString(cl, fb, PointF.Empty, StringFormat.GenericTypographic).Width + 32 * d;
                var copy = new RectangleF(close.X - 8 * d - cw, y, cw, s);
                Gfx.Fill(g, copy, 9 * d, _hover == "copy" ? Gfx.Mix(T.Accent, Color.White, 0.12f) : T.Accent);
                Gfx.Text(g, cl, fb, Color.White, copy, F.Center);
                _btns.Add(new KeyValuePair<string, RectangleF>("copy", copy));

                var undo = new RectangleF(copy.X - 8 * d - s, y, s, s);
                if (_hover == "undo") Gfx.Fill(g, undo, 9 * d, T.Sel);
                Gfx.Text(g, "\uE7A7", fi, _shapes.Count > 0 ? T.Text : T.Text3, undo, F.Center);
                _btns.Add(new KeyValuePair<string, RectangleF>("undo", undo));
            }
        }

        void DrawToolIcon(Graphics g, Tool t, RectangleF r, Color c)
        {
            float d = _d, cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, u = 7 * d;
            using (var pen = new Pen(c, 1.8f * d) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var br = new SolidBrush(c))
            {
                switch (t)
                {
                    case Tool.Arrow:
                        g.DrawLine(pen, cx - u, cy + u, cx + u * 0.6f, cy - u * 0.6f);
                        g.FillPolygon(br, new[] { new PointF(cx + u, cy - u), new PointF(cx + u * 0.15f, cy - u * 0.75f), new PointF(cx + u * 0.75f, cy - u * 0.15f) });
                        break;
                    case Tool.Rect:
                        using (var p = Gfx.Round(new RectangleF(cx - u, cy - u * 0.75f, u * 2, u * 1.5f), 2.5f * d)) g.DrawPath(pen, p);
                        break;
                    case Tool.Marker:
                        using (var p2 = new Pen(Color.FromArgb(150, c), 5.5f * d) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            g.DrawLine(p2, cx - u, cy + u * 0.3f, cx + u, cy - u * 0.3f);
                        break;
                    case Tool.Pen:
                        g.DrawBezier(pen, cx - u, cy + u * 0.5f, cx - u * 0.3f, cy - u * 1.4f, cx + u * 0.3f, cy + u * 1.4f, cx + u, cy - u * 0.5f);
                        break;
                    case Tool.Text:
                        using (var f = new Font("Segoe UI Semibold", 17 * d, GraphicsUnit.Pixel)) Gfx.Text(g, "T", f, c, r, F.Center);
                        break;
                    case Tool.Blur:
                        float q = u * 2 / 3f;
                        for (int i = 0; i < 3; i++)
                            for (int j = 0; j < 3; j++)
                                using (var b = new SolidBrush(Color.FromArgb((i + j) % 2 == 0 ? 230 : 90, c)))
                                    g.FillRectangle(b, cx - u + i * q, cy - u + j * q, q - 0.8f * d, q - 0.8f * d);
                        break;
                }
            }
        }

        // ───────── input ─────────

        PointF ToImg(Point p) => new PointF(
            Gfx.Clamp((p.X - _ir.X) / _k, 0, _img.Width), Gfx.Clamp((p.Y - _ir.Y) / _k, 0, _img.Height));

        string BtnAt(Point p)
        {
            foreach (var b in _btns) if (b.Value.Contains(p)) return b.Key;
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.Y < _tb && _cur == null)
            {
                Cursor = Cursors.Default;
                var h = BtnAt(e.Location);
                if (h != _hover) { _hover = h; Invalidate(new Rectangle(0, 0, ClientSize.Width, _tb)); }
                return;
            }
            if (_hover != null) { _hover = null; Invalidate(new Rectangle(0, 0, ClientSize.Width, _tb)); }
            Cursor = _tool == Tool.Text ? Cursors.IBeam : Cursors.Cross;
            if (_cur == null) return;
            var p = ToImg(e.Location);
            switch (_cur)
            {
                case LineS l: l.B = p; break;
                case BoxS b: b.R = RectangleF.FromLTRB(Math.Min(_origin.X, p.X), Math.Min(_origin.Y, p.Y), Math.Max(_origin.X, p.X), Math.Max(_origin.Y, p.Y)); break;
                case StrokeS s: s.P.Add(p); break;
            }
            Invalidate(_ir);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.Y < _tb)
            {
                var id = BtnAt(e.Location);
                if (id != null) { OnButton(id); return; }
                Native.ReleaseCapture();
                Native.SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); // drag window by its toolbar
                return;
            }
            if (!_ir.Contains(e.Location)) return;
            if (_typing != null) CommitText();
            var p = ToImg(e.Location);
            _origin = p;
            var c = Cols[_col];
            switch (_tool)
            {
                case Tool.Arrow: _cur = new LineS { A = p, B = p, C = c, W = _w }; break;
                case Tool.Rect: _cur = new BoxS { R = new RectangleF(p, SizeF.Empty), C = c, W = _w }; break;
                case Tool.Blur: _cur = new BoxS { R = new RectangleF(p, SizeF.Empty), C = Color.FromArgb(200, 128, 128, 128), W = Math.Max(1.5f, _w / 2), Dashed = true }; break;
                case Tool.Marker: case Tool.Pen:
                    var s = new StrokeS { C = c, W = _w, Marker = _tool == Tool.Marker };
                    s.P.Add(p); _cur = s; break;
                case Tool.Text:
                    _typing = new TextS { At = new PointF(p.X, p.Y - _w * 3), C = c, Size = Math.Max(18f, _w * 6.5f) };
                    Invalidate(_ir);
                    break;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_cur == null) return;
            var s = _cur; _cur = null;
            if (_tool == Tool.Blur && s is BoxS b)
            {
                var r = Rectangle.Round(b.R);
                r.Intersect(new Rectangle(0, 0, _img.Width, _img.Height));
                if (r.Width > 3 && r.Height > 3) _shapes.Add(MakePix(r));
            }
            else if (s is LineS l) { if (Dist(l.A, l.B) > 4) _shapes.Add(s); }
            else if (s is BoxS bx) { if (bx.R.Width > 3 && bx.R.Height > 3) _shapes.Add(s); }
            else if (s is StrokeS st) { if (st.P.Count > 1) _shapes.Add(s); }
            Invalidate();
        }

        static float Dist(PointF a, PointF b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        PixS MakePix(Rectangle r)
        {
            // pixelate from the current composition so earlier marks inside are hidden too
            int block = Math.Max(6, (int)(_w * 2.6f));
            var small = new Bitmap(Math.Max(1, r.Width / block), Math.Max(1, r.Height / block), PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(_img, new Rectangle(0, 0, small.Width, small.Height), r, GraphicsUnit.Pixel);
            }
            return new PixS { R = r, B = small };
        }

        void OnButton(string id)
        {
            switch (id)
            {
                case "copy": CopyAndClose(); return;
                case "close": Close(); return;
                case "undo": Undo(); return;
            }
            if (id[0] == 't') { if (_typing != null) CommitText(); _tool = (Tool)(id[1] - '0'); }
            else if (id[0] == 'c') { _col = id[1] - '0'; if (_typing != null) _typing.C = Cols[_col]; }
            Invalidate();
        }

        void Undo()
        {
            if (_typing != null) { _typing = null; Invalidate(); return; }
            if (_shapes.Count == 0) return;
            _shapes[_shapes.Count - 1].Dispose();
            _shapes.RemoveAt(_shapes.Count - 1);
            Invalidate();
        }

        void CommitText()
        {
            if (_typing != null && _typing.S.Trim().Length > 0) _shapes.Add(_typing);
            _typing = null;
            Invalidate();
        }

        protected override bool ProcessDialogKey(Keys keyData) => false;

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_typing != null)
            {
                switch (e.KeyCode)
                {
                    case Keys.Enter: CommitText(); e.Handled = true; return;
                    case Keys.Escape: _typing = null; Invalidate(); e.Handled = true; return;
                    case Keys.Back:
                        if (_typing.S.Length > 0) _typing.S = _typing.S.Substring(0, _typing.S.Length - 1);
                        Invalidate(_ir); e.Handled = true; return;
                    case Keys.V when e.Control:
                        try { if (Clipboard.ContainsText()) _typing.S += Clipboard.GetText().Replace("\r", " ").Replace("\n", " "); } catch { }
                        Invalidate(_ir); e.SuppressKeyPress = true; return;
                }
                return;
            }
            if (e.KeyCode == Keys.Escape) { Close(); return; }
            if (e.KeyCode == Keys.Enter || (e.Control && e.KeyCode == Keys.C)) { CopyAndClose(); return; }
            if (e.Control && e.KeyCode == Keys.Z) { Undo(); return; }
            if (!e.Control && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D6) { _tool = (Tool)(e.KeyCode - Keys.D1); Invalidate(); }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (_typing == null || e.KeyChar < ' ' || e.KeyChar == (char)127) return;
            if (_typing.S.Length < 300) _typing.S += e.KeyChar;
            Invalidate(_ir);
            e.Handled = true;
        }

        void CopyAndClose()
        {
            if (_done) return;
            if (_typing != null) CommitText();
            _done = true;
            var result = new Bitmap(_img.Width, _img.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(result))
            {
                g.DrawImage(_img, 0, 0, _img.Width, _img.Height);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                foreach (var s in _shapes) s.Draw(g);
            }
            Clip.Image(result, null);
            Hide();
            Done?.Invoke(result);
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            foreach (var s in _shapes) s.Dispose();
            _img.Dispose();
            base.OnFormClosed(e);
            Native.TrimMemory();
        }
    }
}
