using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Shade
{
    sealed partial class ShadeForm
    {
        static readonly double[] KeepOptions = { 0, 1, 7, 30 };
        static readonly Color RecRed = Color.FromArgb(255, 255, 69, 58);

        Color C(Color c, float k = 1) => Color.FromArgb((int)Gfx.Clamp(c.A * _alpha * k, 0, 255), c);
        float H(string id) => _a["hov:" + id];
        float P(string id) => _a["prs:" + id];
        RectangleF? _hitClip;

        void AddHit(string id, RectangleF r, Action click)
        {
            if (_hitClip.HasValue)
            {
                r = RectangleF.Intersect(r, _hitClip.Value);
                if (r.Width <= 0 || r.Height <= 0) return;
            }
            _hits.Add(new Hit { Id = id, R = r, Click = click });
        }

        bool KSel(int page, int i) => _kbd && !_side && _ksel[page] == i;

        void Ring(Graphics g, RectangleF r, float rad)
        {
            Gfx.Stroke(g, RectangleF.Inflate(r, 2, 2), rad + 2, C(T.Accent), 2f);
        }

        void KeyBadge(Graphics g, string s, RectangleF r)
        {
            Gfx.Fill(g, r, 5, C(T.Sel, 1.4f));
            Gfx.Text(g, s, F.Key, C(T.Text2), r, F.Center);
        }

        // ───────── pill & panel ─────────

        Color PillColor(float pulse) => Gfx.Mix(_rec != null ? RecRed : T.Pill, _pulseColor ?? T.Accent, pulse);

        void DrawPill(Graphics g, RectangleF pill, float hint, float pulse, float d)
        {
            float rad = Math.Min(pill.Width, pill.Height) / 2;
            Gfx.Fill(g, pill, rad, PillColor(pulse));
            float prog = BarProgress(out var fill);
            if (prog >= 0 && _rec == null)
            {
                // an active timer fills the bar as time passes
                var st = g.Save();
                using (var path = Gfx.Round(pill, rad)) g.SetClip(path, CombineMode.Intersect);
                var f = _cfg.Edge < 2
                    ? new RectangleF(pill.X, pill.Y, pill.Width * prog, pill.Height)
                    : new RectangleF(pill.X, pill.Bottom - pill.Height * prog, pill.Width, pill.Height * prog);
                using (var b = new SolidBrush(Gfx.Alpha(fill, 0.95f))) g.FillRectangle(b, f);
                g.Restore(st);
            }
            Gfx.Stroke(g, RectangleF.Inflate(pill, 0.5f, 0.5f), rad + 0.5f, Gfx.Alpha(T.PillBorder, 0.7f + 0.3f * hint), Math.Max(1f, d * 0.8f));
        }

        void Draw(Graphics g)
        {
            _hits.Clear();
            float p = Gfx.Clamp01(_a["p"]), hint = Gfx.Clamp01(_a["hint"]), pulse = Gfx.Clamp01(_a["pulse"]);

            if (_dragging || _pillSprung)
            {
                DrawPill(g, SpringRect(), 1, pulse, _dragging ? _dD : _d);
                return;
            }
            if (_suppressed && _state == St.Collapsed && p < 0.002f) return;

            // Hidden bar: nothing on the edge (so hovering does nothing) except a short flash on capture.
            bool hidden = _cfg.HideBar;
            // nearly invisible hover strip along the edge (alpha 1 still receives the mouse)
            if (!hidden) using (var zb = new SolidBrush(Color.FromArgb(1, 0, 0, 0))) g.FillRectangle(zb, _zone);

            var pill = PillRect(hint, pulse);
            if (p < 0.002f) { if (!hidden || pulse > 0.01f) DrawPill(g, pill, hint, pulse, _d); return; }

            // Morph pill → panel: the panel grows out of the bar and returns into it.
            var r = Gfx.Lerp(pill, _panel, p);
            float rad = Math.Min(Math.Min(r.Width, r.Height) / 2, Gfx.Lerp(Math.Min(pill.Width, pill.Height) / 2, 18 * S, p));
            Gfx.Shadow(g, r, rad, 30 * S * p, (T.Dark ? 0.55f : 0.2f) * p);
            float bgk = Gfx.Clamp01(p * 2.5f);
            using (var path = Gfx.Round(r, rad))
            {
                using (var b = new SolidBrush(Gfx.Mix(PillColor(pulse), T.Bg, bgk))) g.FillPath(b, path);
                using (var pen = new Pen(Gfx.Mix(T.PillBorder, T.Hairline, bgk), 1f)) g.DrawPath(pen, path);

                float ca = Gfx.Smooth((p - 0.45f) / 0.55f);
                if (ca <= 0.001f) return;
                var st = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                float k = (1 - ca) * 10 * S, ox = 0, oy = 0;
                switch (_cfg.Edge) { case 0: oy = -k; break; case 1: oy = k; break; case 2: ox = -k; break; default: ox = k; break; }
                g.TranslateTransform(_panel.X + ox, _panel.Y + oy);
                g.ScaleTransform(S, S);
                _alpha = ca;
                DrawSidebar(g);
                float pg = _a.Get("page", 1);
                _alpha = ca * pg;
                g.TranslateTransform((1 - pg) * 8, 0);
                switch (_page)
                {
                    case PShots: DrawShots(g); break;
                    case PRec: DrawRec(g); break;
                    case POften: DrawFields(g); break;
                    case PNote: DrawNote(g); break;
                    case PTimers: DrawTimers(g); break;
                    case PPomo: DrawPomodoro(g); break;
                    case PWater: DrawWater(g); break;
                    case PColors: DrawColors(g); break;
                    default: DrawSettings(g); break;
                }
                _hitClip = null;
                g.Restore(st);
                _alpha = 1;
            }
        }

        // ───────── sidebar ─────────

        // the list tightens on a short panel so all sections fit above Settings
        float SidePitch => Math.Min(38, (PH - 106) / (NPages - 2));
        float SideH => Math.Min(36, SidePitch - 2);
        float SideY(int i) => i < PSettings ? 14 + i * SidePitch : PH - 14 - 36;
        float SideHOf(int i) => i < PSettings ? SideH : 36;
        static readonly string[] NavGlyph = { "", "", "", "", "", "", "", "", "" };

        string NavLabel(int i)
        {
            switch (i)
            {
                case PShots: return L("Screenshots", "Скриншоты");
                case PRec: return L("Recording", "Запись экрана");
                case POften: return L("Often in use", "Часто нужное");
                case PNote: return L("Notes", "Заметки");
                case PTimers: return L("Timers", "Таймеры");
                case PPomo: return L("Pomodoro", "Помодоро");
                case PWater: return L("Water", "Водный баланс");
                case PColors: return L("Colors", "Цвета");
                default: return L("Settings", "Настройки");
            }
        }

        void DrawSidebar(Graphics g)
        {
            using (var b = new SolidBrush(C(T.Sidebar))) g.FillRectangle(b, 0, 0, SB, PH);
            using (var pen = new Pen(C(T.Hairline), 1 / S)) g.DrawLine(pen, SB, 0, SB, PH);

            float sy = _a.Get("sel", SideY(_page)), sh = SideHOf(_page);
            Gfx.Fill(g, new RectangleF(10, sy, SB - 20, sh), 9, C(T.Sel, 1.4f));
            if (_kbd && _side) Ring(g, new RectangleF(10, sy, SB - 20, sh), 9);

            for (int i = 0; i < NPages; i++)
            {
                int ii = i;
                var r = new RectangleF(10, SideY(i), SB - 20, SideHOf(i));
                string id = "nav:" + i;
                bool sel = i == _page;
                if (!sel) Gfx.Fill(g, r, 9, C(T.Sel, H(id) * 0.8f + P(id) * 0.6f));
                var gc = sel ? T.Accent : T.Text2;
                if (i == PRec && _rec != null) gc = RecRed;
                if (i == PPomo && _pRun) gc = PhaseColor(_pPhase);
                Gfx.Text(g, NavGlyph[i], F.Icon, C(gc), new RectangleF(r.X + 8, r.Y, 26, r.Height), F.Center);
                Gfx.Text(g, NavLabel(i), sel ? F.BodySb : F.Body, C(T.Text), new RectangleF(r.X + 42, r.Y, r.Width - 70, r.Height), F.Left);
                KeyBadge(g, PageKey(i).ToString(), new RectangleF(r.Right - 26, r.Y + (r.Height - 18) / 2, 18, 18));
                if (i == PSettings && _upd.State == Updater.St.Available)
                    Gfx.Fill(g, new RectangleF(r.X + 27, r.Y + 7, 8, 8), 4, C(T.Accent));   // an update is waiting
                AddHit(id, r, () => { GoPage(ii); EnsureFocus(); });
            }
        }

        void Header(Graphics g, string title, string sub)
        {
            Gfx.Text(g, title, F.Title, C(T.Text), new RectangleF(CX, 16, CW - 200, 30), F.Left);
            if (sub != null) Gfx.Text(g, sub, F.Small, C(T.Text2), new RectangleF(CX, 46, CW, 18), F.Left);
        }

        /// <summary>Small text button at the top-right. Returns the left edge for the next one.</summary>
        float HeaderButton(Graphics g, string glyph, string text, string id, Action act, float right, Color? color = null)
        {
            var col = color ?? T.Accent;
            float w = Gfx.MeasureW(g, text, F.SmallSb) + (glyph != null ? 40 : 22);
            var r = new RectangleF(right - w, 16, w, 28);
            Gfx.Fill(g, r, 8, C(T.Sel, H(id) * 1.2f + P(id)));
            float tx = r.X + 11;
            if (glyph != null) { Gfx.Text(g, glyph, F.IconXs, C(col), new RectangleF(r.X + 10, r.Y, 14, r.Height), F.Center); tx += 18; }
            Gfx.Text(g, text, F.SmallSb, C(col), new RectangleF(tx, r.Y, r.Right - tx - 8, r.Height), F.Left);
            AddHit(id, r, act);
            return r.X - 6;
        }

        /// <summary>Rounded chip with optional glyph; returns its rect.</summary>
        RectangleF ChipAt(Graphics g, float x, float y, float h, string glyph, string text, Font f, Color fg, Color bg, string id = null, Action act = null)
        {
            float w = Gfx.MeasureW(g, text, f) + (glyph != null ? 36 : 22);
            var r = new RectangleF(x, y, w, h);
            Gfx.Fill(g, r, h / 2, C(bg, 1 + (id != null ? H(id) * 0.6f + P(id) * 0.4f : 0)));
            float tx = r.X + 11;
            if (glyph != null) { Gfx.Text(g, glyph, F.IconXs, C(fg), new RectangleF(r.X + 9, r.Y, 14, h), F.Center); tx += 16; }
            Gfx.Text(g, text, f, C(fg), new RectangleF(tx, r.Y, w, h), F.Left);
            if (id != null) AddHit(id, r, act);
            return r;
        }

        // ───────── scrolling ─────────

        float BeginScroll(Graphics g, int page, RectangleF area, out GraphicsState st)
        {
            _viewH[page] = area.Height;
            float sc = _a.Get("scroll:" + page, 0);
            st = g.Save();
            g.SetClip(area, CombineMode.Intersect);
            _hitClip = area;
            return sc;
        }

        void EndScroll(Graphics g, int page, GraphicsState st, RectangleF area, float contentH)
        {
            g.Restore(st);
            _hitClip = null;
            _contentH[page] = contentH;
            float sc = _a["scroll:" + page];
            float max = Math.Max(0, contentH - area.Height);
            if (_scrollT[page] > max) { _scrollT[page] = max; _a.To("scroll:" + page, max, 0.22f, 1, 0, 0.3f); _wantFrames = true; }
            if (sc > 1) using (var pen = new Pen(C(T.Hairline), 1 / S)) g.DrawLine(pen, area.X, area.Y, area.Right, area.Y);
            if (max > 0)
            {
                float vh = area.Height, th = Math.Max(24, vh * vh / contentH), ty = area.Y + (vh - th) * Gfx.Clamp01(sc / max);
                Gfx.Fill(g, new RectangleF(area.Right - 3, ty, 3, th), 1.5f, C(T.Text3, 0.5f));
            }
        }

        RectangleF ScrollArea(float top) => new RectangleF(CX - 12, top, CW + 24, PH - 14 - top);

        // ───────── Screenshots ─────────

        /// <summary>How to capture. With Ctrl for text the footer needs the short form: it has about 360 px beside the folder link.</summary>
        string CaptureHint(bool brief = false)
        {
            string key = _cfg.HotVk == 0 ? "AltGr" : _cfg.HotkeyText();
            if (!TextOnRelease)
                return _cfg.HotVk == 0
                    ? L("Hold AltGr — area  ·  Double-tap — full screen  ·  Shift on release — edit", "Удерживайте AltGr — область  ·  Дважды — экран  ·  Shift — редактор")
                    : L(key + " — area  ·  Twice — full screen  ·  Shift on release — edit", key + " — область  ·  Дважды — экран  ·  Shift — редактор");
            if (brief) return L(key + " — area  ·  ×2 — full screen  ·  Shift — edit  ·  Ctrl — text", key + " — область  ·  ×2 — экран  ·  Shift — правка  ·  Ctrl — текст");
            return _cfg.HotVk == 0
                ? L("Hold AltGr — area  ·  Double-tap — full screen  ·  Shift on release — edit  ·  Ctrl — text", "Удерживайте AltGr — область  ·  Дважды — экран  ·  Shift — редактор  ·  Ctrl — текст")
                : L(key + " — area  ·  Twice — full screen  ·  Shift on release — edit  ·  Ctrl — text", key + " — область  ·  Дважды — экран  ·  Shift — редактор  ·  Ctrl — текст");
        }

        void DrawShots(Graphics g)
        {
            Header(g, L("Screenshots", "Скриншоты"), L("Click to copy  ·  keys: 1–0 copy, P pin, F2 edit, X extract text", "Клик или 1–0 — копировать  ·  P закрепить, F2 править, X извлечь текст"));
            var items = _store.Items;
            const float gap = 10;
            var area = new RectangleF(CX - 12, 72, CW + 24, PH - 50 - 72);
            GridCell(CW, area.Height - 12, 3, 2, gap, out float cw, out float ch);
            _rowH[PShots] = ch + gap;

            if (items.Count == 0)
            {
                Gfx.Text(g, "", F.IconLg, C(T.Text3), new RectangleF(CX, 128, CW, 40), F.Center);
                Gfx.Text(g, L("No screenshots yet", "Пока нет снимков"), F.BodySb, C(T.Text2), new RectangleF(CX, 180, CW, 22), F.Center);
                Gfx.Text(g, CaptureHint(), F.Caption, C(T.Text3), new RectangleF(CX, 204, CW, 20), F.Center);
            }

            int count = Math.Min(items.Count, ShotStore.Max);
            float sc = BeginScroll(g, PShots, area, out var st);
            float top = area.Y + 6 - sc;
            for (int i = 0; i < count; i++)
            {
                int col = i % 3, row = i / 3, idx = i;
                var r = new RectangleF(CX + col * (cw + gap), top + row * (ch + gap), cw, ch);
                string id = "shot:" + i, oid = "open:" + i, pid = "pin:" + i, eid = "ed:" + i, tid = "txt:" + i;
                float hv = Math.Max(Math.Max(Math.Max(H(id), H(oid)), Math.Max(H(pid), H(eid))), H(tid));
                if (KSel(PShots, i)) hv = Math.Max(hv, 0.6f);
                float pr = P(id), cp = _a["cp:" + id];
                var rr = Gfx.ScaleAbout(r, 1 + 0.03f * hv - 0.04f * pr);
                var shot = items[i];
                Gfx.FillImage(g, rr, 8, shot.Thumb, _alpha, ref shot.Brush);
                Gfx.Stroke(g, rr, 8, C(T.Hairline), 1 / S);
                if (KSel(PShots, i)) Ring(g, rr, 8);

                bool reading = _reading != null && shot.Path == _reading;
                float ov = reading ? 1 : Math.Max(hv, cp);
                if (ov > 0.01f) Gfx.Fill(g, rr, 8, C(Color.FromArgb(90, 0, 0, 0), ov));
                if (reading)
                    Gfx.Text(g, L("Extracting text…", "Извлекаю текст…"), F.Caption, C(Color.White), new RectangleF(rr.X, rr.Y + rr.Height / 2 - 8, rr.Width, 16), F.Center);
                else if (cp > 0.01f)
                {
                    Gfx.Text(g, "", F.Icon, C(Color.White, cp), new RectangleF(rr.X, rr.Y + rr.Height / 2 - 20, rr.Width, 20), F.Center);
                    Gfx.Text(g, L("Copied", "Скопировано"), F.Caption, C(Color.White, cp), new RectangleF(rr.X, rr.Y + rr.Height / 2 + 2, rr.Width, 16), F.Center);
                }
                else if (hv > 0.01f)
                    Gfx.Text(g, "", F.Icon, C(Color.White, hv), new RectangleF(rr.X, rr.Y + 8, rr.Width, rr.Height), F.Center);

                if (_kbd && i < 10)
                    KeyBadge(g, ((i + 1) % 10).ToString(), new RectangleF(rr.X + 5, rr.Bottom - 21, 16, 16));

                var ob = new RectangleF(rr.Right - 25, rr.Y + 4, 21, 21);
                var pb = new RectangleF(ob.X - 24, ob.Y, 21, 21);
                var eb = new RectangleF(pb.X - 24, ob.Y, 21, 21);
                var tb = new RectangleF(eb.X - 24, ob.Y, 21, 21);
                if (hv > 0.01f)
                {
                    MiniButton(g, tb, "", hv, H(tid)); // extract text
                    MiniButton(g, eb, "", hv, H(eid));
                    MiniButton(g, pb, "", hv, H(pid));
                    MiniButton(g, ob, "", hv, H(oid));
                }
                AddHit(id, r, () => CopyShot(idx));
                if (hv > 0.01f)
                {
                    // the name of the hovered button: the same words as on the card after a capture
                    MiniLabel(g, rr, tb, L("Extract text", "Извлечь текст"), H(tid));
                    MiniLabel(g, rr, eb, L("Edit", "Править"), H(eid));
                    MiniLabel(g, rr, pb, L("Pin", "Закрепить"), H(pid));
                    MiniLabel(g, rr, ob, L("Open", "Открыть"), H(oid));
                }
                AddHit(tid, tb, () => ExtractShotText(idx));
                AddHit(eid, eb, () => AnnotateShot(idx));
                AddHit(pid, pb, () => PinShot(idx));
                AddHit(oid, ob, () => OpenShot(idx));
            }
            int rows = (count + 2) / 3;
            EndScroll(g, PShots, st, area, rows == 0 ? 0 : 12 + rows * ch + (rows - 1) * gap);

            if (items.Count > 0)
                Gfx.Text(g, CaptureHint(true), F.Caption, C(T.Text3), new RectangleF(CX, PH - 40, CW - 120, 22), F.Left);
            FooterLink(g, L("Open folder", "Открыть папку"), "folder", OpenFolder);
        }

        /// <summary>16:9 cells in <paramref name="cols"/> columns, with at least <paramref name="rows"/> rows fully visible.</summary>
        static void GridCell(float width, float height, int cols, int rows, float gap, out float cw, out float ch)
        {
            cw = (width - (cols - 1) * gap) / cols;
            ch = cw * 9 / 16;
            float maxH = (height - (rows - 1) * gap) / rows;
            if (ch > maxH) { ch = Math.Max(20, maxH); cw = ch * 16 / 9; }
        }

        readonly float[] _rowH = new float[NPages];   // grid row pitch, for keyboard scrolling

        void FooterLink(Graphics g, string link, string id, Action act)
        {
            float lw = Gfx.MeasureW(g, link, F.SmallSb) + 16;
            var lr = new RectangleF(CX + CW - lw + 8, PH - 42, lw, 26);
            Gfx.Fill(g, lr, 8, C(T.Sel, H(id) + P(id)));
            Gfx.Text(g, link, F.SmallSb, C(T.Accent), lr, F.Center);
            AddHit(id, lr, act);
        }

        void MiniButton(Graphics g, RectangleF r, string glyph, float vis, float hov)
        {
            Gfx.Fill(g, r, r.Height / 2, C(Color.FromArgb(130, 0, 0, 0), vis * (1 + hov * 0.7f)));
            Gfx.Text(g, glyph, F.IconXs, C(Color.White, vis), r, F.Center);
        }

        /// <summary>A mini-button's name in a small pill under it, kept inside the tile; fades with the hover.</summary>
        void MiniLabel(Graphics g, RectangleF tile, RectangleF btn, string text, float v)
        {
            if (v < 0.01f) return;
            float w = Gfx.MeasureW(g, text, F.Caption) + 14, h = 18;
            float x = Gfx.Clamp(btn.X + btn.Width / 2 - w / 2, tile.X + 4, tile.Right - 4 - w);
            var r = new RectangleF(x, btn.Bottom + 4, w, h);
            Gfx.Fill(g, r, h / 2, C(Color.FromArgb(190, 0, 0, 0), v));
            Gfx.Text(g, text, F.Caption, C(Color.White, v), r, F.Center);
        }

        // ───────── Recording ─────────

        string Clock(TimeSpan t) => ((int)t.TotalHours > 0 ? (int)t.TotalHours + ":" + t.Minutes.ToString("00") : t.Minutes.ToString()) + ":" + t.Seconds.ToString("00");

        void DrawRec(Graphics g)
        {
            bool rec = _rec != null;
            Header(g, L("Screen recording", "Запись экрана"),
                L("MP4  ·  video, system sound and microphone on separate tracks", "MP4  ·  видео, звук системы и микрофон — отдельными дорожками"));

            // sound sources — chosen before starting
            string lbl = L("Record sound:", "Записывать звук:");
            Gfx.Text(g, lbl, F.Small, C(T.Text2), new RectangleF(CX, 76, 160, 30), F.Left);
            float x = CX + Gfx.MeasureW(g, lbl, F.Small) + 12;
            x = SourceChip(g, "src:sys", "", L("System", "Система"), _cfg.RecSys, x, "1", rec ? null : (Action)ToggleRecSys) + 8;
            SourceChip(g, "src:mic", "", L("Microphone", "Микрофон"), _cfg.RecMic, x, "2", rec ? null : (Action)ToggleRecMic);

            const float by = 118, bh = 58;
            if (!rec)
            {
                float bw = (CW - 10) / 2;
                RecButton(g, new RectangleF(CX, by, bw, bh), "rec:area", false, L("Record an area", "Записать область"), L("Select with the mouse", "Выделить мышью"), "A", () => StartRecording(false));
                RecButton(g, new RectangleF(CX + bw + 10, by, bw, bh), "rec:full", true, L("Record the screen", "Записать экран"), L("Monitor under the cursor", "Монитор под курсором"), "S", () => StartRecording(true));
            }
            else
            {
                var r = new RectangleF(CX, by, CW, bh);
                string id = "rec:stop";
                Gfx.Fill(g, Gfx.ScaleAbout(r, 1 - 0.015f * P(id)), 12, C(RecRed, 0.9f + 0.1f * H(id)));
                Gfx.Fill(g, new RectangleF(r.X + 20, r.Y + bh / 2 - 7, 14, 14), 3, C(Color.White));
                Gfx.Text(g, (_recStopping ? L("Saving…", "Сохранение…") : L("Stop recording", "Остановить запись")), F.BodySb, C(Color.White), new RectangleF(r.X + 48, r.Y, 260, bh), F.Left);
                Gfx.Text(g, Clock(_rec.Elapsed), F.Num, C(Color.White), new RectangleF(r.Right - 130, r.Y, 110, bh), F.Right);
                AddHit(id, r, StopRecording);
            }

            // recent recordings
            var items = _videos.Items;
            const float gap = 10;
            var area = new RectangleF(CX - 12, 188, CW + 24, PH - 50 - 188);
            GridCell(CW, area.Height - 12, 3, 1, gap, out float cw, out float ch);
            _rowH[PRec] = ch + gap;
            if (items.Count == 0)
                Gfx.Text(g, L("Recordings will appear here", "Здесь появятся записи"), F.Body, C(T.Text3), new RectangleF(CX, area.Y + 30, CW, 22), F.Center);
            int count = Math.Min(items.Count, VideoStore.Show);
            float sc = BeginScroll(g, PRec, area, out var st);
            float top = area.Y + 6 - sc;
            for (int i = 0; i < count; i++)
            {
                int idx = i;
                var v = items[i];
                var r = new RectangleF(CX + (i % 3) * (cw + gap), top + (i / 3) * (ch + gap), cw, ch);
                string id = "vid:" + i, fid = "vdir:" + i;
                float hv = Math.Max(H(id), H(fid));
                if (KSel(PRec, i)) hv = Math.Max(hv, 0.6f);
                var rr = Gfx.ScaleAbout(r, 1 + 0.03f * hv - 0.04f * P(id));
                if (v.Thumb != null) Gfx.FillImage(g, rr, 8, v.Thumb, _alpha, ref v.Brush);
                else Gfx.Fill(g, rr, 8, C(T.Card));
                Gfx.Stroke(g, rr, 8, C(T.Hairline), 1 / S);
                if (KSel(PRec, i)) Ring(g, rr, 8);
                if (hv > 0.01f)
                {
                    Gfx.Fill(g, rr, 8, C(Color.FromArgb(90, 0, 0, 0), hv));
                    Gfx.Text(g, "", F.Icon, C(Color.White, hv), rr, F.Center);
                    var fb = new RectangleF(rr.Right - 25, rr.Y + 4, 21, 21);
                    MiniButton(g, fb, "", hv, H(fid));
                    AddHit(id, r, () => OpenVideo(idx));
                    AddHit(fid, fb, () => ShowVideo(idx));
                }
                else AddHit(id, r, () => OpenVideo(idx));
                if (v.Seconds > 0)
                {
                    string dur = Clock(TimeSpan.FromSeconds(v.Seconds));
                    float dw = Gfx.MeasureW(g, dur, F.Key) + 10;
                    var dr = new RectangleF(rr.Right - dw - 5, rr.Bottom - 19, dw, 15);
                    Gfx.Fill(g, dr, 4, C(Color.FromArgb(170, 0, 0, 0)));
                    Gfx.Text(g, dur, F.Key, C(Color.White), dr, F.Center);
                }
            }
            int rows = (count + 2) / 3;
            EndScroll(g, PRec, st, area, rows == 0 ? 0 : 12 + rows * ch + (rows - 1) * gap);

            Gfx.Text(g, L("Saved to Videos\\Shade", "Сохраняются в Видео\\Shade"), F.Caption, C(T.Text3), new RectangleF(CX, PH - 40, CW - 140, 22), F.Left);
            FooterLink(g, L("Open folder", "Открыть папку"), "vfolder", OpenVideoFolder);
        }

        float SourceChip(Graphics g, string id, string glyph, string text, bool on, float x, string key, Action act)
        {
            float w = Gfx.MeasureW(g, text, F.SmallSb) + 58;
            var r = new RectangleF(x, 77, w, 28);
            Gfx.Fill(g, r, 14, C(on ? Gfx.Alpha(T.Accent, 0.16f) : T.Sel, (on ? 1 : 1.3f) + H(id) * 0.6f));
            if (on) Gfx.Stroke(g, r, 14, C(T.Accent, 0.7f), 1.2f);
            Gfx.Text(g, on ? "" : glyph, F.IconXs, C(on ? T.Accent : T.Text2), new RectangleF(r.X + 10, r.Y, 14, r.Height), F.Center);
            Gfx.Text(g, text, F.SmallSb, C(on ? T.Accent : T.Text2), new RectangleF(r.X + 28, r.Y, w, r.Height), F.Left);
            if (_kbd) KeyBadge(g, key, new RectangleF(r.Right - 22, r.Y + 6, 16, 16));
            if (act != null) AddHit(id, r, act);
            return r.Right;
        }

        void RecButton(Graphics g, RectangleF r, string id, bool full, string title, string sub, string key, Action act)
        {
            Gfx.Fill(g, Gfx.ScaleAbout(r, 1 - 0.015f * P(id)), 12, C(Gfx.Mix(T.Card, T.CardHover, H(id))));
            var ic = new RectangleF(r.X + 14, r.Y + 13, 32, 32);
            Gfx.Fill(g, ic, 16, C(RecRed, 0.14f));
            // icon: a frame (area) or a filled screen (full), with a red dot
            var fr = new RectangleF(ic.X + 8, ic.Y + 10, 16, 12);
            if (full) Gfx.Fill(g, fr, 2, C(RecRed, 0.85f));
            else using (var pen = new Pen(C(RecRed), 1.5f) { DashPattern = new[] { 2f, 1.5f } }) g.DrawRectangle(pen, fr.X, fr.Y, fr.Width, fr.Height);
            Gfx.Fill(g, new RectangleF(ic.X + 13, ic.Y + 13, 6, 6), 3, C(full ? Color.White : RecRed));
            Gfx.Text(g, title, F.BodySb, C(T.Text), new RectangleF(r.X + 56, r.Y + 10, r.Width - 90, 20), F.Left);
            Gfx.Text(g, sub, F.Caption, C(T.Text2), new RectangleF(r.X + 56, r.Y + 30, r.Width - 90, 16), F.Left);
            KeyBadge(g, key, new RectangleF(r.Right - 30, r.Y + r.Height / 2 - 9, 18, 18));
            AddHit(id, r, act);
        }

        // ───────── Often in use ─────────

        static string GlyphFor(FieldItem it)
        {
            switch (it.Label)
            {
                case "@email": return "";
                case "@phone": case "@phone2": return "";
                case "@name": return "";
            }
            return "";
        }

        void DrawFields(Graphics g)
        {
            Header(g, L("Often in use", "Часто используемое"), L("Click to copy  ·  keys: 1–9 copy, F2 edit, A add", "Нажмите, чтобы скопировать  ·  1–9 копировать, F2 править, A добавить"));
            HeaderButton(g, "", L("Add", "Добавить"), "add", AddItem, CX + CW);

            var area = ScrollArea(76);
            float sc = BeginScroll(g, POften, area, out var st);
            float y = 0;
            var items = _cfg.Items;
            if (items.Count == 0)
                Gfx.Text(g, L("Nothing here yet — press “Add”", "Пока пусто — нажмите «Добавить»"), F.Body, C(T.Text3), new RectangleF(CX, area.Y + 60, CW, 22), F.Center);
            for (int i = 0; i < items.Count; i++)
            {
                DrawFieldRow(g, i, new RectangleF(CX, area.Y + 2 + y - sc, CW, 56));
                y += 64;
            }
            EndScroll(g, POften, st, area, y + 2);
        }

        void DrawFieldRow(Graphics g, int i, RectangleF r)
        {
            var it = _cfg.Items[i];
            string id = "fld:" + i, eid = "edit:" + i;
            bool editing = (_ek == EK.Label || _ek == EK.Value) && _ei == i;
            float hv = Math.Max(H(id), H(eid)), pr = P(id), cp = _a["cp:" + id];
            if (KSel(POften, i)) hv = Math.Max(hv, 0.5f);
            var rr = Gfx.ScaleAbout(r, 1 - 0.015f * pr);
            Gfx.Fill(g, rr, 12, C(Gfx.Mix(T.Card, T.CardHover, editing ? 1 : hv)));
            if (editing) Gfx.Stroke(g, rr, 12, C(T.Accent), 1.5f);
            else if (KSel(POften, i)) Ring(g, rr, 12);

            var ic = new RectangleF(rr.X + 12, rr.Y + 12, 32, 32);
            Gfx.Fill(g, ic, 16, C(T.Sel));
            if (_kbd && i < 9 && !editing) Gfx.Text(g, (i + 1).ToString(), F.SmallSb, C(T.Text2), ic, F.Center);
            else Gfx.Text(g, GlyphFor(it), F.IconSm, C(T.Text2), ic, F.Center);

            var lr = new RectangleF(rr.X + 56, rr.Y + 7, rr.Width - 56 - 110, 17);
            var vr = new RectangleF(rr.X + 56, rr.Y + 25, rr.Width - 56 - 110, 24);

            if (editing)
            {
                DrawEditor(g, _edL, lr, F.Caption, L("Name", "Название"), _ek == EK.Label, T.Text2);
                DrawEditor(g, _edV, vr, F.Value, L("Value", "Значение"), _ek == EK.Value, T.Text);
                var sb = new RectangleF(rr.Right - 44, rr.Y + 12, 32, 32);
                var db = new RectangleF(sb.X - 38, sb.Y, 32, 32);
                Gfx.Fill(g, sb, 16, C(T.Accent, 0.85f + 0.15f * H("save:" + i)));
                Gfx.Text(g, "", F.IconSm, C(Color.White), sb, F.Center);
                Gfx.Fill(g, db, 16, C(T.Sel, 0.8f + 1.2f * H("del:" + i)));
                Gfx.Text(g, "", F.IconSm, C(T.Red), db, F.Center);
                AddHit(id, r, null);
                AddHit("lbl:" + i, lr, () => SwitchField(EK.Label));
                AddHit("val:" + i, vr, () => SwitchField(EK.Value));
                AddHit("save:" + i, sb, () => CommitEdit(true));
                AddHit("del:" + i, db, () => DeleteItem(i));
                return;
            }

            Gfx.Text(g, _cfg.LabelOf(it), F.Caption, C(T.Text2), lr, F.Left);
            if (string.IsNullOrEmpty(it.Value))
                Gfx.Text(g, L("Click to fill in", "Нажмите, чтобы заполнить"), F.Value, C(T.Text3), vr, F.Left);
            else
                Gfx.Text(g, it.Value, F.Value, C(T.Text), vr, F.Left);

            if (cp > 0.01f)
                Gfx.Text(g, "  " + L("Copied", "Скопировано"), F.SmallSb, C(T.Green, cp), new RectangleF(rr.Right - 160, rr.Y, 144, rr.Height), F.Right);
            float ek = hv * (1 - cp);
            var eb = new RectangleF(rr.Right - 44, rr.Y + 12, 32, 32);
            if (ek > 0.01f)
            {
                Gfx.Fill(g, eb, 16, C(T.Sel, ek * (0.7f + 1.2f * H(eid))));
                Gfx.Text(g, "", F.IconSm, C(T.Text2, ek), eb, F.Center);
                if (!string.IsNullOrEmpty(it.Value))
                    Gfx.Text(g, "", F.IconSm, C(T.Text3, ek), new RectangleF(eb.X - 36, eb.Y, 32, 32), F.Center);
            }
            AddHit(id, r, () => ClickField(i));
            AddHit(eid, eb, () => BeginFieldEdit(i, EK.Value));
        }

        /// <summary>
        /// Text that has a caret is drawn without grid fitting: grid-fitted glyphs drift from the measured
        /// widths by up to a letter at the end of a line, so the caret looked one letter off.
        /// </summary>
        const TextRenderingHint EditHint = TextRenderingHint.AntiAlias;

        void DrawEditor(Graphics g, TextEditor ed, RectangleF vr, Font font, string placeholder, bool active, Color color)
        {
            float caretX = Gfx.MeasureW(ed.Text.Substring(0, ed.Caret), font);
            float off = active ? Math.Max(0, caretX - (vr.Width - 4)) : 0;
            var st = g.Save();
            g.TextRenderingHint = EditHint;
            g.SetClip(RectangleF.Inflate(vr, 2, 3), CombineMode.Intersect);
            if (active && ed.SelAll && ed.Text.Length > 0)
                Gfx.Fill(g, new RectangleF(vr.X - off - 1, vr.Y + 2, Gfx.MeasureW(ed.Text, font) + 2, vr.Height - 4), 3, C(T.Accent, 0.3f));
            if (ed.Text.Length == 0) Gfx.Text(g, placeholder, font, C(T.Text3), vr, F.Edit);
            else Gfx.Text(g, ed.Text, font, C(color), new RectangleF(vr.X - off, vr.Y, 4000, vr.Height), F.Edit);
            if (active && _blinkOn && !ed.SelAll)
                using (var b = new SolidBrush(C(T.Accent))) g.FillRectangle(b, vr.X - off + caretX, vr.Y + 3, 1.5f, vr.Height - 6);
            g.Restore(st);
            if (!active)
                using (var pen = new Pen(C(T.Hairline), 1 / S)) g.DrawLine(pen, vr.X, vr.Bottom, vr.Right, vr.Bottom);
        }

        // ───────── Notes ─────────

        const float NLH = 20, NListTop = 148, NGap = 8, NTextX = 14;
        float NTextW => CW - NTextX - 44;
        readonly Dictionary<string, float> _nLastY = new Dictionary<string, float>();
        readonly Dictionary<string, float> _nH = new Dictionary<string, float>();
        PointF _nedOrigin;

        sealed class NoteLayout
        {
            public string Text; public float Width;
            public readonly List<int> LS = new List<int>(), LL = new List<int>();
            public bool Has; public NaturalDate.Hit Hit;
        }
        readonly Dictionary<string, NoteLayout> _nLay = new Dictionary<string, NoteLayout>();

        NoteLayout LayoutOf(string key, string text, float width)
        {
            if (!_nLay.TryGetValue(key, out var l)) { l = new NoteLayout(); _nLay[key] = l; }
            if (!ReferenceEquals(l.Text, text) || l.Width != width)
            {
                l.Text = text; l.Width = width;
                Gfx.Wrap(text, F.Body, width, l.LS, l.LL);
                l.Has = _cfg.NoteRemind != 2 && NaturalDate.Find(text, DateTime.Now, out l.Hit);
            }
            return l;
        }

        bool ShowChip(NoteItem n) => _cfg.NoteRemind != 2 && n.When != default && n.Rem != 2;

        float NoteHeight(NoteItem n, NoteLayout lay)
        {
            int lines = Math.Max(1, Math.Min(8, lay.LS.Count));
            return 10 + lines * NLH + (ShowChip(n) ? 30 : 0) + 10;
        }

        void DrawNote(Graphics g)
        {
            var now = DateTime.Now;
            bool inEdit = _ek == EK.NoteIn;
            Header(g, L("Notes", "Заметки"), L("Enter — add  ·  click — edit  ·  drag to reorder", "Enter — добавить  ·  клик — править  ·  перетащите, чтобы упорядочить"));
            if (_undoNote != null && Now - _undoAt < 6000) HeaderButton(g, "", L("Undo", "Вернуть"), "nundo", UndoDeleteNote, CX + CW);

            // input
            var ir = new RectangleF(CX, 76, CW, 42);
            Gfx.Fill(g, ir, 12, C(Gfx.Mix(T.Card, T.CardHover, inEdit ? 1 : H("nin") * 0.7f)));
            if (inEdit) Gfx.Stroke(g, ir, 12, C(T.Accent), 1.5f);
            else if (KSel(PNote, -2)) Ring(g, ir, 12);
            Gfx.Text(g, "", F.IconSm, C(inEdit ? T.Accent : T.Text2), new RectangleF(ir.X + 12, ir.Y, 20, ir.Height), F.Center);
            var tr = new RectangleF(ir.X + 42, ir.Y + 9, ir.Width - 56, 24);
            DrawEditor(g, _nin, tr, F.Body, L("New note…  e.g. “call Anna tomorrow at 15:00”", "Новая заметка…  например, «позвонить Ане завтра в 15:00»"), inEdit, T.Text);
            AddHit("nin", ir, BeginNoteInput);

            // what was understood, live
            var line = new RectangleF(CX + 4, 121, CW - 8, 22);
            if (_cfg.NoteRemind != 2)
            {
                if (_nin.Text.Trim().Length > 0 && NaturalDate.Find(_nin.Text, now, out var h) && h.When > now)
                {
                    Gfx.Text(g, "", F.IconXs, C(T.Accent), new RectangleF(line.X, line.Y, 14, line.Height), F.Center);
                    string what = NaturalDate.Human(h.When, now, _cfg.Ru) + "  ·  " + (_cfg.NoteRemind == 0
                        ? L("a reminder will be set", "будет создано напоминание")
                        : L("I'll offer a reminder", "предложу напоминание"));
                    Gfx.Text(g, what, F.SmallSb, C(T.Accent), new RectangleF(line.X + 20, line.Y, line.Width - 20, line.Height), F.Left);
                }
                else
                    Gfx.Text(g, L("Dates and times are recognized: “Fri 18:00”, “Dec 25”, “in 2 hours”", "Даты и время распознаются: «в пятницу в 18:00», «25 декабря», «через 2 часа»"),
                        F.Caption, C(T.Text3), line, F.Left);
            }

            // list
            var area = ScrollArea(NListTop - 2);
            float sc = BeginScroll(g, PNote, area, out var st);
            float acc = 0;
            if (_notes.Count == 0)
                Gfx.Text(g, L("No notes yet", "Пока нет заметок"), F.Body, C(T.Text3), new RectangleF(CX, NListTop + 60, CW, 22), F.Center);

            NoteItem dragged = null;
            float dragH = 0;
            if (_ndrag != null)
            {
                dragged = _notes.Find(n => n.Id == _ndrag);
                if (dragged == null) _ndrag = null;
                else dragH = NoteHeight(dragged, LayoutOf(dragged.Id, dragged.Text, NTextW));
            }
            float dragCenter = _ndragY + dragH / 2;
            bool inserted = dragged == null;
            int k = 0;
            for (int i = 0; i < _notes.Count; i++)
            {
                var n = _notes[i];
                if (n == dragged) continue;
                bool editing = _ek == EK.NoteItem && _neId == n.Id;
                var lay = LayoutOf(n.Id, editing ? _ned.Text : n.Text, NTextW);
                float h = NoteHeight(n, lay);
                if (!inserted && dragCenter < acc + h / 2) { _ndragIndex = k; acc += dragH + NGap; inserted = true; }
                DrawNoteItem(g, n, i, lay, h, acc, sc, editing, now, false);
                acc += h + NGap;
                k++;
            }
            if (!inserted) { _ndragIndex = k; acc += dragH + NGap; }
            if (dragged != null)
                DrawNoteItem(g, dragged, _notes.IndexOf(dragged), LayoutOf(dragged.Id, dragged.Text, NTextW), dragH, _ndragY, sc, false, now, true);
            EndScroll(g, PNote, st, area, acc + 4);
        }

        void DrawNoteItem(Graphics g, NoteItem n, int index, NoteLayout lay, float h, float ycontent, float sc, bool editing, DateTime now, bool isDragged)
        {
            string id = "ni:" + n.Id;
            // FLIP: when the static position changes, start from where it was drawn and glide into place
            if (!isDragged)
            {
                if (_nLastY.TryGetValue(n.Id, out float old) && Math.Abs(old - ycontent) > 0.5f)
                {
                    _a.Set("nyo:" + n.Id, _a["nyo:" + n.Id] + old - ycontent);
                    _a.To("nyo:" + n.Id, 0, 0.32f);
                    _wantFrames = true;
                }
                _nLastY[n.Id] = ycontent;
            }
            float off = isDragged ? 0 : _a["nyo:" + n.Id];
            var r = new RectangleF(CX, NListTop + ycontent - sc + off, CW, h);
            if (!isDragged) _nH[n.Id] = h;

            float hv = Math.Max(Math.Max(H(id), H("nd:" + n.Id)), Math.Max(H("nrc:" + n.Id), H("nry:" + n.Id)));
            bool ksel = KSel(PNote, index);
            if (ksel) hv = Math.Max(hv, 0.5f);
            var rr = isDragged ? Gfx.ScaleAbout(r, 1.02f) : Gfx.ScaleAbout(r, 1 - 0.01f * P(id));
            if (isDragged) Gfx.Shadow(g, rr, 12, 16, 0.25f * _alpha);
            Gfx.Fill(g, rr, 12, C(Gfx.Mix(T.Card, T.CardHover, editing || isDragged ? 1 : hv * 0.7f)));
            if (editing) Gfx.Stroke(g, rr, 12, C(T.Accent), 1.5f);
            else if (ksel) Ring(g, rr, 12);
            float cp = _a["cp:" + id];
            if (cp > 0.01f) Gfx.Stroke(g, rr, 12, C(T.Accent, cp), 2f);

            // text with recognized date fragments highlighted
            float tx = rr.X + NTextX, ty = rr.Y + 10;
            int lines = Math.Max(1, Math.Min(8, lay.LS.Count));
            string text = lay.Text;
            int s1 = -1, l1 = 0, s2 = -1, l2 = 0;
            if (lay.Has && n.Rem != 2) { s1 = lay.Hit.S1; l1 = lay.Hit.L1; if (lay.Hit.L2 > 0) { s2 = lay.Hit.S2; l2 = lay.Hit.L2; } }
            if (editing) _nedOrigin = new PointF(tx, ty);
            for (int li = 0; li < lines && li < lay.LS.Count; li++)
                DrawRichLine(g, text, lay.LS[li], lay.LL[li], tx, ty + li * NLH, s1, l1, s2, l2);
            if (editing && _blinkOn && lay.LS.Count > 0)
            {
                _ned.Layout(F.Body, NTextW);
                int cl = Math.Min(lines - 1, _ned.LineOf(_ned.Caret));
                float cx = tx + Gfx.MeasureW(text.Substring(lay.LS[cl], Math.Max(0, Math.Min(_ned.Caret, text.Length) - lay.LS[cl])), F.Body);
                using (var b = new SolidBrush(C(T.Accent))) g.FillRectangle(b, cx, ty + cl * NLH + 2, 1.5f, NLH - 4);
            }

            AddHit(id, r, editing ? (Action)(() => PlaceNoteCaret(_clickLocal)) : () => BeginNoteEdit(n.Id));

            // reminder chip
            if (ShowChip(n))
            {
                float cy = ty + lines * NLH + 4, chH = 24;
                string when = NaturalDate.Human(n.When, now, _cfg.Ru);
                if (n.Rem == 1)
                {
                    var cr = ChipAt(g, tx - 4, cy, chH, "", when, F.SmallSb, T.Accent, Gfx.Alpha(T.Accent, 0.13f), "nrc:" + n.Id, () => GoToReminder(n.Id));
                    var xr = new RectangleF(cr.Right + 4, cy, chH, chH);
                    float xv = Math.Max(H("nrc:" + n.Id), H("nrx:" + n.Id));
                    if (Math.Max(xv, hv) > 0.01f)
                    {
                        Gfx.Fill(g, xr, chH / 2, C(T.Sel, Math.Max(xv, hv) * (1 + H("nrx:" + n.Id))));
                        Gfx.Text(g, "", F.IconXs, C(T.Text2, Math.Max(xv, hv)), xr, F.Center);
                        AddHit("nrx:" + n.Id, xr, () => CancelNoteReminder(n.Id));
                    }
                }
                else if (n.Rem == 3)
                    ChipAt(g, tx - 4, cy, chH, "", when, F.Small, T.Text3, T.Sel);
                else if (n.When > now)
                {
                    var cr = ChipAt(g, tx - 4, cy, chH, "", L("Remind ", "Напомнить: ") + when.Substring(0, 1).ToLower() + when.Substring(1) + "?", F.SmallSb, T.Accent, Gfx.Alpha(T.Accent, 0.10f));
                    var yes = ChipAt(g, cr.Right + 6, cy, chH, null, L("Remind", "Напомнить"), F.SmallSb, Color.White, T.Accent, "nry:" + n.Id, () => CreateNoteReminder(n.Id));
                    ChipAt(g, yes.Right + 6, cy, chH, null, L("No", "Нет"), F.SmallSb, T.Text2, T.Sel, "nrn:" + n.Id, () => DismissNoteReminder(n.Id));
                }
                else
                    ChipAt(g, tx - 4, cy, chH, "", when, F.Small, T.Text3, T.Sel);
            }

            // delete
            if (!editing)
            {
                var db = new RectangleF(rr.Right - 36, rr.Y + 8, 26, 26);
                float dv = Math.Max(hv, isDragged ? 0 : 0);
                if (dv > 0.01f)
                {
                    Gfx.Fill(g, db, 13, C(T.Sel, dv * (1 + 1.4f * H("nd:" + n.Id))));
                    Gfx.Text(g, "", F.IconXs, C(Gfx.Mix(T.Text2, T.Red, H("nd:" + n.Id)), dv), db, F.Center);
                }
                AddHit("nd:" + n.Id, db, () => DeleteNote(n.Id));
            }
        }

        void DrawRichLine(Graphics g, string text, int ls, int ll, float x, float y, int s1, int l1, int s2, int l2)
        {
            int end = ls + ll;
            var hint = g.TextRenderingHint;
            g.TextRenderingHint = EditHint;
            var cuts = new List<int> { ls, end };
            foreach (int c in new[] { s1, s1 + l1, s2, s2 + l2 }) if (c > ls && c < end) cuts.Add(c);
            cuts.Sort();
            for (int i = 0; i + 1 < cuts.Count; i++)
            {
                int a = cuts[i], b = cuts[i + 1];
                if (b <= a) continue;
                string seg = text.Substring(a, b - a);
                bool hi = (s1 >= 0 && a >= s1 && a < s1 + l1) || (s2 >= 0 && a >= s2 && a < s2 + l2);
                float w = Gfx.MeasureW(seg, F.Body);
                if (hi) Gfx.Fill(g, new RectangleF(x - 2, y + 1, w + 4, NLH - 2), 5, C(T.Accent, 0.14f));
                Gfx.Text(g, seg, F.Body, C(hi ? T.Accent : T.Text), new RectangleF(x, y, w + 40, NLH), F.Edit);
                x += w;
            }
            g.TextRenderingHint = hint;
        }

        // ───────── Timers ─────────

        static readonly int[] Presets = { 5, 10, 15, 25, 45, 60 };
        const int TIn = 0, TPre = 1, TSnd = 7, TList = 7 + Sounds.Count;

        void DrawTimers(Graphics g)
        {
            var now = DateTime.Now;
            Header(g, L("Timers & reminders", "Таймеры и напоминания"), L("“25 tea”, “tomorrow 9:00 call”, “Fri 18:00”  ·  arrows — choose", "«25 чай», «завтра в 9 позвонить», «пт 18:00»  ·  стрелки — выбор"));

            bool editing = _ek == EK.Timer;
            var ir = new RectangleF(CX, 76, CW, 44);
            Gfx.Fill(g, ir, 12, C(Gfx.Mix(T.Card, T.CardHover, editing ? 1 : H("tin") * 0.7f)));
            if (editing) Gfx.Stroke(g, ir, 12, C(T.Accent), 1.5f);
            else if (KSel(PTimers, TIn)) Ring(g, ir, 12);
            Gfx.Text(g, "", F.IconSm, C(T.Text2), new RectangleF(ir.X + 12, ir.Y, 22, ir.Height), F.Center);

            string preview = null;
            if (_tin.Text.Trim().Length > 0 && ParseTimerInput(_tin.Text, out int kind, out var dur, out var when, out _))
                preview = kind == 1 ? NaturalDate.Human(when, now, _cfg.Ru) : HumanDur(dur);
            float rightPad = _tin.Text.Trim().Length > 0 ? 100 : 16;
            float pw = preview != null ? Math.Min(200, Gfx.MeasureW(g, preview, F.SmallSb) + 26) : 0;
            var tr = new RectangleF(ir.X + 44, ir.Y + 10, ir.Width - 44 - rightPad - pw, 24);
            string ph = L("Minutes, time or date…", "Минуты, время или дата…");
            if (editing) DrawEditor(g, _tin, tr, F.Value, ph, true, T.Text);
            else Gfx.Text(g, _tin.Text.Length > 0 ? _tin.Text : ph, F.Value, C(_tin.Text.Length > 0 ? T.Text : T.Text3), tr, F.Left);
            if (preview != null)
            {
                var prr = new RectangleF(ir.Right - rightPad - pw, ir.Y, pw, ir.Height);
                Gfx.Text(g, "→ " + preview, F.SmallSb, C(T.Accent), prr, F.Right);
            }
            AddHit("tin", ir, BeginTimerInput);
            if (_tin.Text.Trim().Length > 0)
            {
                var gb = new RectangleF(ir.Right - 86, ir.Y + 7, 78, 30);
                Gfx.Fill(g, gb, 9, C(T.Accent, 0.9f + 0.1f * H("tgo")));
                Gfx.Text(g, L("Start", "Старт"), F.SmallSb, C(Color.White), gb, F.Center);
                AddHit("tgo", gb, StartFromInput);
            }

            float x = CX;
            for (int i = 0; i < Presets.Length; i++)
            {
                int m = Presets[i];
                string s = m < 60 ? m + L(" min", " мин") : (m / 60) + L(" h", " ч");
                float w = Gfx.MeasureW(g, s, F.SmallSb) + 24;
                var r = new RectangleF(x, 130, w, 30);
                string id = "pre:" + i;
                Gfx.Fill(g, Gfx.ScaleAbout(r, 1 - 0.04f * P(id)), 15, C(T.Sel, 1.2f + H(id) * 1.2f + P(id)));
                if (KSel(PTimers, TPre + i)) Ring(g, r, 15);
                Gfx.Text(g, s, F.SmallSb, C(T.Text), r, F.Center);
                AddHit(id, r, () => AddTimer(TimeSpan.FromMinutes(m), null));
                x += w + 8;
            }

            // alert sound
            Gfx.Text(g, "", F.IconXs, C(T.Text2), new RectangleF(CX, 170, 14, 26), F.Center);
            x = CX + 22;
            for (int i = 0; i < Sounds.Count; i++)
            {
                int si = i;
                bool on = _cfg.TimerSound == i;
                string s = Sounds.Name(i, _cfg.Ru);
                float w = Gfx.MeasureW(g, s, on ? F.SmallSb : F.Small) + 20;
                var r = new RectangleF(x, 170, w, 26);
                string id = "snd:" + i;
                Gfx.Fill(g, r, 13, on ? C(Gfx.Alpha(T.Accent, 0.16f)) : C(T.Sel, H(id) * 1.2f));
                if (on) Gfx.Stroke(g, r, 13, C(T.Accent, 0.7f), 1.2f);
                if (KSel(PTimers, TSnd + i)) Ring(g, r, 13);
                Gfx.Text(g, s, on ? F.SmallSb : F.Small, C(on ? T.Accent : T.Text2), r, F.Center);
                AddHit(id, r, () => SetTimerSound(si));
                x += w + 4;
            }

            var area = ScrollArea(206);
            float sc = BeginScroll(g, PTimers, area, out var st);
            float y = 0;
            var list = _cfg.Timers;
            if (list.Count == 0)
                Gfx.Text(g, L("No active timers or reminders", "Нет активных таймеров и напоминаний"), F.Body, C(T.Text3), new RectangleF(CX, area.Y + 50, CW, 22), F.Center);
            for (int i = 0; i < list.Count; i++)
            {
                var t = list[i];
                int ii = i;
                var r = new RectangleF(CX, area.Y + 2 + y - sc, CW, 54);
                string id = "tmr:" + i, xid = "tx:" + i;
                float hv = Math.Max(H(id), H(xid));
                if (KSel(PTimers, TList + i)) hv = Math.Max(hv, 0.5f);
                Gfx.Fill(g, r, 12, C(Gfx.Mix(T.Card, T.CardHover, hv)));
                if (KSel(PTimers, TList + i)) Ring(g, r, 12);
                float cp = _a["cp:" + id];
                if (cp > 0.01f) Gfx.Stroke(g, r, 12, C(T.Accent, cp), 2f);
                bool remind = t.Kind == 1;
                Gfx.Text(g, remind ? "" : "", F.IconXs, C(remind ? T.Accent : T.Text2), new RectangleF(r.X + 12, r.Y + 8, 14, 20), F.Center);
                Gfx.Text(g, t.Label, F.BodySb, C(T.Text), new RectangleF(r.X + 32, r.Y + 8, r.Width - 210, 20), F.Left);
                string sub = remind ? NaturalDate.Human(t.End, now, _cfg.Ru) : L("until ", "до ") + t.End.ToString("HH:mm");
                if (t.NoteId != null) sub += "  ·  " + L("from notes", "из заметок");
                Gfx.Text(g, sub, F.Caption, C(T.Text2), new RectangleF(r.X + 32, r.Y + 28, r.Width - 210, 16), F.Left);
                Gfx.Text(g, NaturalDate.Remaining(t.End - now, _cfg.Ru), F.Num, C(T.Text), new RectangleF(r.Right - 180, r.Y, 130, r.Height - 4), F.Right);
                if (!remind)
                {
                    double total = (t.End - t.Start).TotalSeconds;
                    float prog = total <= 0 ? 1 : Gfx.Clamp01((float)((now - t.Start).TotalSeconds / total));
                    var pb = new RectangleF(r.X + 14, r.Bottom - 7, r.Width - 28, 3);
                    Gfx.Fill(g, pb, 1.5f, C(T.Sel, 1.5f));
                    Gfx.Fill(g, new RectangleF(pb.X, pb.Y, Math.Max(3, pb.Width * prog), pb.Height), 1.5f, C(T.Accent));
                }
                var xb = new RectangleF(r.Right - 40, r.Y + 12, 28, 28);
                if (hv > 0.01f)
                {
                    Gfx.Fill(g, xb, 14, C(T.Sel, hv * (0.8f + 1.2f * H(xid))));
                    Gfx.Text(g, "", F.IconXs, C(T.Text2, hv), xb, F.Center);
                }
                AddHit(id, r, t.NoteId != null ? (Action)(() => GoToNote(t.NoteId)) : null);
                AddHit(xid, xb, () => CancelTimer(ii));
                y += 62;
            }
            EndScroll(g, PTimers, st, area, y + 2);
        }

        // ───────── Colors ─────────

        void DrawColors(Graphics g)
        {
            Header(g, L("Colors", "Цвета"), L("Pick any color on screen — HEX goes to the clipboard", "Выберите цвет на экране — HEX скопируется"));

            var pr = new RectangleF(CX, 76, CW, 52);
            Gfx.Fill(g, Gfx.ScaleAbout(pr, 1 - 0.015f * P("pick")), 12, C(Gfx.Mix(T.Card, T.CardHover, H("pick"))));
            var ic = new RectangleF(pr.X + 12, pr.Y + 10, 32, 32);
            Gfx.Fill(g, ic, 16, C(T.Accent, 0.15f));
            Gfx.Text(g, "", F.IconSm, C(T.Accent), ic, F.Center);
            Gfx.Text(g, L("Pick a color on screen", "Выбрать цвет на экране"), F.BodySb, C(T.Text), new RectangleF(pr.X + 56, pr.Y, pr.Width - 100, pr.Height), F.Left);
            KeyBadge(g, "P", new RectangleF(pr.Right - 34, pr.Y + 17, 18, 18));
            AddHit("pick", pr, StartColorPick);

            var cols = _cfg.Colors;
            const float gap = 10, ch = 44;
            float cw = (CW - 3 * gap) / 4;
            _rowH[PColors] = ch + gap;
            if (cols.Count == 0)
                Gfx.Text(g, L("Picked colors will appear here", "Здесь появятся выбранные цвета"), F.Body, C(T.Text3), new RectangleF(CX, 200, CW, 22), F.Center);
            var area = ScrollArea(136);
            float sc = BeginScroll(g, PColors, area, out var st);
            float top = area.Y + 6 - sc;
            for (int i = 0; i < cols.Count; i++)
            {
                int ii = i;
                var r = new RectangleF(CX + (i % 4) * (cw + gap), top + (i / 4) * (ch + gap), cw, ch);
                string id = "col:" + i;
                float hv = H(id), cp = _a["cp:" + id];
                var rr = Gfx.ScaleAbout(r, 1 - 0.03f * P(id));
                Gfx.Fill(g, rr, 10, C(Gfx.Mix(T.Card, T.CardHover, hv)));
                if (KSel(PColors, i)) Ring(g, rr, 10);
                var sw = new RectangleF(rr.X + 10, rr.Y + 10, 24, 24);
                Gfx.Fill(g, sw, 12, C(Gfx.FromHex(cols[i])));
                Gfx.Stroke(g, sw, 12, C(T.Hairline), 1 / S);
                var txt = new RectangleF(sw.Right + 8, rr.Y, rr.Right - sw.Right - 12, rr.Height);
                if (cp > 0.5f) Gfx.Text(g, L("Copied", "Скопировано"), F.SmallSb, C(T.Green), txt, F.Left);
                else Gfx.Text(g, cols[i], F.SmallSb, C(T.Text), txt, F.Left);
                AddHit(id, r, () => CopyColor(ii));
            }
            int rows = (cols.Count + 3) / 4;
            EndScroll(g, PColors, st, area, rows == 0 ? 0 : 12 + rows * ch + (rows - 1) * gap);
        }

        // ───────── Settings ─────────

        // ───────── settings: a top level and three sub-pages ─────────

        int _setSub;   // 0 — top level, 1 — expanded bar, 2 — collapsed bar, 3 — screenshots & recording, 4 — keyboard shortcuts

        string SubTitle(int s) => s == 1 ? L("Expanded bar", "Раскрытая шторка")
            : s == 2 ? L("Collapsed bar", "Свёрнутая шторка")
            : s == 4 ? L("Keyboard shortcuts", "Горячие клавиши")
            : L("Screenshots & recording", "Скриншоты и запись экрана");

        /// <summary>Into a sub-page (from the right) or back to the top level (from the left).</summary>
        void OpenSub(int s)
        {
            if (s == _setSub) return;
            if (_recording) CancelRecord(false);
            _a.Set("subx", s == 0 ? -1 : 1);
            _a.To("subx", 0, 0.32f);
            _setSub = s;
            _scrollT[PSettings] = 0;
            _a.Set("scroll:" + PSettings, 0);
            Kick();
        }

        void DrawSettings(Graphics g)
        {
            _infoAnchor = null;
            float sx = _a.Get("subx", 0), a0 = _alpha;
            var slide = g.Save();
            g.TranslateTransform(sx * 28, 0);
            _alpha = a0 * (1 - Math.Min(1, Math.Abs(sx)) * 0.9f);

            if (_setSub == 0) Header(g, L("Settings", "Настройки"), null);
            else
            {
                // ‹ back, then the sub-page title
                var br = new RectangleF(CX - 8, 17, 28, 28);
                Gfx.Fill(g, br, 8, C(T.Sel, H("set:back") * 1.2f + P("set:back")));
                Gfx.Text(g, "\uE76B", F.IconSm, C(T.Accent), br, F.Center);
                AddHit("set:back", br, () => OpenSub(0));
                Gfx.Text(g, SubTitle(_setSub), F.Title, C(T.Text), new RectangleF(CX + 26, 16, CW - 26, 30), F.Left);
            }

            var area = ScrollArea(58);
            float sc = BeginScroll(g, PSettings, area, out var st);
            float y = area.Y - sc;
            switch (_setSub)
            {
                case 1: SettingsExpanded(g, ref y); break;
                case 2: SettingsCollapsed(g, ref y); break;
                case 3: SettingsCapture(g, ref y); break;
                case 4: SettingsKeys(g, ref y); break;
                default: SettingsMain(g, ref y); break;
            }
            EndScroll(g, PSettings, st, area, y + sc - area.Y);

            // the tip floats above the list, outside its clip
            float tv = H("info:nrem");
            if (tv > 0.01f && _infoAnchor.HasValue) DrawInfoTip(g, _infoAnchor.Value, tv, L("Auto-detect dates", "Автораспознавание"), new[]
            {
                L("Shade looks for a date or time written in plain words in your notes — “tomorrow 3pm”, “Fri 6pm”, “Dec 25”, “in 2 hours”, “завтра в 15:00”. What it finds is highlighted in the note.",
                  "Shade ищет в заметках дату и время, написанные простыми словами: «завтра в 15:00», «в пятницу вечером», «25 декабря», «через 2 часа», «Fri 6pm». Найденное подсвечивается в тексте заметки."),
                L("Auto — a reminder is created right away.", "Авто — напоминание создаётся сразу."),
                L("Ask — the note shows “Remind / No” and you decide.", "Спрашивать — у заметки появятся кнопки «Напомнить / Нет», решаете вы."),
                L("Off — dates are not looked for.", "Выкл. — даты не ищутся."),
                L("Reminders also appear in Timers, sound the chosen alert and stay linked to their note.",
                  "Напоминания появляются и в Таймерах, звучат выбранным сигналом и остаются связаны со своей заметкой."),
            });
            g.Restore(slide);
            _alpha = a0;
        }

        RectangleF? _infoAnchor;
        readonly List<int> _tipLS = new List<int>(), _tipLL = new List<int>();

        /// <summary>Popover with an explanation next to an (i) icon; fades and slides in with the hover spring.</summary>
        void DrawInfoTip(Graphics g, RectangleF anchor, float v, string title, string[] paras)
        {
            const float pad = 14, lh = 16, gap = 6;
            float w = Math.Min(CW + 20, 500), tw = w - 2 * pad;
            // measure
            float h = pad + 20;
            var lines = new List<string>[paras.Length];
            for (int i = 0; i < paras.Length; i++)
            {
                Gfx.Wrap(paras[i], F.Small, tw, _tipLS, _tipLL);
                lines[i] = new List<string>();
                for (int k = 0; k < _tipLS.Count; k++) lines[i].Add(paras[i].Substring(_tipLS[k], _tipLL[k]));
                h += lines[i].Count * lh + (i < paras.Length - 1 ? gap : 0);
            }
            h += pad;
            float x = Gfx.Clamp(anchor.X - 20, CX - 10, CX + CW + 10 - w);
            // below the icon, else above; if neither fits, the roomier side, kept inside the panel
            float below = anchor.Bottom + 8, above = anchor.Y - 8 - h, y;
            if (below + h <= PH - 8) y = below;
            else if (above >= 8) y = above;
            else y = PH - anchor.Bottom > anchor.Y ? Math.Max(8, PH - 8 - h) : 8;
            float slide = (1 - v) * 6 * (y > anchor.Y ? -1 : 1);
            var r = new RectangleF(x, y + slide, w, h);

            float old = _alpha;
            _alpha *= v;
            Gfx.Shadow(g, r, 12, 18, (T.Dark ? 0.5f : 0.16f) * _alpha);
            Gfx.Fill(g, r, 12, C(T.Dark ? T.Thumb : Color.White));
            Gfx.Stroke(g, r, 12, C(T.Hairline), 1 / S);
            float ty = r.Y + pad;
            Gfx.Text(g, title, F.SmallSb, C(T.Text), new RectangleF(r.X + pad, ty, tw, 18), F.Left);
            ty += 20;
            for (int i = 0; i < paras.Length; i++)
            {
                foreach (var line in lines[i])
                {
                    Gfx.Text(g, line, F.Small, C(i == 0 || i == paras.Length - 1 ? T.Text2 : T.Text), new RectangleF(r.X + pad, ty, tw + 20, lh), F.Edit);
                    ty += lh;
                }
                ty += gap;
            }
            _alpha = old;
        }

        void SettingsMain(Graphics g, ref float y)
        {
            NavRow(g, ref y, 1, (int)Math.Round(_cfg.Scale * 100) + "% · " + _cfg.PanelW + " × " + _cfg.PanelH);
            NavRow(g, ref y, 2, _cfg.HideBar ? L("Hidden", "Скрыта") : _cfg.BarLen + " × " + _cfg.BarThick);
            NavRow(g, ref y, 3, _cfg.ShowResult ? L("Result card on", "Карточка включена") : L("Result card off", "Карточка выключена"));
            NavRow(g, ref y, 4, _cfg.HotkeyText() + " · " + _cfg.OpenKeyText());

            Row(g, ref y, L("Position", "Положение"), null, false, null, cy =>
                Segmented(g, "pos", new[] { L("Top", "Сверху"), L("Bottom", "Снизу"), L("Left", "Слева"), L("Right", "Справа") }, _cfg.Edge, CX + CW, cy, 68, SetEdge), controlW: 290);


            var screens = System.Windows.Forms.Screen.AllScreens;
            if (screens.Length > 1)
            {
                var labels = new string[screens.Length];
                int cur = 0;
                for (int i = 0; i < screens.Length; i++) { labels[i] = (i + 1).ToString(); if (screens[i].DeviceName == _mon.DeviceName) cur = i; }
                Row(g, ref y, L("Monitor", "Монитор"), null, false, null, cy => Segmented(g, "mon", labels, cur, CX + CW, cy, 44, SetMonitor));
            }

            Row(g, ref y, L("Language", "Язык"), null, false, null, cy =>
                Segmented(g, "lang", new[] { "English", "Русский" }, _cfg.Ru ? 1 : 0, CX + CW, cy, 78, SetLang));


            Row(g, ref y, L("Auto-detect dates", "Автораспознавание"), null, false, null, cy =>
                Segmented(g, "nrem", new[] { L("Auto", "Авто"), L("Ask", "Спрашивать"), L("Off", "Выкл.") }, _cfg.NoteRemind, CX + CW, cy, 86, SetNoteRemind),
                controlW: 270, infoId: "info:nrem");

            Row(g, ref y, L("Launch at startup", "Запускать вместе с Windows"), null, false, "row:auto",
                cy => Toggle(g, "auto", CX + CW, cy), () =>
                {
                    AutoStart.Enabled = !_autoStart; _autoStart = AutoStart.Enabled;
                    _a.To("tgv:auto", _autoStart ? 1 : 0, 0.28f); Kick();
                }, controlW: 60);

            // updates
            string uv = Updater.Text(_upd.Current), usub, ubtn;
            Color? ucol = null;
            bool uact = false;
            switch (_upd.State)
            {
                case Updater.St.Checking:
                    usub = L("Version " + uv + " · checking…", "Версия " + uv + " · проверка…"); ubtn = L("Checking…", "Проверка…"); break;
                case Updater.St.UpToDate:
                    usub = L("Version " + uv + " — the latest", "Версия " + uv + " — последняя"); ubtn = L("Check", "Проверить"); ucol = T.Green; break;
                case Updater.St.Available:
                    string lv = Updater.Text(_upd.Latest);
                    if (_upd.CanInstall) { usub = L("Version " + lv + " is available", "Доступна версия " + lv); ubtn = L("Update", "Обновить"); }
                    else { usub = L("Version " + lv + " — download it on GitHub", "Версия " + lv + " — скачайте на GitHub"); ubtn = L("Open", "Открыть"); }
                    ucol = T.Accent; uact = true; break;
                case Updater.St.Downloading:
                    usub = L("Downloading… ", "Загрузка… ") + _upd.Percent + "%"; ubtn = _upd.Percent + "%"; break;
                case Updater.St.Ready:
                    usub = _rec != null ? L("Installs when the recording ends", "Установится после записи")
                        : UpdateMustWait() ? L("Installs when you finish", "Установится, когда закончите")
                        : L("Installing…", "Установка…");
                    ubtn = "…"; break;
                case Updater.St.Failed:
                    usub = _upd.Error == "net" ? L("No connection to GitHub", "Нет связи с GitHub")
                        : _upd.Error == "checksum" ? L("The download was damaged — try again", "Файл повреждён — попробуйте ещё раз")
                        : _upd.Error == "signature" ? L("Not signed by Shade — not installed", "Подпись не подтверждена — не установлено")
                        : L("Couldn't check for updates", "Не удалось проверить обновления");
                    ucol = T.Red; ubtn = L("Retry", "Повторить"); break;
                default:
                    usub = L("Version ", "Версия ") + uv; ubtn = L("Check", "Проверить"); break;
            }
            Row(g, ref y, L("Updates", "Обновления"), usub, false, "row:update", cy => Chip(g, ubtn, CX + CW, cy, uact), UpdateAction, controlW: 150, subColor: ucol);
            Row(g, ref y, L("Check automatically", "Проверять автоматически"), L("Once a day, in the background", "Раз в день, в фоне"), false, "row:autoupd",
                cy => Toggle(g, "autoupd", CX + CW, cy), () =>
                {
                    _cfg.AutoUpdate = !_cfg.AutoUpdate; _cfg.Save();
                    _a.To("tgv:autoupd", _cfg.AutoUpdate ? 1 : 0, 0.28f); Kick();
                    if (_cfg.AutoUpdate) AutoCheckUpdate();
                }, controlW: 60);

            string q = L("Quit Shade", "Выйти из Shade");
            float qw = Gfx.MeasureW(g, q, F.SmallSb) + 20;
            var qr = new RectangleF(CX - 10, y + 10, qw, 28);
            Gfx.Fill(g, qr, 8, C(T.Sel, H("quit") + P("quit")));
            Gfx.Text(g, q, F.SmallSb, C(T.Red), qr, F.Center);
            AddHit("quit", qr, Quit);
            Gfx.Text(g, "Shade " + Updater.Text(_upd.Current), F.Caption, C(T.Text3), new RectangleF(CX, y + 10, CW, 28), F.Right);
            y += 46;

        }

        void SettingsExpanded(Graphics g, ref float y)
        {
            Row(g, ref y, L("Scale", "Масштаб шторки"), null, false, null, cy => Slider(g, "scale", CX + CW, cy));
            Row(g, ref y, L("Width", "Ширина шторки"), null, false, null, cy => Slider(g, "pw", CX + CW, cy));
            Row(g, ref y, L("Height", "Высота шторки"), null, false, null, cy => Slider(g, "ph", CX + CW, cy));
        }

        /// <summary>Every shortcut in one place: opening the bar, the screenshot key and the section letters.</summary>
        void SettingsKeys(Graphics g, ref float y)
        {
            bool recOpen = _recording && _recWhat == 1;
            string openSub = !_openOk
                ? L("This shortcut is taken by another app", "Сочетание занято другой программой")
                : recOpen
                    ? L("Esc — cancel · Backspace — back to Alt + AltGr", "Esc — отмена · Backspace — вернуть Alt + AltGr")
                    : L("Click to set your own shortcut", "Нажмите, чтобы задать своё сочетание");
            Row(g, ref y, L("Open the bar", "Открыть шторку"), openSub, !_openOk, "row:openkey", cy => KeyChip(g, 1, CX + CW, cy), () => StartRecord(1), controlW: 190);

            string hkSub = !_hotkeyOk
                ? L("This shortcut is taken by another app", "Сочетание занято другой программой")
                : _recording && _recWhat == 0
                    ? L("Esc — cancel · AltGr alone or Backspace — AltGr mode", "Esc — отмена · AltGr или Backspace — режим AltGr")
                    : _cfg.HotVk == 0
                        ? L("Hold — area · Double-tap — full screen", "Удерживать — область · Дважды — весь экран")
                        : L("Press — area · Twice — full screen", "Нажать — область · Дважды — весь экран");
            Row(g, ref y, L("Screenshot", "Скриншот"), hkSub, !_hotkeyOk, "row:hotkey", cy => KeyChip(g, 0, CX + CW, cy), () => StartRecord(0), controlW: 190);

            string wSub = !_waterOk
                ? L("This shortcut is taken by another app", "Сочетание занято другой программой")
                : _recording && _recWhat == 2
                    ? L("Esc — cancel · Backspace — AltGr + V · Delete — off", "Esc — отмена · Backspace — AltGr + V · Delete — выключить")
                    : L("“How much did you drink?” from anywhere", "Плашка «Сколько выпили?» из любого окна");
            Row(g, ref y, L("Water", "Водный баланс"), wSub, !_waterOk, "row:waterkey", cy => KeyChip(g, 2, CX + CW, cy), () => StartRecord(2), controlW: 190);

            Gfx.Text(g, L("Sections — a letter opens the section while the panel is open", "Разделы — буква открывает раздел, когда панель открыта"),
                F.Caption, C(T.Text3), new RectangleF(CX, y + 14, CW, 16), F.Left);
            y += 34;
            for (int i = 0; i < NPages; i++)
            {
                int page = i;
                bool rec = _recording && _recWhat == 10 + i;
                string sub = !rec ? null
                    : _recBad != '\0'
                        ? L(_recBad + " is used inside sections — choose another letter", _recBad + " занята действием в разделах — выберите другую букву")
                        : L("Press a letter · Backspace — " + Settings.DefaultPageKeys[i] + " · Esc — cancel", "Нажмите букву · Backspace — " + Settings.DefaultPageKeys[i] + " · Esc — отмена");
                Row(g, ref y, NavLabel(i), sub, rec && _recBad != '\0', "row:pk:" + i,
                    cy => Chip(g, rec ? L("Press a letter…", "Нажмите букву…") : PageKey(page).ToString(), CX + CW, cy, rec),
                    () => StartRecord(10 + page), controlW: 160);
            }
        }

        void SettingsCollapsed(Graphics g, ref float y)
        {
            BarPreview(g, ref y);
            string ok = _cfg.OpenKeyText();
            Row(g, ref y, L("Hide the bar", "Скрыть шторку"), L("No strip on the edge · open with " + ok + " or the tray icon", "Полоски у края не будет · открывать " + ok + " или значком в трее"), false, "row:hidebar",
                cy => Toggle(g, "hidebar", CX + CW, cy), () => SetHideBar(!_cfg.HideBar), controlW: 60);

            // size rows stay adjustable while the bar is hidden, just quieter
            float a0 = _alpha;
            if (_cfg.HideBar) _alpha *= 0.45f;
            Row(g, ref y, L("Bar length", "Длина полоски"), null, false, null, cy => Slider(g, "blen", CX + CW, cy));
            Row(g, ref y, L("Bar thickness", "Толщина полоски"), null, false, null, cy => Slider(g, "bth", CX + CW, cy));
            _alpha = a0;
        }

        void SettingsCapture(Graphics g, ref float y)
        {

            Row(g, ref y, L("Show result after capture", "Показывать результат"), L("Preview card in the corner of the screen", "Карточка с превью в углу экрана"), false, "row:result",
                cy => Toggle(g, "result", CX + CW, cy), () =>
                {
                    _cfg.ShowResult = !_cfg.ShowResult; _cfg.Save();
                    _a.To("tgv:result", _cfg.ShowResult ? 1 : 0, 0.28f); Kick();
                }, controlW: 60);


            Row(g, ref y, L("Keep screenshots", "Хранить скриншоты"), L("At most the last 10", "Не больше последних 10"), false, null, cy =>
                Segmented(g, "keep", new[] { L("Always", "Всегда"), L("1 day", "1 день"), L("7 days", "7 дней"), L("30 days", "30 дней") },
                    IndexOfDays(_cfg.KeepDays), CX + CW, cy, 66, SetKeep), controlW: 280);

            Row(g, ref y, L("Keep recordings", "Хранить видео"), L("In Videos\\Shade", "В папке Видео\\Shade"), false, null, cy =>
                Segmented(g, "vkeep", new[] { L("Always", "Всегда"), L("1 day", "1 день"), L("7 days", "7 дней"), L("30 days", "30 дней") },
                    IndexOfDays(_cfg.VideoKeepDays), CX + CW, cy, 66, SetVideoKeep), controlW: 280);

        }

        /// <summary>Top-level row that opens a sub-page: label, current values, chevron.</summary>
        void NavRow(Graphics g, ref float y, int sub, string value)
        {
            Row(g, ref y, SubTitle(sub), null, false, "sub:" + sub, cy =>
            {
                Gfx.Text(g, "\uE76C", F.IconXs, C(T.Text3), new RectangleF(CX + CW - 14, cy - 10, 14, 20), F.Center);
                Gfx.Text(g, value, F.Small, C(T.Text2), new RectangleF(CX + CW - 22 - 220, cy - 10, 220, 20), F.Right);
            }, () => OpenSub(sub), controlW: 220);
        }

        /// <summary>The collapsed bar at its real on-screen size (follows the sliders while dragging).</summary>
        void BarPreview(Graphics g, ref float y)
        {
            float k = 1 / (float)_cfg.Scale;   // the bar ignores the panel scale; the panel's units include it
            float len = (float)SliderValue("blen") * k, th = (float)SliderValue("bth") * k, inset = 4 * k;
            bool vertical = _cfg.Edge >= 2;
            float bh = vertical ? Math.Max(96, len + 40) : 84;
            var box = new RectangleF(CX, y + 10, CW, bh);
            Gfx.Fill(g, box, 12, C(T.Card));
            Gfx.Stroke(g, box, 12, C(T.Hairline), 1 / S);
            RectangleF bar;
            switch (_cfg.Edge)
            {
                case 0: bar = new RectangleF(box.X + (box.Width - len) / 2, box.Y + inset, len, th); break;
                case 1: bar = new RectangleF(box.X + (box.Width - len) / 2, box.Bottom - inset - th, len, th); break;
                case 2: bar = new RectangleF(box.X + inset, box.Y + (box.Height - len) / 2, th, len); break;
                default: bar = new RectangleF(box.Right - inset - th, box.Y + (box.Height - len) / 2, th, len); break;
            }
            float a0 = _alpha;
            if (_cfg.HideBar) _alpha *= 0.3f;
            Gfx.Fill(g, bar, Math.Min(bar.Width, bar.Height) / 2, C(PillColor(0)));
            _alpha = a0;
            string cap = _cfg.HideBar ? L("Hidden — only the tray icon and the shortcut open Shade", "Скрыта — Shade открывается сочетанием клавиш или значком в трее")
                : L("Actual size on the screen edge", "Так полоска выглядит у края экрана");
            var capR = _cfg.Edge == 1 ? new RectangleF(box.X + 14, box.Y + 8, box.Width - 28, 18)
                : _cfg.Edge == 0 ? new RectangleF(box.X + 14, box.Bottom - 26, box.Width - 28, 18)
                : new RectangleF(box.X + 30, box.Bottom - 26, box.Width - 60, 18);
            Gfx.Text(g, cap, F.Caption, C(T.Text3), capR, F.Center);
            y += bh + 14;
        }

        static int IndexOfDays(int days) { int i = Array.IndexOf(KeepOptions, (double)days); return i < 0 ? 0 : i; }

        void Row(Graphics g, ref float y, string label, string sub, bool subWarn, string rowId, Action<float> control, Action click = null, float controlW = 250, string infoId = null, Color? subColor = null)
        {
            const float h = 52;
            var row = new RectangleF(CX, y, CW, h);
            if (rowId != null)
            {
                Gfx.Fill(g, new RectangleF(CX - 10, y + 3, CW + 20, h - 6), 10, C(T.Sel, H(rowId) * 0.5f + P(rowId) * 0.5f));
                AddHit(rowId, row, click);
            }
            float lw = CW - controlW - 16;
            if (sub == null) Gfx.Text(g, label, F.Body, C(T.Text), new RectangleF(CX, y, lw, h), F.Left);
            else
            {
                Gfx.Text(g, label, F.Body, C(T.Text), new RectangleF(CX, y + 8, Math.Max(lw, 200), 20), F.Left);
                Gfx.Text(g, sub, F.Caption, C(subWarn ? T.Red : subColor ?? T.Text2), new RectangleF(CX, y + 28, Math.Max(lw, 200), 16), F.Left);
            }
            if (infoId != null)
            {
                // (i) right after the label; hovering it shows the explanation (drawn by the page)
                float ly = sub == null ? y + h / 2 : y + 18;
                // the glyph (≈10.7 px wide, centred in a 20 px box) starts a space's width (4 px) after the last letter's ink,
                // centred on the capitals
                var ir = new RectangleF(CX + Gfx.InkRight(label, F.Body, S) + 4 - 4.65f, ly - 8, 20, 20);
                float hv = H(infoId);
                Gfx.Fill(g, ir, 10, C(T.Sel, hv * 1.2f));
                Gfx.Text(g, "\uE946", F.IconXs, C(Gfx.Mix(T.Text3, T.Accent, hv)), ir, F.Center);
                AddHit(infoId, RectangleF.Inflate(ir, 4, 4), null);
                _infoAnchor = ir;
            }
            control(y + h / 2);
            using (var pen = new Pen(C(T.Hairline), 1 / S)) g.DrawLine(pen, CX, y + h, CX + CW, y + h);
            y += h;
        }

        void Segmented(Graphics g, string key, string[] labels, int sel, float right, float cy, float segW, Action<int> pick)
        {
            float w = labels.Length * segW + 4, h = 30;
            var tr = new RectangleF(right - w, cy - h / 2, w, h);
            Gfx.Fill(g, tr, 9, C(T.Sel, 1.3f));
            float v = _a.Get("segv:" + key, sel);
            if (!_a.IsActive("segv:" + key) && Math.Abs(v - sel) > 0.01f) { _a.Set("segv:" + key, sel); v = sel; }
            var th = new RectangleF(tr.X + 2 + v * segW, tr.Y + 2, segW, h - 4);
            if (!T.Dark) Gfx.Shadow(g, th, 7, 3, 0.12f * _alpha);
            Gfx.Fill(g, th, 7, C(T.Thumb));
            for (int i = 0; i < labels.Length; i++)
            {
                int ii = i;
                var cr = new RectangleF(tr.X + 2 + i * segW, tr.Y + 2, segW, h - 4);
                string id = "seg:" + key + ":" + i;
                if (i != sel) Gfx.Fill(g, cr, 7, C(T.Sel, H(id) * 0.7f));
                Gfx.Text(g, labels[i], i == sel ? F.SmallSb : F.Small, C(i == sel ? T.Text : T.Text2), cr, F.Center);
                AddHit(id, cr, () => { _a.To("segv:" + key, ii, 0.3f); pick(ii); });
            }
        }

        void Toggle(Graphics g, string key, float right, float cy)
        {
            var tr = new RectangleF(right - 42, cy - 13, 42, 26);
            float v = Gfx.Clamp01(_a["tgv:" + key]);
            Gfx.Fill(g, tr, 13, C(Gfx.Mix(T.ToggleOff, T.Green, v)));
            var kn = new RectangleF(tr.X + 2 + v * 16, tr.Y + 2, 22, 22);
            Gfx.Shadow(g, kn, 11, 3, 0.18f * _alpha);
            Gfx.Fill(g, kn, 11, C(Color.White));
        }

        void Chip(Graphics g, string s, float right, float cy, bool active)
        {
            float w = Gfx.MeasureW(g, s, F.SmallSb) + 28;
            var r = new RectangleF(right - w, cy - 15, w, 30);
            Gfx.Fill(g, r, 8, C(active ? Gfx.Alpha(T.Accent, 0.16f) : T.Sel, active ? 1 : 1.3f));
            if (active) Gfx.Stroke(g, r, 8, C(T.Accent), 1.2f);
            Gfx.Text(g, s, F.SmallSb, C(active ? T.Accent : T.Text), r, F.Center);
        }

        /// <param name="what">0 — screenshot key, 1 — open the bar, 2 — water card</param>
        void KeyChip(Graphics g, int what, float right, float cy)
        {
            bool rec = _recording && _recWhat == what;
            Chip(g, rec ? L("Press a shortcut…", "Нажмите сочетание…") : what == 0 ? _cfg.HotkeyText() : what == 2 ? _cfg.WaterKeyText() : _cfg.OpenKeyText(), right, cy, rec);
        }

        readonly Dictionary<string, RectangleF> _tracks = new Dictionary<string, RectangleF>();

        void Slider(Graphics g, string key, float right, float cy)
        {
            const float tw = 190;
            var track = new RectangleF(right - tw - 58, cy - 2, tw, 4);
            _tracks[key] = track;
            bool active = _slideKey == key;
            double v = SliderValue(key), min = SliderMin(key), max = SliderMax(key);
            float t = (float)((v - min) / (max - min));
            Gfx.Fill(g, track, 2, C(T.Sel, 2f));
            Gfx.Fill(g, new RectangleF(track.X, track.Y, track.Width * t, track.Height), 2, C(T.Accent));
            float td = (float)((SliderDefault(key) - min) / (max - min));
            Gfx.Fill(g, new RectangleF(track.X + track.Width * td - 1, cy + 7, 2, 5), 1, C(T.Text3));
            var knob = new RectangleF(track.X + track.Width * t - 11, cy - 11, 22, 22);
            string id = "slider:" + key;
            Gfx.Shadow(g, knob, 11, 3, 0.2f * _alpha);
            Gfx.Fill(g, Gfx.ScaleAbout(knob, 1 + 0.1f * (active ? 1 : H(id))), 11, C(Color.White));
            Gfx.Stroke(g, knob, 11, C(T.Hairline), 1 / S);
            Gfx.Text(g, SliderText(key, v), F.SmallSb, C(active ? T.Accent : T.Text), new RectangleF(right - 52, cy - 12, 52, 24), F.Right);
            AddHit(id, RectangleF.FromLTRB(track.X - 14, cy - 16, track.Right + 14, cy + 16), null);
        }
    }
}
