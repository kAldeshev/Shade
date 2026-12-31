using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Shade
{
    sealed class Hit
    {
        public string Id;
        public RectangleF R;
        public Action Click;
    }

    /// <summary>
    /// The shade: a thin pill on a screen edge that morphs into a panel on hover
    /// (or Alt + AltGr). All motion is spring-driven and interruptible; the frame
    /// timer only runs while something moves, so idle CPU is zero.
    /// Split into: core (this file), Pages (drawing), Input (mouse/keys/editing), Features.
    /// </summary>
    sealed partial class ShadeForm : LayeredWindow
    {
        // Panel geometry, logical px (× S on screen); width/height come from settings, fitted to the screen
        const float SB = 212, CX = SB + 24;
        float _pw = 740, _ph = 400;
        float PW => _pw;
        float PH => _ph;
        float CW => _pw - SB - 48;
        const int PShots = 0, PRec = 1, POften = 2, PNote = 3, PTimers = 4, PPomo = 5, PWater = 6, PColors = 7, PSettings = 8, NPages = 9;
        char PageKey(int page) => _cfg.PageKeys[page];

        enum St { Collapsed, Hinting, Expanded }

        readonly Settings _cfg = Settings.Load();
        readonly ShotStore _store;
        readonly VideoStore _videos = new VideoStore();
        readonly Updater _upd = new Updater();
        readonly List<NoteItem> _notes;
        readonly Animator _a = new Animator();
        readonly Timer _frame = new Timer { Interval = 15 };
        readonly Timer _poll = new Timer { Interval = 40 };
        readonly Timer _fsCheck = new Timer { Interval = 1500 };
        readonly Timer _sec = new Timer { Interval = 1000 };
        readonly Stopwatch _clock = Stopwatch.StartNew();
        double _lastT;
        bool _hiRes;

        St _state;
        long _hintStart, _leaveStart, _pinnedUntil, _graceUntil;
        int _page;
        float S = 1, _d = 1;      // S = dpi × user scale (panel), _d = dpi only (pill)
        Screen _mon;
        Rectangle _wa, _scr, _full, _small;
        RectangleF _panel, _zone;
        float _along;
        readonly List<Hit> _hits = new List<Hit>();
        string _hover, _press;
        float _alpha = 1;
        Theme T = Theme.Current;

        bool _suppressed, _quitting;
        NotifyIcon _tray;
        KeyHook _hook;

        long Now => _clock.ElapsedMilliseconds;
        string L(string en, string ru) => _cfg.L(en, ru);

        public ShadeForm()
        {
            _store = new ShotStore(this);
            _notes = NoteStore.Load();
            _water = WaterLog.Load();
            _frame.Tick += (s, e) => FrameTick();
            _poll.Tick += (s, e) => PollTick();
            _fsCheck.Tick += (s, e) => SlowTick();
            _sec.Tick += (s, e) => SecondTick();
            _upd.Changed += OnUpdateChanged;
            _autoStart = AutoStart.Enabled;
            for (int i = 0; i < NPages; i++) _ksel[i] = -1;
            Animator.Speed = Native.ReducedMotion() ? 0.35f : 1f;
            Deactivate += (s, e) => OnDeactivated();
            CreateTray();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _store.Load();
            if (!_cfg.Unread) _store.Prune(_cfg.KeepDays);
            _videos.Load();
            if (!_cfg.Unread) _videos.Prune(_cfg.VideoKeepDays);
            SyncNoteReminders();
            Relayout();
            ApplyHotkey();
            LoadPomo();
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.UserPreferenceChanged += OnPrefChanged;
            Render();
            _fsCheck.Start();
            if (_cfg.Timers.Count > 0) { _sec.Start(); CheckTimers(); }
            Native.TrimMemory();
            TrimSoon();
            if (_cfg.Unread || NoteStore.Unread || _water.Unread) After(1000, ShowUnread);
            After(20000, () => { Updater.CleanTemp(); AutoCheckUpdate(); });
        }

        // ───────────────────────────── layout ─────────────────────────────

        static Screen FindScreen(string name)
        {
            if (!string.IsNullOrEmpty(name))
                foreach (var s in Screen.AllScreens) if (s.DeviceName == name) return s;
            return Screen.PrimaryScreen;
        }

        void Relayout()
        {
            _mon = FindScreen(_cfg.Monitor);
            _wa = _mon.WorkingArea; _scr = _mon.Bounds;
            _d = Native.ScaleOf(_scr);
            S = _d * (float)_cfg.Scale;
            float m = 8 * _d;
            _pw = Math.Min(_cfg.PanelW, (_wa.Width - 2 * m) / S);
            _ph = Math.Min(_cfg.PanelH, (_wa.Height - 2 * m) / S);
            float pw = PW * S, ph = PH * S;
            // hover zone: always holds the bar at its largest (hint + pulse), never smaller than before
            float zl = Math.Max(260, _cfg.BarLen * 1.8f + 20) * _d, zt = Math.Max(14, 6 + _cfg.BarThick * 1.6f) * _d;
            int e = _cfg.Edge;

            if (e < 2) _along = Gfx.Clamp(Gfx.Lerp(_wa.Left, _wa.Right, (float)_cfg.Pos), _wa.Left + zl / 2, _wa.Right - zl / 2);
            else _along = Gfx.Clamp(Gfx.Lerp(_wa.Top, _wa.Bottom, (float)_cfg.Pos), _wa.Top + zl / 2, _wa.Bottom - zl / 2);

            switch (e)
            {
                case 0: _zone = new RectangleF(_along - zl / 2, _wa.Top, zl, zt); break;
                case 1: _zone = new RectangleF(_along - zl / 2, _wa.Bottom - zt, zl, zt); break;
                case 2: _zone = new RectangleF(_wa.Left, _along - zl / 2, zt, zl); break;
                default: _zone = new RectangleF(_wa.Right - zt, _along - zl / 2, zt, zl); break;
            }
            float px = Gfx.Clamp(_along - pw / 2, _wa.Left + m, Math.Max(_wa.Left + m, _wa.Right - m - pw));
            float py = Gfx.Clamp(_along - ph / 2, _wa.Top + m, Math.Max(_wa.Top + m, _wa.Bottom - m - ph));
            switch (e)
            {
                case 0: _panel = new RectangleF(px, _wa.Top + m, pw, ph); break;
                case 1: _panel = new RectangleF(px, _wa.Bottom - m - ph, pw, ph); break;
                case 2: _panel = new RectangleF(_wa.Left + m, py, pw, ph); break;
                default: _panel = new RectangleF(_wa.Right - m - pw, py, pw, ph); break;
            }
            var big = RectangleF.Union(RectangleF.Inflate(_panel, 44 * S + 4, 44 * S + 4), _zone);
            _full = Rectangle.Intersect(Gfx.Out(big), _scr);
            _small = Gfx.Out(_zone);
        }

        /// <summary>The collapsed bar: BarLen × BarThick, a little longer and thicker as the pointer nears it (hint) or on a capture flash (pulse).</summary>
        RectangleF PillFor(int edge, Rectangle wa, float along, float d, float hint, float pulse)
        {
            float len = d * _cfg.BarLen * (1 + 0.5f * hint + 0.22f * pulse), th = d * _cfg.BarThick * (1 + 0.3f * hint + 0.2f * pulse), inset = d * 4;
            switch (edge)
            {
                case 0: return new RectangleF(along - len / 2, wa.Top + inset, len, th);
                case 1: return new RectangleF(along - len / 2, wa.Bottom - inset - th, len, th);
                case 2: return new RectangleF(wa.Left + inset, along - len / 2, th, len);
                default: return new RectangleF(wa.Right - inset - th, along - len / 2, th, len);
            }
        }

        RectangleF PillRect(float hint, float pulse) => PillFor(_cfg.Edge, _wa, _along, _d, hint, pulse);

        // ───────────────────────────── frame loop ─────────────────────────────

        bool _wantFrames;   // set while drawing when a spring was started from Draw

        void Kick()
        {
            if (!_frame.Enabled)
            {
                _lastT = _clock.Elapsed.TotalSeconds;
                if (!_hiRes) { Native.timeBeginPeriod(1); _hiRes = true; }
                _frame.Start();
            }
            Render();
        }

        void FrameTick()
        {
            double t = _clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(0.05, t - _lastT);
            _lastT = t;
            bool moving = _a.Step(dt);
            if (!moving)
            {
                _frame.Stop();
                if (_hiRes) { Native.timeEndPeriod(1); _hiRes = false; }
                if (_pillSprung && !_dragging) _pillSprung = false;
            }
            Render();
            if (!moving && _state == St.Collapsed && _a["p"] < 0.002f) TrimSoon();
        }

        void Render()
        {
            if (!IsHandleCreated || IsDisposed) return;
            Rectangle win;
            if (_dragging || _pillSprung)
            {
                var r = SpringRect();
                var dd = _dragging ? _dD : _d;
                win = Gfx.Out(RectangleF.Inflate(r, 24 * dd, 24 * dd));
                if (!_dragging) win = Rectangle.Union(win, _small);
            }
            else win = (_a["p"] > 0.002f || _state == St.Expanded) ? _full : _small;
            Present(win, Draw);
            if (_wantFrames) { _wantFrames = false; if (!_frame.Enabled) { _lastT = _clock.Elapsed.TotalSeconds; if (!_hiRes) { Native.timeBeginPeriod(1); _hiRes = true; } _frame.Start(); } }
        }

        // ───────────────────────────── state machine ─────────────────────────────

        void BeginHint()
        {
            if (_state != St.Collapsed || _dragging) return;
            _state = St.Hinting;
            _hintStart = Now;
            _a.To("hint", 1, 0.2f);
            _poll.Start();
            Kick();
        }

        void Expand()
        {
            if (_state == St.Expanded) return;
            _state = St.Expanded;
            _leaveStart = 0;
            Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x2 | 0x1 | 0x10);
            _a.Set("sel", SideY(_page));
            _a.Set("tgv:result", _cfg.ShowResult ? 1 : 0);
            _a.Set("tgv:hidebar", _cfg.HideBar ? 1 : 0);
            _autoStart = AutoStart.Enabled;
            _a.Set("tgv:auto", _autoStart ? 1 : 0);
            _a.Set("tgv:autoupd", _cfg.AutoUpdate ? 1 : 0);
            _a.To("p", 1, 0.36f);
            _poll.Start();
            Kick();
        }

        void Collapse(bool restoreFocus = true)
        {
            if (_state == St.Collapsed) return;
            if (_ek != EK.None) CommitEdit(false);
            if (_recording) CancelRecord(false);
            _slideKey = null;
            _state = St.Collapsed;
            SetHover(null);
            _a.To("p", 0, 0.3f);
            _a.To("hint", 0, 0.3f);
            _poll.Stop();
            if (_kbdOpen) _kbdOpen = false;
            _kbd = false;
            _side = false;
            GiveBackFocus(restoreFocus);
            Kick();
        }

        void OpenPinned(int page)
        {
            if (_page != page) { _page = page; _a.Set("page", 1); }
            if (_state != St.Expanded) Expand();
            _a.Set("sel", SideY(_page));
            _pinnedUntil = Now + 5000;
            Kick();
        }

        /// <summary>Alt + AltGr: open with keyboard focus, or close.</summary>
        void ToggleByKeyboard()
        {
            if (_state == St.Expanded && (_kbdOpen || Native.GetForegroundWindow() == Handle)) { Collapse(); return; }
            if (_overlay != null || _picker != null) return;
            if (_state != St.Expanded) Expand();
            _kbdOpen = true;
            _kbd = true;
            _side = true;   // start on the section list
            _pinnedUntil = long.MaxValue; // stays until Esc / click elsewhere / mouse enters then leaves
            TakeFocus();
            Kick();
        }

        void GoPage(int i)
        {
            if (i == _page) { if (i == PSettings && _setSub != 0) OpenSub(0); return; }   // again → back to the top level
            if (_ek != EK.None) CommitEdit(false);
            if (_recording) CancelRecord(false);
            _page = i;
            _a.To("sel", SideY(i), 0.3f, 1, SideY(i));
            _a.Set("page", 0);
            _a.To("page", 1, 0.28f);
            Kick();
        }

        void PollTick()
        {
            var c = Cursor.Position;
            long now = Now;
            if (_maybeDrag || _dragging) return;
            if (_state == St.Hinting)
            {
                if (RectangleF.Inflate(_zone, 2, 2).Contains(c)) { if (now - _hintStart >= 110) Expand(); }
                else { _state = St.Collapsed; _a.To("hint", 0, 0.3f); _poll.Stop(); Kick(); }
                return;
            }
            if (_state != St.Expanded) { _poll.Stop(); return; }

            bool inside = RectangleF.Inflate(_panel, 14 * S, 14 * S).Contains(c) || _zone.Contains(c);
            if (inside) { _leaveStart = 0; _pinnedUntil = 0; }
            else if (_ek == EK.None && !_recording && !_sliding && now > _pinnedUntil && now > _graceUntil && MouseButtons == MouseButtons.None)
            {
                if (_leaveStart == 0) _leaveStart = now;
                else if (now - _leaveStart >= 320) { Collapse(); return; }
            }
            if (_ek != EK.None)
            {
                bool on = ((now - _caretT) / 530) % 2 == 0;
                if (on != _blinkOn) { _blinkOn = on; Render(); }
            }
        }

        /// <summary>Another program held a data file while Shade started.</summary>
        void ShowUnread()
        {
            if (_cfg.Unread)
                new CardToast(_wa, _d, L("Couldn't read the settings", "Не удалось прочитать настройки"),
                    L("Changes won't be saved — restart Shade", "Изменения не сохранятся — перезапустите Shade"), sticky: true,
                    buttons: new[] { new CardToast.Btn("OK", null, true) }).Show();
            if (NoteStore.Unread || _water.Unread)
                new CardToast(_wa, _d, NoteStore.Unread ? L("Couldn't read the notes", "Не удалось прочитать заметки") : L("Couldn't read the water log", "Не удалось прочитать журнал воды"),
                    L("The file is busy — Shade keeps trying", "Файл занят — Shade повторит попытку"), lifeMs: 8000).Show();
        }

        /// <summary>Notes or water that couldn't be read at start: try again.</summary>
        void ReadLate()
        {
            bool any = false;
            if (NoteStore.Unread) { SaveNotes(); if (!NoteStore.Unread) { SyncNoteReminders(); any = true; } }
            if (_water.Unread) { _water.Save(); any |= !_water.Unread; }
            if (any) Kick();
        }

        int _slowTicks;
        void SlowTick()
        {
            CheckFullscreen();
            if (NoteStore.Unread || _water.Unread) ReadLate();
            CheckWater();
            if (++_slowTicks % 2400 == 0) // ~hourly
            {
                bool a = !_cfg.Unread && _store.Prune(_cfg.KeepDays), b = !_cfg.Unread && _rec == null && _videos.Prune(_cfg.VideoKeepDays);
                if (a || b) Render();
                AutoCheckUpdate();
            }
        }

        void CheckFullscreen()
        {
            bool fs = false;
            try
            {
                var fg = Native.GetForegroundWindow();
                if (fg != IntPtr.Zero && fg != Handle && fg != Native.GetShellWindow() && fg != Native.GetDesktopWindow()
                    && (_overlay == null || fg != _overlay.Handle) && (_picker == null || fg != _picker.Handle))
                {
                    var sb = new StringBuilder(64);
                    Native.GetClassName(fg, sb, 64);
                    string cls = sb.ToString();
                    if (cls != "WorkerW" && cls != "Progman" && Native.GetWindowRect(fg, out var r))
                        fs = r.Left <= _scr.Left && r.Top <= _scr.Top && r.Right >= _scr.Right && r.Bottom >= _scr.Bottom;
                }
            }
            catch { }
            if (fs != _suppressed)
            {
                _suppressed = fs;
                if (_state == St.Collapsed) Render();
            }
        }

        void After(int ms, Action a)
        {
            var t = new Timer { Interval = Math.Max(1, ms) };
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); if (!IsDisposed) a(); };
            t.Start();
        }

        bool _trimPending;
        void TrimSoon()
        {
            if (_trimPending) return;
            _trimPending = true;
            After(1500, () =>
            {
                _trimPending = false;
                if (_state == St.Collapsed && _overlay == null && _picker == null && _rec == null && !_frame.Enabled) Native.TrimMemory();
            });
        }

        // ───────────────────────────── focus ─────────────────────────────

        IntPtr _prevFg;

        void TakeFocus()
        {
            var fg = Native.GetForegroundWindow();
            if (fg == Handle) return;
            _prevFg = fg;
            // a neutral synthetic key makes us the last input source → allowed to take the foreground
            Native.keybd_event(0xE8, 0, 0, UIntPtr.Zero);
            Native.keybd_event(0xE8, 0, 2, UIntPtr.Zero);
            Native.ForceForeground(Handle);
        }

        void GiveBackFocus(bool restore)
        {
            if (restore && _prevFg != IntPtr.Zero && Native.GetForegroundWindow() == Handle) Native.SetForegroundWindow(_prevFg);
            _prevFg = IntPtr.Zero;
        }

        void OnDeactivated()
        {
            if (_ek != EK.None) CommitEdit(false);
            if (_recording) CancelRecord(false);
            if (_kbdOpen && _state == St.Expanded) { _prevFg = IntPtr.Zero; Collapse(false); }
        }

        // ───────────────────────────── system ─────────────────────────────

        void CreateTray()
        {
            _tray = new NotifyIcon { Text = "Shade", Icon = MakeIcon(), Visible = true };
            var m = new ContextMenu();
            m.Popup += (s, e) =>
            {
                m.MenuItems.Clear();
                m.MenuItems.Add(L("Open", "Открыть") + "\t" + _cfg.OpenKeyText(), (a, b) => OpenPinned(_page));
                m.MenuItems.Add(L("Settings", "Настройки"), (a, b) => OpenPinned(PSettings));
                m.MenuItems.Add(_cfg.HideBar ? L("Show the bar", "Показать шторку") : L("Hide the bar", "Скрыть шторку"), (a, b) => SetHideBar(!_cfg.HideBar));
                if (_rec != null) m.MenuItems.Add(L("Stop recording", "Остановить запись"), (a, b) => StopRecording());
                if (_upd.State == Updater.St.Available) m.MenuItems.Add(L("Update to ", "Обновить до ") + Updater.Text(_upd.Latest), (a, b) => UpdateAction());
                m.MenuItems.Add(L("Screenshots folder", "Папка со снимками"), (a, b) => OpenFolder());
                m.MenuItems.Add(L("Recordings folder", "Папка с видео"), (a, b) => OpenVideoFolder());
                m.MenuItems.Add(L("Reset size", "Сбросить размер"), (a, b) => { _cfg.Scale = 1.0; _cfg.PanelW = 740; _cfg.PanelH = 400; _cfg.Save(); Relayout(); Render(); });
                m.MenuItems.Add("-");
                m.MenuItems.Add(L("Quit", "Выход"), (a, b) => Quit());
            };
            m.MenuItems.Add("…");
            _tray.ContextMenu = m;
            _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) OpenPinned(_page); };
        }

        static Icon MakeIcon()
        {
            using (var b = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Gfx.Fill(g, new RectangleF(1, 5, 30, 22), 7, Color.FromArgb(255, 44, 44, 48));
                    Gfx.Fill(g, new RectangleF(9, 22, 14, 3), 1.5f, Color.White);
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }

        void Quit()
        {
            _quitting = true;
            if (_ek != EK.None) CommitEdit(false);
            SaveNotes();
            if (_rec != null) { _rec.Stop(); _rec.Wait(20000); }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            Close();
        }

        void OnDisplayChanged(object s, EventArgs e)
        {
            if (IsHandleCreated) BeginInvoke(new Action(() => { Relayout(); Render(); }));
        }

        void OnPrefChanged(object s, UserPreferenceChangedEventArgs e)
        {
            if (!IsHandleCreated) return;
            BeginInvoke(new Action(() =>
            {
                Theme.Refresh();
                T = Theme.Current;
                Animator.Speed = Native.ReducedMotion() ? 0.35f : 1f;
                Render();
            }));
        }

        protected override void OnDpiChange() { Relayout(); Render(); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
            SaveNotes();
            if (_rec != null) { _rec.Stop(); _rec.Wait(20000); }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.UserPreferenceChanged -= OnPrefChanged;
            Native.UnregisterHotKey(Handle, 1);
            Native.UnregisterHotKey(Handle, 2);
            Native.UnregisterHotKey(Handle, 3);
            _hook?.Dispose();
            if (_hiRes) Native.timeEndPeriod(1);
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            base.OnFormClosed(e);
        }
    }
}
