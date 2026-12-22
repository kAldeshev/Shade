using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace Shade
{
    /// <summary>Pomodoro and Water: two small daily-health sections.</summary>
    sealed partial class ShadeForm
    {
        static readonly Color Tomato = Color.FromArgb(255, 255, 99, 72);
        static readonly Font BigNum = new Font("Segoe UI Semibold", 34f, GraphicsUnit.Pixel);

        static string Plural(int n, string one, string few, string many)
        {
            int a = Math.Abs(n) % 100, b = a % 10;
            if (a > 10 && a < 20) return many;
            return b == 1 ? one : b >= 2 && b <= 4 ? few : many;
        }

        static string Ml(int v) => v.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", "\u00A0");

        // ═════════════════════════════ Pomodoro ═════════════════════════════
        //
        // The classic rhythm (as in Pomofocus, Session, Be Focused, Flow): focus 25 min, a short break 5 min,
        // after every 4th focus a long break 15 min. A ring counts down; the bar on the screen edge fills while
        // it runs (warm for focus, green for a break); the end of a phase comes as a card with a sound.
        // Space starts / pauses, S skips the phase, Delete resets it (twice — the whole set).

        const int PhFocus = 0, PhShort = 1, PhLong = 2;
        int _pPhase, _pCycle, _pCount, _pMin;
        bool _pRun;
        DateTime _pEnd, _pDay;
        TimeSpan _pLeft;

        int PomoLen(int ph) => ph == PhFocus ? _cfg.PomoFocus : ph == PhShort ? _cfg.PomoShort : _cfg.PomoLong;
        TimeSpan PomoRemaining() => _pRun ? (_pEnd > DateTime.Now ? _pEnd - DateTime.Now : TimeSpan.Zero) : _pLeft;
        float PomoProgress() => Gfx.Clamp01(1 - (float)(PomoRemaining().TotalSeconds / (PomoLen(_pPhase) * 60.0)));
        bool PomoFresh => !_pRun && Math.Abs((_pLeft - TimeSpan.FromMinutes(PomoLen(_pPhase))).TotalSeconds) < 1;

        string PhaseName(int ph) => ph == PhFocus ? L("Focus", "Фокус") : ph == PhShort ? L("Short break", "Короткий перерыв") : L("Long break", "Длинный перерыв");
        Color PhaseColor(int ph) => ph == PhFocus ? Tomato : T.Green;

        void LoadPomo()
        {
            var inv = CultureInfo.InvariantCulture;
            _pPhase = PhFocus; _pLeft = TimeSpan.FromMinutes(_cfg.PomoFocus);
            var p = (_cfg.PomoState ?? "").Split('|');
            if (p.Length == 5 && int.TryParse(p[0], out int ph) && ph >= 0 && ph <= 2
                && long.TryParse(p[2], NumberStyles.Integer, inv, out long end) && end > DateTime.MinValue.Ticks && end < DateTime.MaxValue.Ticks
                && long.TryParse(p[3], NumberStyles.Integer, inv, out long left) && left >= 0 && left <= TimeSpan.FromHours(2).Ticks
                && int.TryParse(p[4], out int cyc))
            {
                _pPhase = ph; _pRun = p[1] == "1"; _pEnd = new DateTime(end); _pLeft = new TimeSpan(left); _pCycle = Math.Max(0, cyc % 4);
            }
            var d = (_cfg.PomoDay ?? "").Split('|');
            if (d.Length == 3 && DateTime.TryParseExact(d[0], "yyyyMMdd", inv, DateTimeStyles.None, out var day))
            {
                _pDay = day; int.TryParse(d[1], out _pCount); int.TryParse(d[2], out _pMin);
            }
            PomoRollDay();
            // ended while Shade was closed: count it, and only make a sound if it was just now
            if (_pRun && _pEnd <= DateTime.Now) PomoComplete((DateTime.Now - _pEnd).TotalMinutes < 2);
            if (_pRun && !_sec.Enabled) _sec.Start();
        }

        void PomoRollDay()
        {
            if (_pDay.Date == DateTime.Today) return;
            _pDay = DateTime.Today; _pCount = 0; _pMin = 0;
        }

        void SavePomo()
        {
            var inv = CultureInfo.InvariantCulture;
            _cfg.PomoState = _pPhase + "|" + (_pRun ? "1" : "0") + "|" + _pEnd.Ticks.ToString(inv) + "|" + _pLeft.Ticks.ToString(inv) + "|" + _pCycle;
            _cfg.PomoDay = _pDay.ToString("yyyyMMdd", inv) + "|" + _pCount + "|" + _pMin;
            _cfg.Save();
        }

        void PomoStart()
        {
            if (_pRun) return;
            if (_pLeft <= TimeSpan.Zero) _pLeft = TimeSpan.FromMinutes(PomoLen(_pPhase));
            _pEnd = DateTime.Now + _pLeft;
            _pRun = true;
            if (!_sec.Enabled) _sec.Start();
            SavePomo();
            Kick();
        }

        void PomoPause()
        {
            if (!_pRun) return;
            _pLeft = PomoRemaining();
            _pRun = false;
            SavePomo();
            Kick();
        }

        void PomoToggle() { if (_pRun) PomoPause(); else PomoStart(); }

        /// <summary>Back to the start of this phase; on a phase that hasn't started — the whole set from the first focus.</summary>
        void PomoReset()
        {
            if (PomoFresh && (_pPhase != PhFocus || _pCycle != 0)) { _pPhase = PhFocus; _pCycle = 0; }
            _pRun = false;
            _pLeft = TimeSpan.FromMinutes(PomoLen(_pPhase));
            SavePomo();
            Kick();
        }

        void PomoSkip()
        {
            int next = _pPhase == PhFocus ? ((_pCycle + 1) % 4 == 0 ? PhLong : PhShort) : PhFocus;
            if (_pPhase == PhFocus) _pCycle = (_pCycle + 1) % 4;   // a skipped focus still moves the set on, but isn't counted
            PomoEnter(next, false);
        }

        void PomoEnter(int phase, bool run)
        {
            _pPhase = phase;
            _pRun = false;
            _pLeft = TimeSpan.FromMinutes(PomoLen(phase));
            if (run) PomoStart(); else { SavePomo(); Kick(); }
        }

        void CheckPomo()
        {
            if (_pRun && DateTime.Now >= _pEnd) PomoComplete(true);
        }

        void PomoComplete(bool notify)
        {
            PomoRollDay();
            int done = _pPhase;
            int next;
            if (done == PhFocus)
            {
                _pCount++; _pMin += _cfg.PomoFocus;
                _pCycle = (_pCycle + 1) % 4;
                next = _pCycle == 0 ? PhLong : PhShort;
            }
            else next = PhFocus;
            bool auto = next == PhFocus ? _cfg.PomoAuto == 2 : _cfg.PomoAuto >= 1;
            PomoEnter(next, auto);
            if (!notify) return;

            string today = L("pomodoros today: " + _pCount, "помидоров за день: " + _pCount);
            CardToast card;
            if (done == PhFocus)
            {
                string brk = PhaseName(next) + " " + PomoLen(next) + L(" min", " мин");
                card = auto
                    ? new CardToast(_wa, _d, L("Focus done — time for a break", "Фокус завершён — пора отдохнуть"), brk + L(" started", " начался") + " · " + today, null, null, null,
                        new[] { new CardToast.Btn(L("Skip break", "Без перерыва"), () => PomoEnter(PhFocus, true)), new CardToast.Btn("OK", null, true) }, () => OpenPinned(PPomo), false, 8000)
                    : new CardToast(_wa, _d, L("Focus done — time for a break", "Фокус завершён — пора отдохнуть"), brk + " · " + today, null, null, null,
                        new[] { new CardToast.Btn(L("Skip break", "Без перерыва"), () => PomoEnter(PhFocus, true)), new CardToast.Btn(L("Start break", "Начать перерыв"), PomoStart, true) }, () => OpenPinned(PPomo), true);
            }
            else
            {
                string foc = L("Focus ", "Фокус ") + _cfg.PomoFocus + L(" min", " мин");
                card = auto
                    ? new CardToast(_wa, _d, L("Break is over", "Перерыв окончен"), foc + L(" started", " начался"), null, null, null,
                        new[] { new CardToast.Btn(L("Pause", "Пауза"), PomoPause), new CardToast.Btn("OK", null, true) }, () => OpenPinned(PPomo), false, 8000)
                    : new CardToast(_wa, _d, L("Break is over", "Перерыв окончен"), foc + L(" — when you're ready", " — когда будете готовы"), null, null, null,
                        new[] { new CardToast.Btn(L("Later", "Позже"), null), new CardToast.Btn(L("Start focus", "Начать фокус"), PomoStart, true) }, () => OpenPinned(PPomo), true);
            }
            card.Silent = true;
            card.Show();
            if (_cfg.TimerSound > 0) Sounds.Play(_cfg.TimerSound, true);   // one short ring, not the looping alarm
            Pulse(PhaseColor(next));
        }

        void SetPomoLen(int which, int minutes)
        {
            bool fresh = PomoFresh;
            if (which == PhFocus) _cfg.PomoFocus = minutes; else if (which == PhShort) _cfg.PomoShort = minutes; else _cfg.PomoLong = minutes;
            if (fresh && _pPhase == which) _pLeft = TimeSpan.FromMinutes(minutes);
            SavePomo();
            Kick();
        }

        static readonly int[] FocusOpts = { 15, 25, 30, 45, 50, 60 }, ShortOpts = { 5, 10, 15 }, LongOpts = { 15, 20, 30 };

        static int Nearest(int[] opts, int v)
        {
            int best = 0;
            for (int i = 1; i < opts.Length; i++) if (Math.Abs(opts[i] - v) < Math.Abs(opts[best] - v)) best = i;
            return best;
        }

        void DrawPomodoro(Graphics g)
        {
            Header(g, L("Pomodoro", "Помодоро"), L("Space — start / pause  ·  S — skip  ·  Delete — reset", "Пробел — старт / пауза  ·  S — пропустить  ·  Delete — сбросить"));
            PomoRollDay();
            var col = PhaseColor(_pPhase);
            float prog = PomoProgress();

            // ring
            const float D = 164;
            var rr = new RectangleF(CX + 8, 80, D, D);
            using (var pen = new Pen(C(T.Sel, 1.6f), 9f)) g.DrawEllipse(pen, RectangleF.Inflate(rr, -5, -5));
            if (prog > 0.002f)
                using (var pen = new Pen(C(col, _pRun ? 1 : 0.55f), 9f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, RectangleF.Inflate(rr, -5, -5), -90, 360 * prog);
            float cx = rr.X + D / 2, cy = rr.Y + D / 2;
            Gfx.Text(g, PhaseName(_pPhase), F.SmallSb, C(col), new RectangleF(rr.X, cy - 44, D, 18), F.Center);
            var left = PomoRemaining();
            int secs = (int)Math.Ceiling(left.TotalSeconds);
            string time = (secs / 60) + ":" + (secs % 60).ToString("00");
            Gfx.Text(g, time, BigNum, C(_pRun ? T.Text : T.Text2), new RectangleF(rr.X, cy - 26, D, 46), F.Center);
            // the set: four dots, filled for focuses done
            float dx = cx - (4 * 8 + 3 * 7) / 2f;
            for (int i = 0; i < 4; i++)
            {
                var dr = new RectangleF(dx + i * 15, cy + 26, 8, 8);
                bool doneDot = i < _pCycle, cur = i == _pCycle && _pPhase == PhFocus;
                Gfx.Fill(g, dr, 4, C(doneDot ? Tomato : T.Sel, doneDot ? 1 : 2));
                if (cur) Gfx.Stroke(g, RectangleF.Inflate(dr, 1.5f, 1.5f), 5.5f, C(Tomato, 0.8f), 1.3f);
            }
            AddHit("pomo:ring", rr, PomoToggle);

            // controls under the ring
            float by = rr.Bottom + 12;
            string main = _pRun ? L("Pause", "Пауза") : PomoFresh ? L("Start", "Старт") : L("Resume", "Продолжить");
            var mb = new RectangleF(CX + 8, by, 104, 34);
            Gfx.Fill(g, Gfx.ScaleAbout(mb, 1 - 0.03f * P("pomo:go")), 17, C(_pRun ? T.Sel : col, _pRun ? 1.6f + H("pomo:go") : 0.9f + 0.1f * H("pomo:go")));
            Gfx.Text(g, _pRun ? "\uE769" : "\uE768", F.IconXs, C(_pRun ? T.Text : Color.White), new RectangleF(mb.X + 12, mb.Y, 14, mb.Height), F.Center);
            Gfx.Text(g, main, F.SmallSb, C(_pRun ? T.Text : Color.White), new RectangleF(mb.X + 30, mb.Y, mb.Width - 36, mb.Height), F.Center);
            AddHit("pomo:go", mb, PomoToggle);
            var sk = new RectangleF(mb.Right + 8, by, 34, 34);
            Gfx.Fill(g, Gfx.ScaleAbout(sk, 1 - 0.04f * P("pomo:skip")), 17, C(T.Sel, 1.3f + H("pomo:skip")));
            Gfx.Text(g, "\uE893", F.IconXs, C(T.Text2), sk, F.Center);
            AddHit("pomo:skip", sk, PomoSkip);
            var rs = new RectangleF(sk.Right + 6, by, 34, 34);
            Gfx.Fill(g, Gfx.ScaleAbout(rs, 1 - 0.04f * P("pomo:reset")), 17, C(T.Sel, 1.3f + H("pomo:reset")));
            Gfx.Text(g, "\uE72C", F.IconXs, C(T.Text2), rs, F.Center);
            AddHit("pomo:reset", rs, PomoReset);
            if (_kbd)
            {
                string sp = L("Space", "Пробел");
                float kw = Gfx.MeasureW(g, sp, F.Key) + 10;
                KeyBadge(g, sp, new RectangleF(mb.Right - kw + 4, mb.Y - 6, kw, 16));
                KeyBadge(g, "S", new RectangleF(sk.Right - 12, sk.Y - 6, 16, 16));
            }
            // names of the round buttons on hover
            float hs = H("pomo:skip"), hr = H("pomo:reset");
            if (hs > 0.01f) Gfx.Text(g, L("Skip", "Пропустить"), F.Caption, C(T.Text2, hs), new RectangleF(CX + 8, by + 38, 200, 16), F.Left);
            else if (hr > 0.01f) Gfx.Text(g, PomoFresh && (_pPhase != PhFocus || _pCycle != 0) ? L("Start the set over", "Начать подход заново") : L("Reset", "Сбросить"), F.Caption, C(T.Text2, hr), new RectangleF(CX + 8, by + 38, 200, 16), F.Left);
            else if (_pRun) Gfx.Text(g, L("until ", "до ") + _pEnd.ToString("H:mm"), F.Caption, C(T.Text3), new RectangleF(CX + 8, by + 38, 200, 16), F.Left);

            // settings on the right
            float rx = CX + D + 40, rw = CX + CW - rx, y = 74;
            PomoRow(g, ref y, rx, rw, L("Focus", "Фокус"), null, "pf", FocusOpts, _cfg.PomoFocus, 40, v => SetPomoLen(PhFocus, v));
            PomoRow(g, ref y, rx, rw, L("Short break", "Короткий перерыв"), null, "ps", ShortOpts, _cfg.PomoShort, 40, v => SetPomoLen(PhShort, v));
            PomoRow(g, ref y, rx, rw, L("Long break", "Длинный перерыв"), L("After 4 breaks", "После 4 перерывов"), "pl", LongOpts, _cfg.PomoLong, 40, v => SetPomoLen(PhLong, v));
            y += 6;
            Gfx.Text(g, L("Mode", "Режим"), F.Body, C(T.Text), new RectangleF(rx, y, rw, 22), F.Left);
            y += 24;
            Segmented(g, "pauto", new[] { L("Manual", "Вручную"), L("Semi-auto", "Полуавто"), L("Auto", "Авто") }, _cfg.PomoAuto, rx + rw, y + 17, Math.Min(86, (rw - 4) / 3),
                i => { _cfg.PomoAuto = i; _cfg.Save(); Kick(); });
            y += 40;
            string autoSub = _cfg.PomoAuto == 0 ? L("Each phase waits for your click", "Каждый этап ждёт вашего нажатия")
                : _cfg.PomoAuto == 1 ? L("Breaks start by themselves, focus waits for you", "Перерыв начнётся сам, фокус — по нажатию")
                : L("Focus and breaks follow each other", "Фокус и перерывы идут друг за другом");
            Gfx.Text(g, autoSub, F.Caption, C(T.Text3), new RectangleF(rx, y, rw, 16), F.Left);

            // today
            string today = _pCount == 0 ? L("No pomodoros today yet", "Сегодня ещё не было помидоров")
                : L("Today: " + _pCount + (_pCount == 1 ? " pomodoro" : " pomodoros") + " · " + HumanMin(_pMin) + " of focus",
                    "Сегодня: " + _pCount + " " + Plural(_pCount, "помидор", "помидора", "помидоров") + " · " + HumanMin(_pMin) + " фокуса");
            Gfx.Text(g, today, F.SmallSb, C(_pCount > 0 ? T.Text : T.Text3), new RectangleF(CX + 8, PH - 40, CW, 22), F.Left);
        }

        string HumanMin(int m) => m < 60 ? m + L(" min", " мин") : (m / 60) + L(" h", " ч") + (m % 60 > 0 ? " " + (m % 60) + L(" min", " мин") : "");

        void PomoRow(Graphics g, ref float y, float x, float w, string label, string sub, string key, int[] opts, int value, float segW, Action<int> set)
        {
            var labels = new string[opts.Length];
            for (int i = 0; i < opts.Length; i++) labels[i] = opts[i].ToString();
            float lw = Math.Max(Gfx.MeasureW(g, label, F.Body), sub != null ? Gfx.MeasureW(g, sub, F.Caption) : 0);
            segW = Math.Min(segW, (w - lw - 12) / opts.Length);
            if (sub == null) Gfx.Text(g, label, F.Body, C(T.Text), new RectangleF(x, y, w, 40), F.Left);
            else
            {
                Gfx.Text(g, label, F.Body, C(T.Text), new RectangleF(x, y + 1, w, 22), F.Left);
                Gfx.Text(g, sub, F.Caption, C(T.Text3), new RectangleF(x, y + 21, w, 16), F.Left);
            }
            Segmented(g, key, labels, Nearest(opts, value), x + w, y + 20, segW, i => set(opts[i]));
            y += 42;
        }

        // ═════════════════════════════ Water ═════════════════════════════
        //
        // A daily goal in ml and the size of your glass (the number of glasses follows from them).
        // Every N minutes during the day, while the goal isn't reached, a card asks how much you drank:
        // an empty, a half or a full glass. The same card opens any time with the shortcut (AltGr + V).

        WaterLog _water;
        WaterCard _waterCard;
        DateTime _waterPrompt = DateTime.Now;   // last reminder (or start): the next one counts from here or from the last sip

        int WaterGlasses => (int)Math.Ceiling(_cfg.WaterGoal / (double)Math.Max(1, _cfg.WaterGlass));

        string WaterStatus(int total)
        {
            double glasses = Math.Round(total / (double)Math.Max(1, _cfg.WaterGlass) * 2) / 2;   // to half a glass
            string gs = glasses.ToString("0.#", CultureInfo.InvariantCulture);
            if (_cfg.Ru) gs = gs.Replace('.', ',');
            return L(Ml(total) + " of " + Ml(_cfg.WaterGoal) + " ml · " + gs + " of " + WaterGlasses + " glasses",
                     Ml(total) + " из " + Ml(_cfg.WaterGoal) + " мл · " + gs + " из " + WaterGlasses + " " + Plural(WaterGlasses, "стакана", "стаканов", "стаканов"));
        }

        void AddWater(int ml)
        {
            if (ml <= 0) return;
            bool before = _water.TodayMl() >= _cfg.WaterGoal;
            _water.Sips.Add(new WaterSip { At = DateTime.Now, Ml = ml });
            _water.Sips.Sort((a, b) => a.At.CompareTo(b.At));
            _water.Save();
            Flash("water:glass");
            if (!before && _water.TodayMl() >= _cfg.WaterGoal) Pulse(GlassArt.Water);
            Kick();
        }

        void UndoWater(WaterSip s)
        {
            if (s == null) return;
            _water.Sips.Remove(s);
            _water.Save();
            Kick();
        }

        void UndoLastWater()
        {
            var t = _water.Today();
            if (t.Count > 0) UndoWater(t[t.Count - 1]);
        }

        /// <param name="manual">by the shortcut: takes the keyboard; else a reminder</param>
        void ShowWaterCard(bool manual)
        {
            if (_waterCard != null && !_waterCard.IsDisposed && !_waterCard.Leaving)
            {
                if (manual) _waterCard.TakeKeys();
                return;
            }
            var scr = manual ? Screen.FromPoint(Cursor.Position) : _mon;
            int total = _water.TodayMl();
            string title = manual ? L("How much did you drink?", "Сколько выпили?") : L("Time to drink some water", "Пора выпить воды");
            var card = new WaterCard(scr.WorkingArea, Native.ScaleOf(scr.Bounds), _cfg.Ru, title, WaterStatus(total),
                total / (float)Math.Max(1, _cfg.WaterGoal), _cfg.WaterGlass, manual, ml => { AddWater(ml); _waterPrompt = DateTime.Now; });
            card.FormClosed += (s, e) => { if (_waterCard == card) _waterCard = null; _waterPrompt = DateTime.Now; TrimSoon(); };
            _waterCard = card;
            card.Show();
            if (!manual)
            {
                Sounds.Play(1, true);   // the soft one, once
                Pulse(GlassArt.Water);
            }
        }

        /// <summary>When the next reminder is due, or null (off, goal reached).</summary>
        DateTime? NextWaterReminder()
        {
            if (_cfg.WaterEvery <= 0 || _water.TodayMl() >= _cfg.WaterGoal) return null;
            var from = DateTime.Today.AddHours(_cfg.WaterFrom);
            var to = DateTime.Today.AddHours(_cfg.WaterTo);
            var last = _water.LastToday();
            if (_waterPrompt > last) last = _waterPrompt;
            if (last < from) last = from;
            var next = last.AddMinutes(_cfg.WaterEvery);
            if (next < from) next = from;
            return next < to ? next : (DateTime?)null;
        }

        void CheckWater()
        {
            if (_water == null || _overlay != null || _picker != null || _suppressed) return;
            if (_waterCard != null) return;
            var next = NextWaterReminder();
            if (next.HasValue && DateTime.Now >= next.Value && DateTime.Now.Hour >= _cfg.WaterFrom && DateTime.Now.Hour < _cfg.WaterTo)
            {
                _waterPrompt = DateTime.Now;
                ShowWaterCard(false);
            }
        }

        void SetWaterGoal(int v) { _cfg.WaterGoal = Math.Max(Settings.MinGoal, Math.Min(Settings.MaxGoal, v)); _cfg.Save(); Kick(); }
        void SetWaterGlass(int v) { _cfg.WaterGlass = Math.Max(Settings.MinGlass, Math.Min(Settings.MaxGlass, v)); _cfg.Save(); Kick(); }
        void SetWaterGlasses(int n) { n = Math.Max(1, Math.Min(Settings.MaxGoal / _cfg.WaterGlass, n)); SetWaterGoal(Math.Max(Settings.MinGoal, n * _cfg.WaterGlass)); }

        void SetWaterHours(int from, int to)
        {
            from = Math.Max(0, Math.Min(22, from));
            to = Math.Max(from + 1, Math.Min(24, to));
            _cfg.WaterFrom = from; _cfg.WaterTo = to; _cfg.Save(); Kick();
        }

        static readonly int[] EveryOpts = { 0, 30, 60, 90, 120 };

        void DrawWater(Graphics g)
        {
            string key = _cfg.WaterKeyText();
            Header(g, L("Water", "Водный баланс"), L("Enter — glass · 1 — half a glass · Delete — undo · " + key + " — the card",
                                                     "Enter — стакан · 1 — пол стакана · Delete — отменить · " + key + " — плашка"));
            int total = _water.TodayMl();
            float level = total / (float)Math.Max(1, _cfg.WaterGoal);

            // the glass, filling as the day goes
            float lx = CX + 8, lw = 168;
            var gr = new RectangleF(lx + lw / 2 - 44, 80, 88, 116);
            float shown = _a.Get("water:lvl", level);
            if (!_a.IsActive("water:lvl") && Math.Abs(shown - level) > 0.001f) { _a.To("water:lvl", level, 0.5f, 0.8f); _wantFrames = true; }
            GlassArt.Draw(g, gr, Math.Min(1, shown), C(Gfx.Mix(T.Text2, GlassArt.Water, 0.5f)), _alpha, 2.4f);
            float cp = _a["cp:water:glass"];
            if (cp > 0.01f) Gfx.Text(g, "+", F.Title, C(GlassArt.Water, cp), new RectangleF(gr.Right - 4, gr.Y - 6, 30, 30), F.Left);
            if (level >= 1) Gfx.Text(g, "\uE73E", F.IconSm, C(T.Green), new RectangleF(gr.Right + 2, gr.Bottom - 22, 20, 20), F.Center);

            Gfx.Text(g, Ml(total) + L(" ml", " мл"), F.Num, C(T.Text), new RectangleF(lx, gr.Bottom + 8, lw, 26), F.Center);
            Gfx.Text(g, L("of ", "из ") + Ml(_cfg.WaterGoal) + L(" ml", " мл"), F.Caption, C(T.Text2), new RectangleF(lx, gr.Bottom + 34, lw, 16), F.Center);

            float by = gr.Bottom + 58;
            int half = (int)Math.Round(_cfg.WaterGlass / 2.0);
            string hl = L("Half a glass", "Пол стакана"), fl = L("Glass", "Стакан");
            float hw = Gfx.MeasureW(g, "+ " + hl, F.SmallSb) + 18, fw = Gfx.MeasureW(g, "+ " + fl, F.SmallSb) + 18;
            float bw1 = Math.Max(hw, (lw - 8) * hw / (hw + fw)), bx = lx + Math.Min(0, (lw - 8 - bw1 - fw) / 2), bw2 = Math.Max(fw, lw - 8 - bw1);
            WaterAddButton(g, new RectangleF(bx, by, bw1, 32), "wadd:half", hl, half, "1", () => AddWater(half));
            WaterAddButton(g, new RectangleF(bx + bw1 + 8, by, bw2, 32), "wadd:full", fl, _cfg.WaterGlass, "↵", () => AddWater(_cfg.WaterGlass));

            // settings on the right
            float rx = CX + lw + 36, rw = CX + CW - rx, y = 74;
            WaterRow(g, ref y, rx, rw, L("Daily goal", "Норма в день"), "wgoal", Ml(_cfg.WaterGoal) + L(" ml", " мл"), 94,
                () => SetWaterGoal(_cfg.WaterGoal - 100), () => SetWaterGoal(_cfg.WaterGoal + 100), _cfg.WaterGoal, SetWaterGoal);
            WaterRow(g, ref y, rx, rw, L("Glass", "Объём стакана"), "wglass", _cfg.WaterGlass + L(" ml", " мл"), 94,
                () => SetWaterGlass(_cfg.WaterGlass - 10), () => SetWaterGlass(_cfg.WaterGlass + 10), _cfg.WaterGlass, SetWaterGlass);
            WaterRow(g, ref y, rx, rw, L("Glasses a day", "Стаканов в день"), "wcount", WaterGlasses.ToString(), 94,
                () => SetWaterGlasses(WaterGlasses - 1), () => SetWaterGlasses(WaterGlasses + 1), WaterGlasses, SetWaterGlasses);

            Gfx.Text(g, L("Remind", "Напоминать"), F.Body, C(T.Text), new RectangleF(rx, y, 90, 40), F.Left);
            var ev = new[] { L("Off", "Выкл."), "30" + L("m", "м"), "1" + L("h", "ч"), L("1.5h", "1,5ч"), "2" + L("h", "ч") };
            Segmented(g, "wevery", ev, Nearest(EveryOpts, _cfg.WaterEvery), rx + rw, y + 20, Math.Min(46, (rw - 90) / ev.Length),
                i => { _cfg.WaterEvery = EveryOpts[i]; _cfg.Save(); _waterPrompt = DateTime.Now; Kick(); });
            y += 42;
            float a0 = _alpha;
            if (_cfg.WaterEvery == 0) _alpha *= 0.45f;
            Gfx.Text(g, L("During", "Время"), F.Body, C(T.Text), new RectangleF(rx, y, 70, 40), F.Left);
            float sx = Stepper(g, "wto", _cfg.WaterTo.ToString("00") + ":00", rx + rw, y + 20, 46, () => SetWaterHours(_cfg.WaterFrom, _cfg.WaterTo - 1), () => SetWaterHours(_cfg.WaterFrom, _cfg.WaterTo + 1),
                _cfg.WaterTo, v => SetWaterHours(_cfg.WaterFrom, v));
            Gfx.Text(g, "–", F.Body, C(T.Text2), new RectangleF(sx - 14, y, 12, 40), F.Center);
            Stepper(g, "wfrom", _cfg.WaterFrom.ToString("00") + ":00", sx - 16, y + 20, 46, () => SetWaterHours(_cfg.WaterFrom - 1, _cfg.WaterTo), () => SetWaterHours(_cfg.WaterFrom + 1, _cfg.WaterTo),
                _cfg.WaterFrom, v => SetWaterHours(v, Math.Max(_cfg.WaterTo, v + 1)));
            _alpha = a0;
            y += 42;
            var next = NextWaterReminder();
            string nextText = total >= _cfg.WaterGoal ? L("Today's goal is reached — well done", "Норма на сегодня выполнена — отлично")
                : _cfg.WaterEvery == 0 ? L("Reminders are off — " + key + " opens the card", "Напоминания выключены — " + key + " открывает плашку")
                : next.HasValue ? L("Next reminder at ", "Следующее напоминание в ") + next.Value.ToString("H:mm")
                : L("Reminders resume tomorrow at ", "Напоминания продолжатся завтра в ") + _cfg.WaterFrom + ":00";
            Gfx.Text(g, nextText, F.Caption, C(total >= _cfg.WaterGoal ? T.Green : T.Text3), new RectangleF(rx, y + 2, rw, 16), F.Left);

            // today's sips
            var sips = _water.Today();
            float top = Math.Max(by + 44, y + 28);
            Gfx.Text(g, L("Today", "Сегодня"), F.Caption, C(T.Text3), new RectangleF(CX + 8, top, 100, 16), F.Left);
            var area = new RectangleF(CX - 12, top + 18, CW + 24, PH - 12 - (top + 18));
            float sc = BeginScroll(g, PWater, area, out var st);
            float x = CX + 8, cy0 = area.Y + 4 - sc, yy = cy0;
            if (sips.Count == 0)
                Gfx.Text(g, L("Nothing yet — the first glass is the best", "Пока ничего — первый стакан самый важный"), F.Small, C(T.Text3), new RectangleF(x, yy, CW, 24), F.Left);
            for (int i = sips.Count - 1; i >= 0; i--)
            {
                var s = sips[i];
                string txt = s.At.ToString("H:mm") + "  ·  " + s.Ml + L(" ml", " мл");
                string id = "sip:" + s.At.Ticks;
                float w = Gfx.MeasureW(g, txt, F.Small) + 46;
                if (x + w > CX + CW && x > CX + 8) { x = CX + 8; yy += 32; }
                var r = new RectangleF(x, yy, w, 26);
                float hv = Math.Max(H(id), H("x" + id));
                Gfx.Fill(g, r, 13, C(T.Sel, 1.2f + hv));
                Gfx.Text(g, "\uEB42", F.IconXs, C(GlassArt.Water), new RectangleF(r.X + 8, r.Y, 14, r.Height), F.Center);
                Gfx.Text(g, txt, F.Small, C(T.Text), new RectangleF(r.X + 24, r.Y, w - 24, r.Height), F.Left);
                var xr = new RectangleF(r.Right - 22, r.Y + 4, 18, 18);
                if (hv > 0.01f)
                {
                    Gfx.Fill(g, xr, 9, C(T.Sel, hv * (1 + 1.5f * H("x" + id))));
                    Gfx.Text(g, "\uE711", F.IconXs, C(Gfx.Mix(T.Text2, T.Red, H("x" + id)), hv), xr, F.Center);
                }
                AddHit(id, r, null);
                AddHit("x" + id, xr, () => UndoWater(s));
                x += w + 6;
            }
            EndScroll(g, PWater, st, area, yy + 32 - cy0);
        }

        void WaterAddButton(Graphics g, RectangleF r, string id, string label, int ml, string key, Action act)
        {
            Gfx.Fill(g, Gfx.ScaleAbout(r, 1 - 0.04f * P(id)), 10, C(GlassArt.Water, 0.14f + 0.1f * H(id)));
            Gfx.Text(g, "+ " + label, F.SmallSb, C(GlassArt.Water), new RectangleF(r.X, r.Y, r.Width, r.Height), F.Center);
            if (_kbd) KeyBadge(g, key, new RectangleF(r.Right - 12, r.Y - 7, 16, 16));
            AddHit(id, r, act);
        }

        void WaterRow(Graphics g, ref float y, float x, float w, string label, string id, string value, float valueW, Action minus, Action plus, int raw, Action<int> set)
        {
            Gfx.Text(g, label, F.Body, C(T.Text), new RectangleF(x, y, w - valueW - 60, 40), F.Left);
            Stepper(g, id, value, x + w, y + 20, valueW, minus, plus, raw, set);
            y += 42;
        }

        /// <summary>− value + ; a click on the value lets you type the number. Returns its left edge.</summary>
        float Stepper(Graphics g, string id, string value, float right, float cy, float valueW, Action minus, Action plus, int raw, Action<int> set)
        {
            const float b = 26;
            var pr = new RectangleF(right - b, cy - b / 2, b, b);
            var vr = new RectangleF(pr.X - valueW, cy - 14, valueW, 28);
            var mr = new RectangleF(vr.X - b, cy - b / 2, b, b);
            var box = RectangleF.FromLTRB(mr.X, cy - 15, pr.Right, cy + 15);
            Gfx.Fill(g, box, 9, C(T.Sel, 1.3f));
            Gfx.Fill(g, Gfx.ScaleAbout(mr, 1 - 0.1f * P(id + "-")), 7, C(T.Sel, H(id + "-") * 1.4f));
            Gfx.Fill(g, Gfx.ScaleAbout(pr, 1 - 0.1f * P(id + "+")), 7, C(T.Sel, H(id + "+") * 1.4f));
            Gfx.Text(g, "\uE738", F.IconXs, C(T.Text2), mr, F.Center);
            Gfx.Text(g, "\uE710", F.IconXs, C(T.Text2), pr, F.Center);
            bool editing = _ek == EK.Num && _numId == id;
            if (editing)
            {
                Gfx.Fill(g, RectangleF.Inflate(vr, 1, -1), 7, C(T.Card));
                Gfx.Stroke(g, RectangleF.Inflate(vr, 1, -1), 7, C(T.Accent), 1.5f);
                float ew = Math.Min(vr.Width - 8, Gfx.MeasureW(g, _numEd.Text, F.SmallSb) + 3);
                DrawEditor(g, _numEd, new RectangleF(vr.X + (vr.Width - ew) / 2, vr.Y + 3, ew, vr.Height - 6), F.SmallSb, "", true, T.Text);
            }
            else
            {
                if (H(id + "=") > 0.01f) Gfx.Fill(g, RectangleF.Inflate(vr, 1, -1), 7, C(T.Sel, H(id + "=") * 1.2f));
                Gfx.Text(g, value, F.SmallSb, C(T.Text), vr, F.Center);
            }
            AddHit(id + "=", vr, () => BeginNumEdit(id, raw, set));
            AddHit(id + "-", mr, minus);
            AddHit(id + "+", pr, plus);
            return box.X;
        }
    }
}
