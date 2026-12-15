using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Shade
{
    /// <summary>
    /// Notification card in the bottom-right corner. Slides in from the screen
    /// edge and leaves the same way. Cards stack; when one leaves, the others
    /// glide into place. Never takes focus. Hover pauses auto-dismiss.
    /// </summary>
    sealed class CardToast : LayeredWindow
    {
        public sealed class Btn
        {
            public string Text; public Action Act; public bool Primary;
            public Btn(string t, Action a, bool primary = false) { Text = t; Act = a; Primary = primary; }
        }

        static readonly List<CardToast> Open = new List<CardToast>();
        /// <summary>Don't play the default alert (the caller plays its own sound).</summary>
        public bool Silent;
        const float CW = 340, GAP = 10;

        readonly Rectangle _wa;
        readonly float S;
        readonly float CH;
        readonly Bitmap _thumb;
        TextureBrush _brush;
        readonly Color? _swatch;
        readonly string _title, _sub, _link;
        readonly Btn[] _btns;
        readonly bool _sticky;
        readonly Action _body;
        readonly int _lifeMs;

        readonly Spring _x = new Spring(0) { Response = 0.42f };
        readonly Spring _y = new Spring(0) { Response = 0.35f, Eps = 0.2f };
        readonly Spring _press = new Spring(0) { Response = 0.12f };
        readonly Timer _t = new Timer { Interval = 15 };
        readonly Stopwatch _sw = Stopwatch.StartNew();
        double _last;
        long _holdFrom;
        bool _hover, _leaving;
        int _hoverBtn = -1;
        RectangleF[] _btnRects = new RectangleF[0];

        public CardToast(Rectangle wa, float scale, string title, string sub, string link = null,
            Bitmap thumb = null, Color? swatch = null, Btn[] buttons = null, Action body = null, bool sticky = false, int lifeMs = 3400)
        {
            _wa = wa; S = scale; _title = title; _sub = sub; _link = link; _thumb = thumb; _swatch = swatch;
            _btns = buttons ?? new Btn[0]; _body = body; _sticky = sticky; _lifeMs = lifeMs;
            CH = _btns.Length > 0 ? 128 : 88;
            _t.Tick += (a, b) => Tick();
        }

        float SlotOffset()
        {
            float off = 0;
            foreach (var c in Open) { if (c == this) break; if (!c._leaving) off += c.CH + GAP; }
            return off;
        }

        static void Restack()
        {
            foreach (var c in Open) { c._y.Target = c.SlotOffset(); c._y.Active = true; c.Wake(); }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Open.Add(this);
            _y.Value = _y.Target = SlotOffset();
            _x.Target = 1; _x.Response = 0.42f * Animator.Speed; _x.Active = true;
            _holdFrom = _sw.ElapsedMilliseconds;
            if (_sticky && !Silent) try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
            Wake();
        }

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
            _x.Step(dt); _y.Step(dt); _press.Step(dt);
            if (_hover) _holdFrom = _sw.ElapsedMilliseconds;
            if (!_sticky && !_leaving && _sw.ElapsedMilliseconds - _holdFrom > _lifeMs) Dismiss();
            if (_leaving && !_x.Active) { _t.Stop(); Close(); return; }
            Draw();
            if (_sticky && !_leaving && !_x.Active && !_y.Active && !_press.Active) _t.Stop(); // idle until touched
        }

        public void Dismiss()
        {
            if (_leaving || IsDisposed) return;
            _leaving = true;
            _x.Target = 0; _x.Active = true;
            Restack();
            Wake();
        }

        RectangleF CardRect()
        {
            float w = CW * S, h = CH * S, m = 16 * S;
            float off = (1 - _x.Value) * (w + m + 8);
            return new RectangleF(_wa.Right - m - w + off, _wa.Bottom - m - h - _y.Value * S, w, h);
        }

        void Draw()
        {
            var T = Theme.Current;
            var c = CardRect();
            int pad = (int)(30 * S);
            var win = Rectangle.FromLTRB((int)c.X - pad, (int)c.Y - pad, Math.Max(_wa.Right, (int)c.Right + 1), (int)Math.Ceiling(c.Bottom) + pad);
            Present(win, g =>
            {
                float a = Gfx.Clamp01(_x.Value * 1.6f);
                g.TranslateTransform(c.X, c.Y);
                g.ScaleTransform(S, S);
                var r = Gfx.ScaleAbout(new RectangleF(0, 0, CW, CH), 1 - 0.02f * _press.Value);
                Gfx.Shadow(g, r, 16, 18, (T.Dark ? 0.5f : 0.2f) * a);
                Gfx.Fill(g, r, 16, Gfx.Alpha(T.Bg, a));
                Gfx.Stroke(g, r, 16, Gfx.Alpha(T.Hairline, a), 1 / S);

                float tx = r.X + 16;
                if (_thumb != null)
                {
                    var tr = new RectangleF(r.X + 12, r.Y + 12, 100, 64);
                    Gfx.FillImage(g, tr, 8, _thumb, a, ref _brush);
                    Gfx.Stroke(g, tr, 8, Gfx.Alpha(T.Hairline, a), 1 / S);
                    tx = tr.Right + 14;
                }
                else if (_swatch.HasValue)
                {
                    var sr = new RectangleF(r.X + 14, r.Y + 16, 56, 56);
                    Gfx.Fill(g, sr, 12, Gfx.Alpha(_swatch.Value, a));
                    Gfx.Stroke(g, sr, 12, Gfx.Alpha(T.Hairline, a), 1 / S);
                    tx = sr.Right + 14;
                }
                float tw = r.Right - tx - 14;
                Gfx.Text(g, _title, F.BodySb, Gfx.Alpha(T.Text, a), new RectangleF(tx, r.Y + 14, tw, 20), F.Left);
                Gfx.Text(g, _sub, F.Small, Gfx.Alpha(T.Text2, a), new RectangleF(tx, r.Y + 36, tw, 18), F.Left);
                if (_link != null) Gfx.Text(g, _link, F.Caption, Gfx.Alpha(T.Accent, a), new RectangleF(tx, r.Y + 56, tw, 16), F.Left);

                _btnRects = new RectangleF[_btns.Length];
                float bx = r.Right - 12;
                for (int i = _btns.Length - 1; i >= 0; i--)
                {
                    var b = _btns[i];
                    float bw = Gfx.MeasureW(g, b.Text, F.SmallSb) + 28;
                    var br = new RectangleF(bx - bw, r.Bottom - 12 - 32, bw, 32);
                    bx = br.X - 8;
                    _btnRects[i] = br;
                    float hv = _hoverBtn == i ? 1 : 0;
                    if (b.Primary)
                    {
                        Gfx.Fill(g, br, 9, Gfx.Alpha(T.Accent, a * (0.9f + 0.1f * hv)));
                        Gfx.Text(g, b.Text, F.SmallSb, Gfx.Alpha(Color.White, a), br, F.Center);
                    }
                    else
                    {
                        Gfx.Fill(g, br, 9, Gfx.Alpha(T.Sel, a * (1.3f + hv)));
                        Gfx.Text(g, b.Text, F.SmallSb, Gfx.Alpha(T.Text, a), br, F.Center);
                    }
                }
            });
        }

        int BtnAt(Point screen)
        {
            var c = CardRect();
            var p = new PointF((screen.X - c.X) / S, (screen.Y - c.Y) / S);
            for (int i = 0; i < _btnRects.Length; i++) if (_btnRects[i].Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _hoverBtn = -1; Draw(); base.OnMouseLeave(e); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int b = BtnAt(Cursor.Position);
            if (b != _hoverBtn) { _hoverBtn = b; Draw(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _press.Target = 1; _press.Active = true; Wake();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _press.Target = 0; _press.Active = true; Wake();
            if (e.Button == MouseButtons.Right) { Dismiss(); return; }
            if (e.Button != MouseButtons.Left) return;
            int b = BtnAt(Cursor.Position);
            try
            {
                if (b >= 0) _btns[b].Act?.Invoke();
                else _body?.Invoke();
            }
            catch { }
            Dismiss();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            Open.Remove(this);
            Restack();
            _t.Dispose();
            _brush?.Dispose();
            _thumb?.Dispose();
            base.OnFormClosed(e);
        }
    }
}
