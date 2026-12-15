using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Shade
{
    /// <summary>Dashed outline around the recorded area. Click-through, never recorded.</summary>
    sealed class RecordFrame : LayeredWindow
    {
        readonly Rectangle _area;
        readonly float _d;

        public RecordFrame(Rectangle area, float d) { _area = area; _d = d; }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            int pad = (int)Math.Ceiling(4 * _d);
            var r = Rectangle.Inflate(_area, pad, pad);
            Present(r, g =>
            {
                g.SmoothingMode = SmoothingMode.None;
                var rr = new RectangleF(_area.X - 2 * _d, _area.Y - 2 * _d, _area.Width + 4 * _d - 1, _area.Height + 4 * _d - 1);
                using (var pen = new Pen(Color.FromArgb(235, 255, 255, 255), 2 * _d)) g.DrawRectangle(pen, rr.X, rr.Y, rr.Width, rr.Height);
                using (var pen = new Pen(Color.FromArgb(255, 255, 69, 58), 2 * _d) { DashPattern = new[] { 4f, 3f } })
                    g.DrawRectangle(pen, rr.X, rr.Y, rr.Width, rr.Height);
            });
        }
    }

    /// <summary>
    /// Floating control while recording: pulsing dot, elapsed time, audio sources and Stop.
    /// Sits just above the area (or inside its top edge), can be dragged, never recorded.
    /// </summary>
    sealed class RecordPill : LayeredWindow
    {
        readonly Func<TimeSpan> _elapsed;
        readonly bool _sys, _mic, _ru;
        readonly float _d;
        readonly Timer _t = new Timer { Interval = 50 };
        readonly Stopwatch _sw = Stopwatch.StartNew();
        PointF _pos;
        bool _hoverStop, _stopping, _dragging;
        Point _grab;
        RectangleF _stopRect;
        const float W = 214, H = 44;

        public event Action StopClicked;

        public RecordPill(Rectangle area, Rectangle mon, float d, bool sys, bool mic, bool ru, Func<TimeSpan> elapsed)
        {
            _d = d; _sys = sys; _mic = mic; _ru = ru; _elapsed = elapsed;
            float w = W * d, h = H * d, gap = 10 * d;
            float x = area.X + (area.Width - w) / 2;
            float y = area.Y - h - gap;
            if (y < mon.Top + 4 * d) y = area.Y + gap;   // no room above: inside the top edge
            x = Gfx.Clamp(x, mon.Left + 8 * d, mon.Right - 8 * d - w);
            _pos = new PointF(x, y);
            _t.Tick += (s, e) => Draw();
        }

        public void SetStopping() { _stopping = true; Draw(); }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Draw();
            _t.Start();
        }

        RectangleF Rect => new RectangleF(_pos.X, _pos.Y, W * _d, H * _d);

        void Draw()
        {
            var T = Theme.Current;
            var r = Rect;
            int pad = (int)(20 * _d);
            Present(Rectangle.Inflate(Gfx.Out(r), pad, pad), g =>
            {
                g.TranslateTransform(r.X, r.Y);
                g.ScaleTransform(_d, _d);
                var c = new RectangleF(0, 0, W, H);
                Gfx.Shadow(g, c, H / 2, 14, 0.35f);
                Gfx.Fill(g, c, H / 2, Color.FromArgb(242, 28, 28, 30));
                Gfx.Stroke(g, c, H / 2, Color.FromArgb(40, 255, 255, 255), 1 / _d);

                float pulse = 0.55f + 0.45f * (float)Math.Abs(Math.Cos(_sw.Elapsed.TotalSeconds * Math.PI / 1.2));
                if (_stopping) pulse = 0.4f;
                Gfx.Fill(g, new RectangleF(16, H / 2 - 6, 12, 12), 6, Color.FromArgb((int)(255 * pulse), 255, 69, 58));

                var el = _elapsed();
                string time = _stopping ? (_ru ? "Сохранение…" : "Saving…")
                    : ((int)el.TotalHours > 0 ? ((int)el.TotalHours) + ":" + el.Minutes.ToString("00") : el.Minutes.ToString()) + ":" + el.Seconds.ToString("00");
                Gfx.Text(g, time, F.BodySb, Color.White, new RectangleF(36, 0, 92, H), F.Left);

                float ix = 118;
                if (_sys) { Gfx.Text(g, "", F.IconXs, Color.FromArgb(200, 255, 255, 255), new RectangleF(ix, 0, 16, H), F.Center); ix += 18; }
                if (_mic) { Gfx.Text(g, "", F.IconXs, Color.FromArgb(200, 255, 255, 255), new RectangleF(ix, 0, 16, H), F.Center); }

                _stopRect = new RectangleF(W - 66, 7, 58, H - 14);
                Gfx.Fill(g, _stopRect, (H - 14) / 2, Color.FromArgb(_hoverStop ? 255 : 225, 255, 69, 58));
                Gfx.Fill(g, new RectangleF(_stopRect.X + 12, H / 2 - 4.5f, 9, 9), 2, Color.White);
                Gfx.Text(g, _ru ? "Стоп" : "Stop", F.SmallSb, Color.White, new RectangleF(_stopRect.X + 24, _stopRect.Y, 32, _stopRect.Height), F.Left);
            });
        }

        bool OnStop(Point screen)
        {
            var r = Rect;
            var p = new PointF((screen.X - r.X) / _d, (screen.Y - r.Y) / _d);
            return _stopRect.Contains(p);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var c = Cursor.Position;
            if (_dragging) { _pos = new PointF(_pos.X + c.X - _grab.X, _pos.Y + c.Y - _grab.Y); _grab = c; Draw(); return; }
            bool h = OnStop(c);
            if (h != _hoverStop) { _hoverStop = h; Draw(); }
        }

        protected override void OnMouseLeave(EventArgs e) { _hoverStop = false; Draw(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (!OnStop(Cursor.Position)) { _dragging = true; _grab = Cursor.Position; }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragging) { _dragging = false; return; }
            if (e.Button == MouseButtons.Left && !_stopping && OnStop(Cursor.Position)) StopClicked?.Invoke();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _t.Dispose();
            base.OnFormClosed(e);
        }
    }
}
