using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace Shade
{
    sealed class WaterSip
    {
        public DateTime At;
        public int Ml;
    }

    /// <summary>What was drunk and when; water.txt in the data folder, "ticks|ml" per line, last 60 days.</summary>
    sealed class WaterLog
    {
        public readonly List<WaterSip> Sips = new List<WaterSip>();
        static string FilePath => Path.Combine(Settings.Dir, "water.txt");

        /// <summary>water.txt couldn't be read; its lines join the log as soon as it can be (see <see cref="Save"/>).</summary>
        public bool Unread { get; private set; }

        public static WaterLog Load()
        {
            var w = new WaterLog();
            w.Unread = !w.Read(true);
            return w;
        }

        bool Read(bool wait)
        {
            var lines = DataFile.Read(FilePath, wait);
            if (lines == null) return false;
            foreach (var line in lines)
            {
                var p = line.Split('|');
                if (p.Length == 2 && long.TryParse(p[0], out long t) && int.TryParse(p[1], out int ml) && ml > 0 && ml <= 5000
                    && t > DateTime.MinValue.Ticks && t < DateTime.MaxValue.Ticks)
                    Sips.Add(new WaterSip { At = new DateTime(t), Ml = ml });
            }
            Sips.Sort((a, b) => a.At.CompareTo(b.At));
            return true;
        }

        /// <summary>After a failed load nothing is written until the file can be read and its lines are added.</summary>
        public bool Save()
        {
            if (Unread)
            {
                if (!Read(false)) return false;
                Unread = false;
            }
            var from = DateTime.Today.AddDays(-60);
            Sips.RemoveAll(s => s.At < from);
            var sb = new StringBuilder();
            foreach (var s in Sips) sb.Append(s.At.Ticks.ToString(CultureInfo.InvariantCulture)).Append('|').AppendLine(s.Ml.ToString(CultureInfo.InvariantCulture));
            return DataFile.Write(FilePath, sb.ToString());
        }

        public List<WaterSip> Today()
        {
            var d = DateTime.Today;
            return Sips.FindAll(s => s.At.Date == d);
        }

        public int TodayMl()
        {
            int sum = 0;
            var d = DateTime.Today;
            foreach (var s in Sips) if (s.At.Date == d) sum += s.Ml;
            return sum;
        }

        public DateTime LastToday()
        {
            var d = DateTime.Today;
            for (int i = Sips.Count - 1; i >= 0; i--) if (Sips[i].At.Date == d) return Sips[i].At;
            return DateTime.MinValue;
        }
    }

    /// <summary>A glass drawn in vector: a slightly tapered tumbler, water up to <c>level</c> (0..1).</summary>
    static class GlassArt
    {
        public static readonly Color Water = Color.FromArgb(255, 64, 160, 255);

        static GraphicsPath Shape(RectangleF r)
        {
            float inset = r.Width * 0.13f, rad = r.Width * 0.12f;
            var p = new GraphicsPath();
            p.AddLine(r.X, r.Y, r.X + inset, r.Bottom - rad);
            p.AddArc(r.X + inset, r.Bottom - 2 * rad, 2 * rad, 2 * rad, 180, -90);
            p.AddLine(r.X + inset + rad, r.Bottom, r.Right - inset - rad, r.Bottom);
            p.AddArc(r.Right - inset - 2 * rad, r.Bottom - 2 * rad, 2 * rad, 2 * rad, 90, -90);
            p.AddLine(r.Right - inset, r.Bottom - rad, r.Right, r.Y);
            return p;   // open at the top
        }

        public static void Draw(Graphics g, RectangleF r, float level, Color outline, float alpha, float stroke = 2f)
        {
            level = Gfx.Clamp01(level);
            using (var shape = Shape(r))
            {
                // glass body: a faint tint so an empty glass still reads as glass
                using (var closed = (GraphicsPath)shape.Clone())
                {
                    closed.CloseFigure();
                    using (var b = new SolidBrush(Gfx.Alpha(Water, 0.08f * alpha))) g.FillPath(b, closed);
                    if (level > 0.001f)
                    {
                        var st = g.Save();
                        g.SetClip(closed, CombineMode.Intersect);
                        float top = r.Y + 4 + (r.Height - 4) * (1 - level);
                        var wr = RectangleF.FromLTRB(r.X - 2, top, r.Right + 2, r.Bottom + 2);
                        using (var lg = new LinearGradientBrush(new RectangleF(wr.X, wr.Y - 1, wr.Width, wr.Height + 2),
                            Gfx.Alpha(Color.FromArgb(255, 110, 190, 255), alpha), Gfx.Alpha(Water, alpha), 90f))
                            g.FillRectangle(lg, wr);
                        // the surface: a lighter line
                        using (var pen = new Pen(Gfx.Alpha(Color.White, 0.55f * alpha), Math.Max(1f, stroke * 0.6f)))
                            g.DrawLine(pen, r.X, top + 0.5f, r.Right, top + 0.5f);
                        g.Restore(st);
                    }
                }
                using (var pen = new Pen(Gfx.Alpha(outline, alpha), stroke) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawPath(pen, shape);
            }
        }
    }

    /// <summary>
    /// "How much did you drink?" — three glasses (empty, half, full) to tap. Slides in at the bottom-right
    /// like the other cards and stays until a glass is chosen or it is closed. Opened by the shortcut it
    /// takes the keyboard (1 2 3, arrows + Enter, Esc) and gives it back afterwards.
    /// </summary>
    sealed class WaterCard : LayeredWindow
    {
        const float CW = 392, CH = 238;
        readonly Rectangle _wa;
        readonly float S;
        readonly string _title, _sub, _close;
        readonly string[] _names, _amounts;
        readonly int[] _ml;
        readonly float _progress;
        readonly bool _focus;
        readonly Action<int> _pick;

        readonly Spring _x = new Spring(0) { Response = 0.42f };
        readonly Spring[] _hov = { new Spring(0) { Response = 0.14f }, new Spring(0) { Response = 0.14f }, new Spring(0) { Response = 0.14f }, new Spring(0) { Response = 0.14f } };
        readonly Spring _press = new Spring(0) { Response = 0.12f };
        readonly Timer _t = new Timer { Interval = 15 };
        readonly Stopwatch _sw = Stopwatch.StartNew();
        double _last;
        int _hover = -1, _sel = 2, _pressed = -1;
        bool _leaving, _picked;
        IntPtr _prevFg;

        /// <param name="glass">glass size, ml</param>
        public WaterCard(Rectangle wa, float scale, bool ru, string title, string sub, float progress, int glass, bool focus, Action<int> pick)
        {
            _wa = wa; S = scale; _title = title; _sub = sub; _progress = progress; _focus = focus; _pick = pick;
            int half = (int)Math.Round(glass / 2.0);
            _ml = new[] { 0, half, glass };
            _names = ru ? new[] { "Не пил", "Пол стакана", "Весь стакан" } : new[] { "Skipped", "Half a glass", "A full glass" };
            string ml = ru ? " мл" : " ml";
            _amounts = new[] { "0" + ml, half + ml, glass + ml };
            _close = ru ? "Закрыть" : "Close";
            _t.Tick += (a, b) => Tick();
        }

        public bool Leaving => _leaving;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _x.Target = 1; _x.Response = 0.42f * Animator.Speed; _x.Active = true;
            if (_focus) TakeKeys();
            Wake();
        }

        /// <summary>Takes the keyboard (the shortcut opened it, or it is brought back by the shortcut).</summary>
        public void TakeKeys()
        {
            var fg = Native.GetForegroundWindow();
            if (fg == Handle) return;
            _prevFg = fg;
            Native.keybd_event(0xE8, 0, 0, UIntPtr.Zero);
            Native.keybd_event(0xE8, 0, 2, UIntPtr.Zero);
            Native.ForceForeground(Handle);
            Draw();
        }

        bool HasKeys => IsHandleCreated && Native.GetForegroundWindow() == Handle;

        void Wake()
        {
            if (_t.Enabled) return;
            _last = _sw.Elapsed.TotalSeconds;
            _t.Start();
        }

        void Tick()
        {
            double now = _sw.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(0.05, now - _last);
            _last = now;
            bool any = false;
            _x.Step(dt); any |= _x.Active;
            _press.Step(dt); any |= _press.Active;
            foreach (var h in _hov) { h.Step(dt); any |= h.Active; }
            if (_leaving && !_x.Active) { _t.Stop(); Close(); return; }
            Draw();
            if (!any) _t.Stop();
        }

        public void Dismiss()
        {
            if (_leaving || IsDisposed) return;
            _leaving = true;
            if (_prevFg != IntPtr.Zero && HasKeys) Native.SetForegroundWindow(_prevFg);
            _prevFg = IntPtr.Zero;
            _x.Target = 0; _x.Active = true;
            Wake();
        }

        void Pick(int i)
        {
            if (_picked || _leaving || i < 0 || i > 2) return;
            _picked = true;
            try { _pick?.Invoke(_ml[i]); } catch { }
            Dismiss();
        }

        RectangleF CardRect()
        {
            float w = CW * S, h = CH * S, m = 16 * S;
            float off = (1 - _x.Value) * (w + m + 8);
            return new RectangleF(_wa.Right - m - w + off, _wa.Bottom - m - h, w, h);
        }

        RectangleF TileRect(int i)
        {
            float gap = 10, tw = (CW - 32 - 2 * gap) / 3;
            return new RectangleF(16 + i * (tw + gap), 84, tw, 138);
        }

        static RectangleF CloseRect() => new RectangleF(CW - 40, 12, 28, 28);

        void Draw()
        {
            var T = Theme.Current;
            var c = CardRect();
            int pad = (int)(30 * S);
            var win = Rectangle.FromLTRB((int)c.X - pad, (int)c.Y - pad, Math.Max(_wa.Right, (int)c.Right + 1), (int)Math.Ceiling(c.Bottom) + pad);
            bool keys = HasKeys;
            Present(win, g =>
            {
                float a = Gfx.Clamp01(_x.Value * 1.6f);
                g.TranslateTransform(c.X, c.Y);
                g.ScaleTransform(S, S);
                var r = new RectangleF(0, 0, CW, CH);
                Gfx.Shadow(g, r, 18, 20, (T.Dark ? 0.5f : 0.2f) * a);
                Gfx.Fill(g, r, 18, Gfx.Alpha(T.Bg, a));
                Gfx.Stroke(g, r, 18, Gfx.Alpha(T.Hairline, a), 1 / S);

                Gfx.Text(g, "\uEB42", F.IconSm, Gfx.Alpha(GlassArt.Water, a), new RectangleF(16, 16, 18, 22), F.Center);
                Gfx.Text(g, _title, F.BodySb, Gfx.Alpha(T.Text, a), new RectangleF(40, 16, CW - 90, 22), F.Left);
                Gfx.Text(g, _sub, F.Small, Gfx.Alpha(T.Text2, a), new RectangleF(16, 42, CW - 32, 18), F.Left);
                var pb = new RectangleF(16, 66, CW - 32, 4);
                Gfx.Fill(g, pb, 2, Gfx.Alpha(T.Sel, a * 1.6f));
                Gfx.Fill(g, new RectangleF(pb.X, pb.Y, Math.Max(4, pb.Width * Gfx.Clamp01(_progress)), pb.Height), 2, Gfx.Alpha(GlassArt.Water, a));

                var cr = CloseRect();
                Gfx.Fill(g, cr, 14, Gfx.Alpha(T.Sel, a * _hov[3].Value * 1.4f));
                Gfx.Text(g, "\uE711", F.IconXs, Gfx.Alpha(T.Text2, a), cr, F.Center);

                for (int i = 0; i < 3; i++)
                {
                    float hv = Math.Max(_hov[i].Value, keys && _sel == i ? 0.6f : 0);
                    var tr = Gfx.ScaleAbout(TileRect(i), 1 + 0.02f * hv - (_pressed == i ? 0.04f * _press.Value : 0));
                    Gfx.Fill(g, tr, 14, Gfx.Alpha(Gfx.Mix(T.Card, T.CardHover, hv), a * (1 + hv)));
                    if (keys && _sel == i) Gfx.Stroke(g, RectangleF.Inflate(tr, 2, 2), 16, Gfx.Alpha(T.Accent, a), 2f);
                    var gr = new RectangleF(tr.X + tr.Width / 2 - 24, tr.Y + 16, 48, 62);
                    GlassArt.Draw(g, gr, i * 0.5f, Gfx.Mix(T.Text2, GlassArt.Water, 0.35f + 0.4f * hv), a);
                    Gfx.Text(g, _names[i], F.SmallSb, Gfx.Alpha(T.Text, a), new RectangleF(tr.X + 4, tr.Y + 88, tr.Width - 8, 20), F.Center);
                    Gfx.Text(g, _amounts[i], F.Caption, Gfx.Alpha(T.Text2, a), new RectangleF(tr.X + 4, tr.Y + 108, tr.Width - 8, 16), F.Center);
                    if (keys)
                    {
                        var kb = new RectangleF(tr.X + 8, tr.Y + 8, 18, 18);
                        Gfx.Fill(g, kb, 5, Gfx.Alpha(T.Sel, a * 1.4f));
                        Gfx.Text(g, (i + 1).ToString(), F.Key, Gfx.Alpha(T.Text2, a), kb, F.Center);
                    }
                }
            });
        }

        int HitAt(Point screen)
        {
            var c = CardRect();
            var p = new PointF((screen.X - c.X) / S, (screen.Y - c.Y) / S);
            if (CloseRect().Contains(p)) return 3;
            for (int i = 0; i < 3; i++) if (TileRect(i).Contains(p)) return i;
            return -1;
        }

        void SetHover(int h)
        {
            if (h == _hover) return;
            if (_hover >= 0) { _hov[_hover].Target = 0; _hov[_hover].Active = true; }
            _hover = h;
            if (h >= 0) { _hov[h].Target = 1; _hov[h].Active = true; }
            Wake();
        }

        protected override void OnMouseMove(MouseEventArgs e) => SetHover(HitAt(Cursor.Position));
        protected override void OnMouseLeave(EventArgs e) { SetHover(-1); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _pressed = HitAt(Cursor.Position);
            _press.Target = 1; _press.Active = true; Wake();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _press.Target = 0; _press.Active = true; Wake();
            int h = HitAt(Cursor.Position);
            int was = _pressed;
            _pressed = -1;
            if (e.Button == MouseButtons.Right) { Dismiss(); return; }
            if (e.Button != MouseButtons.Left || h != was) return;
            if (h == 3) Dismiss();
            else if (h >= 0) Pick(h);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_KEYDOWN || m.Msg == Native.WM_SYSKEYDOWN)
            {
                int vk = m.WParam.ToInt32();
                if (vk >= '1' && vk <= '3') Pick(vk - '1');
                else if (vk >= 0x61 && vk <= 0x63) Pick(vk - 0x61);
                else if (vk == 0x25) { _sel = Math.Max(0, _sel - 1); Draw(); }
                else if (vk == 0x27) { _sel = Math.Min(2, _sel + 1); Draw(); }
                else if (vk == 0x0D || vk == 0x20) Pick(_sel);
                else if (vk == 0x1B) Dismiss();
                return;
            }
            if (m.Msg == Native.WM_CHAR || m.Msg == Native.WM_SYSCHAR || m.Msg == Native.WM_KEYUP || m.Msg == Native.WM_SYSKEYUP) return;
            base.WndProc(ref m);
            if (m.Msg == 0x0006 /* WM_ACTIVATE */ && IsHandleCreated && !_leaving) BeginInvoke(new Action(Draw));
        }

        protected override bool ProcessDialogKey(Keys keyData) => false;
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => false;

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _t.Dispose();
            base.OnFormClosed(e);
        }
    }
}
