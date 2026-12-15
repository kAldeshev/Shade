using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Shade
{
    /// <summary>
    /// A screenshot floating above all windows. Drag to move, wheel to zoom
    /// (around the cursor), double-click to copy, × or right click to close.
    /// </summary>
    sealed class PinWindow : LayeredWindow
    {
        static int s_count;
        readonly Bitmap _img;
        TextureBrush _brush;
        readonly float _d;
        float _z;
        PointF _pos;
        bool _hover, _drag, _moved;
        Point _grab;
        long _lastClick;
        readonly Spring _in = new Spring(0) { Response = 0.3f };
        readonly Spring _cp = new Spring(0) { Response = 0.18f };
        readonly Spring _hv = new Spring(0) { Response = 0.15f };
        readonly Timer _t = new Timer { Interval = 15 };
        readonly Stopwatch _sw = Stopwatch.StartNew();
        double _last;
        readonly Settings _cfg;

        public PinWindow(Bitmap img, Rectangle wa, float d, Settings cfg)
        {
            _img = img; _d = d; _cfg = cfg;
            _z = Math.Min(1f, Math.Min(wa.Width * 0.45f / img.Width, wa.Height * 0.45f / img.Height));
            float off = 28 * d * (s_count++ % 6);
            _pos = new PointF(wa.Left + (wa.Width - img.Width * _z) / 2 + off, wa.Top + (wa.Height - img.Height * _z) / 2 + off);
            _t.Tick += (a, b) => Tick();
        }

        RectangleF ImgRect => new RectangleF(_pos.X, _pos.Y, _img.Width * _z, _img.Height * _z);
        RectangleF CloseRect { get { var r = ImgRect; float s = 26 * _d; return new RectangleF(r.Right - s - 8 * _d, r.Y + 8 * _d, s, s); } }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _in.Target = 1; _in.Response = 0.3f * Animator.Speed; _in.Active = true;
            Wake();
        }

        void Wake()
        {
            if (!_t.Enabled) { _last = _sw.Elapsed.TotalSeconds; _t.Start(); }
            Draw();
        }

        void Tick()
        {
            double now = _sw.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(0.05, now - _last);
            _last = now;
            _in.Step(dt); _cp.Step(dt); _hv.Step(dt);
            Draw();
            if (!_in.Active && !_cp.Active && !_hv.Active)
            {
                _t.Stop();
                if (_in.Value <= 0.001f) Close();
            }
        }

        void Draw()
        {
            var T = Theme.Current;
            var r = ImgRect;
            int pad = (int)(32 * _d);
            Present(Rectangle.Inflate(Gfx.Out(r), pad, pad), g =>
            {
                float a = Gfx.Clamp01(_in.Value);
                var rr = Gfx.ScaleAbout(r, 0.94f + 0.06f * a);
                float rad = 8 * _d, hv = _hv.Value;
                Gfx.Shadow(g, rr, rad, 22 * _d, 0.35f * a);
                if (a > 0.02f) Gfx.FillImage(g, rr, rad, _img, 1f, ref _brush); // scale-in only: alpha on a big image is costly
                Gfx.Stroke(g, rr, rad, Gfx.Mix(Gfx.Alpha(T.Hairline, a), Gfx.Alpha(T.Accent, a), hv * 0.8f), Math.Max(1, _d * (1 + hv)));
                if (hv > 0.01f)
                {
                    var cr = CloseRect;
                    Gfx.Fill(g, cr, cr.Height / 2, Color.FromArgb((int)(170 * hv * a), 20, 20, 22));
                    using (var f = new Font(F.Icon.FontFamily, 11 * _d, GraphicsUnit.Pixel))
                        Gfx.Text(g, "\uE711", f, Color.FromArgb((int)(255 * hv * a), 255, 255, 255), cr, F.Center);
                    string z = (int)Math.Round(_z * 100) + "%";
                    using (var f = new Font("Segoe UI Semibold", 11 * _d, GraphicsUnit.Pixel))
                    {
                        var zr = new RectangleF(rr.X + 8 * _d, rr.Bottom - 30 * _d, 52 * _d, 22 * _d);
                        Gfx.Fill(g, zr, zr.Height / 2, Color.FromArgb((int)(170 * hv * a), 20, 20, 22));
                        Gfx.Text(g, z, f, Color.FromArgb((int)(255 * hv * a), 255, 255, 255), zr, F.Center);
                    }
                }
                if (_cp.Value > 0.01f)
                {
                    Gfx.Fill(g, rr, rad, Color.FromArgb((int)(110 * _cp.Value), 0, 0, 0));
                    using (var f = new Font("Segoe UI Semibold", 15 * _d, GraphicsUnit.Pixel))
                        Gfx.Text(g, _cfg.L("Copied", "Скопировано"), f, Color.FromArgb((int)(255 * _cp.Value), 255, 255, 255), rr, F.Center);
                }
            });
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; _hv.Target = 1; _hv.Active = true; Wake(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; if (!_drag) { _hv.Target = 0; _hv.Active = true; Wake(); } base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var c = Cursor.Position;
            if (CloseRect.Contains(c)) { Dismiss(); return; }
            _drag = true; _moved = false;
            _grab = new Point((int)(c.X - _pos.X), (int)(c.Y - _pos.Y));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!_drag) return;
            var c = Cursor.Position;
            var np = new PointF(c.X - _grab.X, c.Y - _grab.Y);
            if (Math.Abs(np.X - _pos.X) + Math.Abs(np.Y - _pos.Y) > 0) { _moved = true; _pos = np; Draw(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { Dismiss(); return; }
            if (e.Button != MouseButtons.Left) return;
            _drag = false;
            if (!_hover) { _hv.Target = 0; _hv.Active = true; Wake(); }
            if (_moved) return;
            long now = _sw.ElapsedMilliseconds;
            if (now - _lastClick < 400)
            {
                _lastClick = 0;
                Clip.Image(_img, null);
                _cp.Target = 1; _cp.Active = true; Wake();
                var t = new Timer { Interval = 900 };
                t.Tick += (s, a) => { t.Stop(); t.Dispose(); if (!IsDisposed) { _cp.Target = 0; _cp.Active = true; Wake(); } };
                t.Start();
            }
            else _lastClick = now;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var c = Cursor.Position;
            float nz = Gfx.Clamp(_z * (e.Delta > 0 ? 1.12f : 1 / 1.12f), 0.08f, 4f);
            _pos = new PointF(c.X - (c.X - _pos.X) * nz / _z, c.Y - (c.Y - _pos.Y) * nz / _z);
            _z = nz;
            Draw();
        }

        public void Dismiss()
        {
            _in.Target = 0; _in.Active = true;
            Wake();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _t.Dispose();
            _brush?.Dispose();
            _img.Dispose();
            base.OnFormClosed(e);
            Native.TrimMemory();
        }
    }
}
