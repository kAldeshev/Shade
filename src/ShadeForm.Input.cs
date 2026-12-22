using System;
using System.Drawing;
using System.Windows.Forms;

namespace Shade
{
    sealed partial class ShadeForm
    {
        enum EK { None, Label, Value, NoteIn, NoteItem, Timer, Num }

        // editing
        EK _ek;
        int _ei = -1;
        TextEditor _edL, _edV;
        readonly TextEditor _nin = new TextEditor("", false, 1000);   // new note
        TextEditor _ned;                                              // note being edited
        string _neId;
        readonly TextEditor _tin = new TextEditor("", false, 160);
        bool _newItem, _blinkOn = true;
        long _caretT;

        // keyboard
        bool _kbd, _kbdOpen, _swallowChar;
        readonly int[] _ksel = new int[NPages];
        /// <summary>Keyboard is on the section list: ↑↓ choose a section, → or Enter open it; ← inside a section comes back.</summary>
        bool _side;

        // scrolling
        readonly float[] _scrollT = new float[NPages], _contentH = new float[NPages], _viewH = new float[NPages];

        // slider / bar drag / note drag
        string _slideKey;          // "scale", "pw" or "ph" while a settings slider is dragged
        double _sliderVal;
        bool _sliding => _slideKey != null;
        bool _maybeDrag, _dragging, _pillSprung;
        Point _downPt;
        int _dEdge; string _dMon; double _dPos; float _dD = 1;
        PointF _clickLocal;
        string _ndrag;            // id of the note being dragged
        float _ndragY, _ndragOff;  // content y of its top; grab offset
        int _ndragIndex;
        Point _pressPt;

        // hotkey
        bool _recording, _recOther, _hotkeyOk = true, _openOk = true, _waterOk = true, _autoStart;
        int _recWhat;   // which shortcut is being recorded: 0 — screenshot, 1 — open the bar, 2 — water card, 10 + page — a section's letter
        char _recBad;   // a letter just refused for a section (it belongs to an action)

        string RecRowId() => _recWhat == 0 ? "row:hotkey" : _recWhat == 1 ? "row:openkey" : _recWhat == 2 ? "row:waterkey" : "row:pk:" + (_recWhat - 10);

        // ───────────────────────────── mouse ─────────────────────────────

        Point ScreenPt(MouseEventArgs e) => new Point(e.X + WinRect.X, e.Y + WinRect.Y);
        PointF ToLocal(Point screen) => new PointF((screen.X - _panel.X) / S, (screen.Y - _panel.Y) / S);

        Hit HitAt(Point screen)
        {
            var lp = ToLocal(screen);
            for (int i = _hits.Count - 1; i >= 0; i--)
                if (_hits[i].R.Contains(lp)) return _hits[i];
            return null;
        }

        void SetHover(string id)
        {
            if (id == _hover) return;
            if (_hover != null) _a.To("hov:" + _hover, 0, 0.22f);
            _hover = id;
            if (id != null) _a.To("hov:" + id, 1, 0.14f);
            Kick();
        }

        Point _lastMove;

        float NoteContentY(Point screen) => ToLocal(screen).Y - NListTop + _a["scroll:" + PNote];

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var c = Cursor.Position;
            if (_maybeDrag && (MouseButtons & MouseButtons.Left) != 0)
                if (Math.Abs(c.X - _downPt.X) + Math.Abs(c.Y - _downPt.Y) > 6 * _d) StartDrag();
            if (_dragging) { DragTo(c); return; }
            if (_sliding) { UpdateSlider(ToLocal(c).X); return; }
            if (_ndrag != null) { _ndragY = NoteContentY(c) - _ndragOff; Render(); return; }
            if (_press != null && _press.StartsWith("ni:") && (MouseButtons & MouseButtons.Left) != 0
                && Math.Abs(c.Y - _pressPt.Y) > 6 * S && !(_ek == EK.NoteItem && "ni:" + _neId == _press))
            {
                StartNoteDrag(_press.Substring(3), c);
                return;
            }
            if (_state == St.Collapsed) { if (!_suppressed && !_cfg.HideBar) BeginHint(); return; }
            if (_state != St.Expanded) return;
            if (c != _lastMove) { _lastMove = c; if (_kbd && _ek == EK.None) { _kbd = false; Kick(); } }
            SetHover(HitAt(ScreenPt(e))?.Id);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_state == St.Expanded) SetHover(null);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var sp = Cursor.Position;
            bool onEdge = _zone.Contains(sp) && !_panel.Contains(sp);
            if (_state != St.Expanded || onEdge)
            {
                // press on the bar (or on the edge strip next to the open panel) → maybe drag
                if (e.Button == MouseButtons.Left) { _maybeDrag = true; _downPt = sp; }
                return;
            }
            var h = HitAt(ScreenPt(e));
            if ((_ek == EK.Label || _ek == EK.Value) && (h == null || !IsOwnRow(h.Id, _ei))) CommitEdit(true);
            if (_ek == EK.NoteIn && (h == null || h.Id != "nin")) CommitEdit(true);
            if (_ek == EK.NoteItem && (h == null || h.Id != "ni:" + _neId)) CommitEdit(true);
            if (_ek == EK.Timer && (h == null || (h.Id != "tin" && h.Id != "tgo"))) CommitEdit(true);
            if (_ek == EK.Num && (h == null || h.Id != _numId + "=")) CommitEdit(true);
            if (_recording && (h == null || h.Id != RecRowId())) CancelRecord(true);
            if (h != null && h.Id.StartsWith("slider:"))
            {
                _slideKey = h.Id.Substring(7);
                UpdateSlider(ToLocal(sp).X);
                return;
            }
            _press = h?.Id;
            _pressPt = sp;
            if (_press != null) { _a.To("prs:" + _press, 1, 0.1f); Kick(); }
        }

        static bool IsOwnRow(string id, int i) =>
            id == "fld:" + i || id == "lbl:" + i || id == "val:" + i || id == "save:" + i || id == "del:" + i;

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging) { EndDrag(); return; }
            if (_maybeDrag) { _maybeDrag = false; if (e.Button == MouseButtons.Left && _state != St.Expanded) Expand(); return; }
            if (_sliding) { string k = _slideKey; _slideKey = null; ApplySlider(k, _sliderVal); return; }
            if (_ndrag != null) { EndNoteDrag(); return; }
            if (_press == null) return;
            string id = _press;
            _press = null;
            _a.To("prs:" + id, 0, 0.25f);
            var h = HitAt(ScreenPt(e));
            _clickLocal = ToLocal(Cursor.Position);
            if (h != null && h.Id == id && e.Button == MouseButtons.Left) { _side = false; h.Click?.Invoke(); }
            Kick();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_state != St.Expanded) return;
            ScrollBy(_page, -e.Delta / 120f * 56);
        }

        void ScrollBy(int page, float dy)
        {
            float max = Math.Max(0, _contentH[page] - _viewH[page]);
            _scrollT[page] = Gfx.Clamp(_scrollT[page] + dy, 0, max);
            _a.To("scroll:" + page, _scrollT[page], 0.22f, 1, 0, 0.3f);
            Kick();
        }

        /// <summary>y0..y1 in content coordinates.</summary>
        void EnsureVisible(int page, float y0, float y1)
        {
            float v = _viewH[page], t = _scrollT[page];
            if (v <= 0) return;
            if (y0 < t) t = y0 - 4;
            else if (y1 > t + v) t = y1 - v + 4;
            ScrollBy(page, t - _scrollT[page]);
        }

        // ── note drag (reorder) ──

        void StartNoteDrag(string id, Point c)
        {
            if (!_nLastY.TryGetValue(id, out float y)) return;
            if (_ek != EK.None) CommitEdit(false);
            _a.To("prs:" + _press, 0, 0.2f);
            _press = null;
            _ndrag = id;
            _ndragY = y + _a["nyo:" + id];
            _ndragOff = NoteContentY(c) - _ndragY;
            _ndragIndex = _notes.FindIndex(n => n.Id == id);
            Cursor = Cursors.SizeNS;
            Kick();
        }

        void EndNoteDrag()
        {
            string id = _ndrag;
            _ndrag = null;
            Cursor = Cursors.Default;
            int from = _notes.FindIndex(n => n.Id == id);
            if (from >= 0)
            {
                var n = _notes[from];
                _notes.RemoveAt(from);
                int to = Math.Max(0, Math.Min(_notes.Count, _ndragIndex));
                _notes.Insert(to, n);
                _ksel[PNote] = to;
                _nLastY[id] = _ndragY;   // glide from where it was dropped (see DrawNoteItem)
                _a.Set("nyo:" + id, 0);
                SaveNotes();
            }
            Kick();
        }

        // ── slider ──

        // keys: scale, pw / ph (panel width / height), blen / bth (collapsed bar length / thickness)
        double SliderMin(string k)
        {
            switch (k) { case "scale": return Settings.MinScale; case "pw": return Settings.MinPW; case "ph": return Settings.MinPH; case "blen": return Settings.MinBL; default: return Settings.MinBT; }
        }
        double SliderMax(string k)
        {
            switch (k) { case "scale": return Settings.MaxScale; case "pw": return Settings.MaxPW; case "ph": return Settings.MaxPH; case "blen": return Settings.MaxBL; default: return Settings.MaxBT; }
        }
        double SliderStep(string k)
        {
            switch (k) { case "scale": return 0.05; case "blen": return 2; case "bth": return 1; default: return 10; }
        }
        double SliderDefault(string k)
        {
            switch (k) { case "scale": return 1.0; case "pw": return 740; case "ph": return 400; case "blen": return 72; default: return 5; }
        }
        double SliderValue(string k)
        {
            if (_slideKey == k) return _sliderVal;
            switch (k) { case "scale": return _cfg.Scale; case "pw": return _cfg.PanelW; case "ph": return _cfg.PanelH; case "blen": return _cfg.BarLen; default: return _cfg.BarThick; }
        }
        string SliderText(string k, double v) => k == "scale" ? (int)Math.Round(v * 100) + "%" : ((int)Math.Round(v)).ToString();

        void UpdateSlider(float lx)
        {
            if (!_tracks.TryGetValue(_slideKey, out var track)) return;
            float t = Gfx.Clamp01((lx - track.X) / track.Width);
            double min = SliderMin(_slideKey), max = SliderMax(_slideKey), step = SliderStep(_slideKey);
            _sliderVal = Math.Max(min, Math.Min(max, Math.Round((min + t * (max - min)) / step) * step));
            Render();
        }

        /// <summary>Applied on release: the panel changes size under the cursor only once.</summary>
        void ApplySlider(string k, double v)
        {
            v = Math.Max(SliderMin(k), Math.Min(SliderMax(k), v));
            if (k == "scale") _cfg.Scale = v;
            else if (k == "pw") _cfg.PanelW = (int)Math.Round(v);
            else if (k == "ph") _cfg.PanelH = (int)Math.Round(v);
            else if (k == "blen") _cfg.BarLen = (int)Math.Round(v);
            else _cfg.BarThick = (int)Math.Round(v);
            _cfg.Save();
            Relayout();
            _graceUntil = Now + 2000;
            Kick();
        }

        // ── drag the bar along / between edges ──

        RectangleF SpringRect() => new RectangleF(_a["rx"], _a["ry"], _a["rw"], _a["rh"]);

        void SpringRectTo(RectangleF r, float resp)
        {
            _a.To("rx", r.X, resp, 1, 0, 0.3f); _a.To("ry", r.Y, resp, 1, 0, 0.3f);
            _a.To("rw", r.Width, resp, 1, 0, 0.3f); _a.To("rh", r.Height, resp, 1, 0, 0.3f);
        }

        void SpringRectSet(RectangleF r)
        {
            _a.Set("rx", r.X); _a.Set("ry", r.Y); _a.Set("rw", r.Width); _a.Set("rh", r.Height);
        }

        void StartDrag()
        {
            _maybeDrag = false;
            if (_state == St.Expanded) Collapse();
            _a.Set("p", 0);
            _dragging = true;
            _state = St.Collapsed;
            _poll.Stop();
            SpringRectSet(PillRect(Gfx.Clamp01(_a["hint"]), 0));
            _dD = _d;
            Cursor = Cursors.SizeAll;
            DragTo(Cursor.Position);
        }

        void DragTo(Point c)
        {
            var mon = Screen.FromPoint(c);
            var wa = mon.WorkingArea;
            float d = Native.ScaleOf(mon.Bounds);
            int dt = c.Y - wa.Top, db = wa.Bottom - 1 - c.Y, dl = c.X - wa.Left, dr = wa.Right - 1 - c.X;
            int edge = 0, best = dt;
            if (db < best) { best = db; edge = 1; }
            if (dl < best) { best = dl; edge = 2; }
            if (dr < best) edge = 3;
            float half = 130 * d;
            float along = edge < 2 ? Gfx.Clamp(c.X, wa.Left + half, wa.Right - half) : Gfx.Clamp(c.Y, wa.Top + half, wa.Bottom - half);
            _dEdge = edge; _dMon = mon.DeviceName; _dD = d;
            _dPos = edge < 2 ? (along - wa.Left) / (double)wa.Width : (along - wa.Top) / (double)wa.Height;
            SpringRectTo(PillFor(edge, wa, along, d, 1, 0), 0.12f);
            Kick();
        }

        void EndDrag()
        {
            _dragging = false;
            Cursor = Cursors.Default;
            _cfg.Edge = _dEdge; _cfg.Monitor = _dMon; _cfg.Pos = Math.Max(0, Math.Min(1, _dPos));
            _cfg.Save();
            Relayout();
            _pillSprung = true;
            _a.Set("hint", 0);
            SpringRectTo(PillRect(0, 0), 0.3f);
            _state = St.Collapsed;
            Kick();
        }

        // ───────────────────────────── keyboard ─────────────────────────────

        protected override bool ProcessDialogKey(Keys keyData) => false;
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => false;

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case Native.WM_HOTKEY:
                    if (m.WParam.ToInt32() == 1) OnHotkey();
                    else if (m.WParam.ToInt32() == 2) ToggleByKeyboard();
                    else if (m.WParam.ToInt32() == 3) ShowWaterCard(true);
                    return;
                case Native.WM_KEYDOWN:
                case Native.WM_SYSKEYDOWN:
                {
                    _swallowChar = false;
                    int vk = m.WParam.ToInt32();
                    if (_recording) { RecordKeyDown(vk); return; }
                    if (HandleKey(vk)) { if (_ek == EK.None || _justStartedEdit) _swallowChar = true; _justStartedEdit = false; return; }
                    if (m.Msg == Native.WM_SYSKEYDOWN) return; // no Alt+F4 / system menu on the shade
                    break;
                }
                case Native.WM_KEYUP:
                case Native.WM_SYSKEYUP:
                    if (_recording) { RecordKeyUp(m.WParam.ToInt32(), m.LParam); return; }
                    if (m.Msg == Native.WM_SYSKEYUP) return;
                    break;
                case Native.WM_SYSCHAR:
                    return;
                case Native.WM_CHAR:
                {
                    char ch = (char)m.WParam.ToInt32();
                    if (_swallowChar) { _swallowChar = false; return; }
                    if (_ek != EK.None)
                    {
                        if (_ek == EK.Num ? char.IsDigit(ch) && (_numEd.Text.Length < 5 || _numEd.SelAll) : ch >= ' ' && ch != (char)127) { Cur().Insert(ch.ToString()); OnEdited(); }
                        return;
                    }
                    if (_state == St.Expanded && _page == PTimers && char.IsDigit(ch))
                    {
                        BeginTimerInput();
                        _tin.Text = ""; _tin.Caret = 0;
                        _tin.Insert(ch.ToString()); OnEdited();
                        return;
                    }
                    break;
                }
            }
            base.WndProc(ref m);
        }

        bool _justStartedEdit;

        TextEditor Cur()
        {
            switch (_ek)
            {
                case EK.Label: return _edL;
                case EK.Value: return _edV;
                case EK.NoteIn: return _nin;
                case EK.NoteItem: return _ned;
                case EK.Num: return _numEd;
                default: return _tin;
            }
        }

        /// <returns>true if the key was consumed</returns>
        bool HandleKey(int vk)
        {
            bool ctrl = Native.GetKeyState(0x11) < 0, shift = Native.GetKeyState(0x10) < 0, alt = Native.GetKeyState(0x12) < 0;
            if (_ek != EK.None)
            {
                var ed = Cur();
                switch (ed.Key(vk, ctrl, shift, _ek == EK.NoteIn || _ek == EK.NoteItem ? F.Body : F.Value))
                {
                    case TextEditor.R.Handled: OnEdited(); return true;
                    case TextEditor.R.Commit:
                        if (_ek == EK.Timer) { EndEdit(false); StartFromInput(); }
                        else if (_ek == EK.NoteIn) AddNoteFromInput();
                        else CommitEdit(!_kbdOpen && _ek != EK.Num);   // a typed number keeps the panel in hand
                        return true;
                    case TextEditor.R.Cancel: CancelEdit(); return true;
                    case TextEditor.R.Tab:
                        if (_ek == EK.Label) SwitchField(EK.Value);
                        else if (_ek == EK.Value) SwitchField(EK.Label);
                        return true;
                }
                if (_ek == EK.NoteIn && vk == 0x28 && _notes.Count > 0) { CommitEdit(false); _ksel[PNote] = 0; _kbd = true; Kick(); return true; }
                return false; // printable keys arrive as WM_CHAR
            }
            if (_state != St.Expanded) return false;
            _kbd = true;
            if (vk == 0x1B) { if (_page == PSettings && _setSub != 0) OpenSub(0); else Collapse(); return true; }
            if (!ctrl && !alt && vk >= 'A' && vk <= 'Z')
            {
                int pi = _cfg.PageKeys.IndexOf((char)vk);
                if (pi >= 0) { _side = false; GoPage(pi); return true; }
            }
            if (_side && !ctrl && !alt)
            {
                if (vk == 0x26 || vk == 0x28)
                {
                    int to = Math.Max(0, Math.Min(NPages - 1, _page + (vk == 0x26 ? -1 : 1)));
                    if (to != _page) GoPage(to);
                    Kick();
                    return true;
                }
                if (vk == 0x27 || vk == 0x0D) { EnterPage(); return true; }
                if (vk == 0x25) return true;
                _side = false;   // any other key acts inside the section
            }
            if (vk == 0x25 && !ctrl && !alt && LeftLeavesPage()) { _side = true; Kick(); return true; }
            int digit = vk >= 0x30 && vk <= 0x39 ? vk - 0x30 : vk >= 0x60 && vk <= 0x69 ? vk - 0x60 : -1;
            int di = digit < 0 ? -1 : digit == 0 ? 9 : digit - 1;
            int sel = _ksel[_page];

            switch (_page)
            {
                case PShots:
                {
                    int n = _store.Items.Count;
                    if (di >= 0 && di < n) { _ksel[PShots] = di; CopyShot(di); return true; }
                    if (Nav(vk, n, 3)) { GridVisible(PShots, 3); return true; }
                    if (sel < 0 || sel >= n) break;
                    if (vk == 0x0D || (ctrl && vk == 'C')) { CopyShot(sel); return true; }
                    if (vk == 'P') { PinShot(sel); return true; }
                    if (vk == 0x71) { AnnotateShot(sel); return true; }   // F2
                    if (vk == 'X') { ExtractShotText(sel); return true; }
                    if (vk == 0x2E) { _store.Remove(sel); _ksel[PShots] = Math.Min(sel, _store.Items.Count - 1); Kick(); return true; }
                    break;
                }
                case PRec:
                {
                    int n = _videos.Items.Count;
                    if (vk == 'A' && _rec == null) { StartRecording(false); return true; }
                    if (vk == 'S' && _rec == null) { StartRecording(true); return true; }
                    if (digit == 1 && _rec == null) { ToggleRecSys(); return true; }
                    if (digit == 2 && _rec == null) { ToggleRecMic(); return true; }
                    if (_rec != null && (vk == 0x0D || vk == 0x20)) { StopRecording(); return true; }
                    if (Nav(vk, n, 3)) { GridVisible(PRec, 3); return true; }
                    if (vk == 0x0D && sel >= 0 && sel < n) { OpenVideo(sel); return true; }
                    break;
                }
                case POften:
                {
                    int n = _cfg.Items.Count;
                    if (di >= 0 && di < n && digit != 0) { _ksel[POften] = di; ClickField(di); return true; }
                    if (vk == 'A' || vk == 0x2D || vk == 0xBB || vk == 0x6B) { AddItem(); _justStartedEdit = true; return true; }
                    if (Nav(vk, n, 1)) { EnsureVisible(POften, _ksel[POften] * 64, _ksel[POften] * 64 + 60); return true; }
                    if (sel < 0 || sel >= n) break;
                    if (vk == 0x0D || (ctrl && vk == 'C')) { ClickField(sel); return true; }
                    if (vk == 0x71) { BeginFieldEdit(sel, EK.Value); _justStartedEdit = true; return true; }   // F2
                    if (vk == 0x2E) { DeleteItem(sel); return true; }
                    break;
                }
                case PNote:
                {
                    int n = _notes.Count;
                    if (alt && (vk == 0x26 || vk == 0x28) && sel >= 0 && sel < n)
                    {
                        int to = sel + (vk == 0x26 ? -1 : 1);
                        if (to >= 0 && to < n) { MoveNote(sel, to); _ksel[PNote] = to; NoteEnsureVisible(to); }
                        return true;
                    }
                    if (vk == 0x26 || vk == 0x28)
                    {
                        if (vk == 0x26 && sel <= 0) { _ksel[PNote] = -2; Kick(); return true; }   // up to the input
                        _ksel[PNote] = vk == 0x28 ? Math.Min(n - 1, Math.Max(0, sel + 1)) : sel - 1;
                        if (n == 0) _ksel[PNote] = -2;
                        NoteEnsureVisible(_ksel[PNote]);
                        Kick();
                        return true;
                    }
                    if (vk == 0x0D)
                    {
                        if (sel >= 0 && sel < n) BeginNoteEdit(_notes[sel].Id); else BeginNoteInput();
                        _justStartedEdit = true;
                        return true;
                    }
                    if (sel < 0 || sel >= n) break;
                    if (vk == 0x71) { BeginNoteEdit(_notes[sel].Id); _justStartedEdit = true; return true; }   // F2
                    if (vk == 0x2E || vk == 0xBD || vk == 0x6D) { DeleteNote(_notes[sel].Id); return true; }
                    if (vk == 'Y') { CreateNoteReminder(_notes[sel].Id); return true; }
                    if (ctrl && vk == 'C') { if (Clip.Text(_notes[sel].Text)) Flash("ni:" + _notes[sel].Id); return true; }
                    break;
                }
                case PTimers:
                    if (TimerKey(vk)) return true;
                    if (di >= 0) return false; // digits start typing via WM_CHAR
                    break;
                case PPomo:
                    if (vk == 0x20 || vk == 0x0D) { PomoToggle(); return true; }
                    if (vk == 'S') { PomoSkip(); return true; }
                    if (vk == 0x2E || vk == 0x08) { PomoReset(); return true; }
                    break;
                case PWater:
                    if (vk == 0x0D || digit == 2) { AddWater(_cfg.WaterGlass); return true; }
                    if (digit == 1) { AddWater((int)Math.Round(_cfg.WaterGlass / 2.0)); return true; }
                    if (vk == 0x2E || vk == 0x08) { UndoLastWater(); return true; }
                    break;
                case PColors:
                {
                    int n = _cfg.Colors.Count;
                    if (vk == 'P') { StartColorPick(); return true; }
                    if (Nav(vk, n, 4)) { GridVisible(PColors, 4); return true; }
                    if (vk == 0x0D) { if (sel >= 0 && sel < n) CopyColor(sel); else StartColorPick(); return true; }
                    if (vk == 0x2E && sel >= 0 && sel < n) { _cfg.Colors.RemoveAt(sel); _cfg.Save(); _ksel[PColors] = Math.Min(sel, _cfg.Colors.Count - 1); Kick(); return true; }
                    break;
                }
                case PSettings:
                    if (vk == 0x26 || vk == 0x28) { ScrollBy(PSettings, vk == 0x26 ? -52 : 52); return true; }
                    if ((vk == 0x08 || vk == 0x25) && _setSub != 0) { OpenSub(0); return true; }   // Backspace / ← — back
                    break;
            }
            Kick();
            return false;
        }

        /// <summary>→ or Enter on the section list: the keyboard moves into the section, onto its first item.</summary>
        void EnterPage()
        {
            _side = false;
            int s = _ksel[_page];
            switch (_page)
            {
                case PShots: if (s < 0 && _store.Items.Count > 0) _ksel[PShots] = 0; GridVisible(PShots, 3); break;
                case PRec: if (s < 0 && _videos.Items.Count > 0) _ksel[PRec] = 0; GridVisible(PRec, 3); break;
                case POften: if (s < 0 && _cfg.Items.Count > 0) _ksel[POften] = 0; break;
                case PNote: if (s == -1) _ksel[PNote] = -2; break;
                case PTimers: if (s < 0) _ksel[PTimers] = TIn; break;
                case PColors: if (s < 0 && _cfg.Colors.Count > 0) _ksel[PColors] = 0; GridVisible(PColors, 4); break;
            }
            Kick();
        }

        /// <summary>← goes back to the section list unless it still moves inside the section (a grid row, a row of buttons).</summary>
        bool LeftLeavesPage()
        {
            int s = _ksel[_page];
            switch (_page)
            {
                case PShots: case PRec: return s < 0 || s % 3 == 0;
                case PColors: return s < 0 || s % 4 == 0;
                case PTimers: return s < 0 || s == TIn || s == TPre || s == TSnd || s >= TList;
                case PSettings: return _setSub == 0;   // in a sub-page ← goes up a level first
                default: return true;
            }
        }

        /// <summary>Scrolls a grid page so the selected cell's row is in view.</summary>
        void GridVisible(int page, int cols)
        {
            int s = _ksel[page];
            if (s < 0) return;
            float y = (s / cols) * _rowH[page];
            EnsureVisible(page, y, y + _rowH[page] + 2);
        }

        void NoteEnsureVisible(int i)
        {
            if (i < 0 || i >= _notes.Count) return;
            if (_nLastY.TryGetValue(_notes[i].Id, out float y))
                EnsureVisible(PNote, y, y + (_nH.TryGetValue(_notes[i].Id, out float h) ? h : 40));
        }

        /// <summary>
        /// Timers page: input → presets row → sounds row → list. Left/Right move inside a row,
        /// Up/Down between rows, Enter activates, Delete cancels a timer.
        /// </summary>
        bool TimerKey(int vk)
        {
            int n = _cfg.Timers.Count, s = _ksel[PTimers];
            bool inPre = s >= TPre && s < TSnd, inSnd = s >= TSnd && s < TList, inList = s >= TList;
            switch (vk)
            {
                case 0x27: // right
                    if (s < 0) s = TPre;
                    else if (inPre) s = Math.Min(TSnd - 1, s + 1);
                    else if (inSnd) s = Math.Min(TList - 1, s + 1);
                    else return false;
                    break;
                case 0x25: // left
                    if (s < 0) s = TPre;
                    else if (inPre) s = Math.Max(TPre, s - 1);
                    else if (inSnd) s = Math.Max(TSnd, s - 1);
                    else return false;
                    break;
                case 0x28: // down
                    if (s < 0 || s == TIn) s = TPre;
                    else if (inPre) s = TSnd + Math.Min(Sounds.Count - 1, s - TPre);
                    else if (inSnd) { if (n == 0) return true; s = TList; }
                    else s = Math.Min(TList + n - 1, s + 1);
                    break;
                case 0x26: // up
                    if (s < 0 || s == TIn) s = TIn;
                    else if (inPre) s = TIn;
                    else if (inSnd) s = TPre + Math.Min(Presets.Length - 1, s - TSnd);
                    else if (s == TList) s = TSnd + _cfg.TimerSound;
                    else s--;
                    break;
                case 0x0D: case 0x20:
                    if (s < 0 || s == TIn) { BeginTimerInput(); _justStartedEdit = true; return true; }
                    if (inPre) { AddTimer(TimeSpan.FromMinutes(Presets[s - TPre]), null); return true; }
                    if (inSnd) { SetTimerSound(s - TSnd); return true; }
                    if (inList && s - TList < n && _cfg.Timers[s - TList].NoteId != null) { GoToNote(_cfg.Timers[s - TList].NoteId); return true; }
                    return true;
                case 0x2E:
                    if (inList && s - TList < n) { CancelTimer(s - TList); _ksel[PTimers] = n - 1 > 0 ? Math.Min(s, TList + n - 2) : TSnd + _cfg.TimerSound; Kick(); }
                    return true;
                default: return false;
            }
            _ksel[PTimers] = s;
            _kbd = true;
            if (s >= TList) EnsureVisible(PTimers, (s - TList) * 62, (s - TList) * 62 + 58);
            Kick();
            return true;
        }

        /// <summary>Arrow-key selection in a grid with the given number of columns.</summary>
        bool Nav(int vk, int n, int cols)
        {
            if (n == 0) return false;
            int s = _ksel[_page], d;
            switch (vk)
            {
                case 0x25: d = cols > 1 ? -1 : 0; break;
                case 0x27: d = cols > 1 ? 1 : 0; break;
                case 0x26: d = -cols; break;
                case 0x28: d = cols; break;
                default: return false;
            }
            if (d == 0) return false;
            s = s < 0 ? 0 : Math.Max(0, Math.Min(n - 1, s + d));
            _ksel[_page] = s;
            _kbd = true;
            Kick();
            return true;
        }

        // ───────────────────────────── editing ─────────────────────────────

        void EnsureFocus()
        {
            if (Native.GetForegroundWindow() != Handle) TakeFocus();
        }

        void Touch()
        {
            _caretT = Now;
            _blinkOn = true;
            Render();
        }

        void OnEdited() => Touch();

        void BeginFieldEdit(int i, EK part)
        {
            if (i < 0 || i >= _cfg.Items.Count) return;
            if (_ek != EK.None && !((_ek == EK.Label || _ek == EK.Value) && _ei == i)) CommitEdit(false);
            if (_recording) CancelRecord(false);
            var it = _cfg.Items[i];
            if (!((_ek == EK.Label || _ek == EK.Value) && _ei == i))
            {
                _edL = new TextEditor(_cfg.LabelOf(it), false, 60);
                _edV = new TextEditor(it.Value, false, 300);
            }
            _ei = i;
            _ek = part;
            _ksel[POften] = i;
            EnsureFocus();
            EnsureVisible(POften, i * 64, i * 64 + 60);
            Touch();
        }

        void SwitchField(EK part)
        {
            if (_ek != EK.Label && _ek != EK.Value) return;
            _ek = part;
            Touch();
        }

        void BeginNoteInput()
        {
            if (_ek == EK.NoteIn) return;
            if (_ek != EK.None) CommitEdit(false);
            _ek = EK.NoteIn;
            _nin.Caret = _nin.Text.Length;
            _ksel[PNote] = -2;
            EnsureFocus();
            Touch();
        }

        void BeginNoteEdit(string id)
        {
            var n = _notes.Find(x => x.Id == id);
            if (n == null) return;
            if (_ek != EK.None) CommitEdit(false);
            _ek = EK.NoteItem;
            _neId = id;
            _ned = new TextEditor(n.Text, false, 1000);
            _ksel[PNote] = _notes.IndexOf(n);
            EnsureFocus();
            Touch();
        }

        void PlaceNoteCaret(PointF local)
        {
            if (_ek != EK.NoteItem || _ned == null || _ned.LS.Count == 0) return;
            _ned.Layout(F.Body, NTextW);
            int li = (int)Math.Floor((local.Y - _nedOrigin.Y) / NLH);
            li = Math.Max(0, Math.Min(_ned.LS.Count - 1, li));
            _ned.SelAll = false;
            _ned.Caret = _ned.IndexAt(li, local.X - _nedOrigin.X, F.Body);
            Touch();
        }

        // a number typed straight into a − value + stepper
        readonly TextEditor _numEd = new TextEditor("", false, 5);
        string _numId;
        Action<int> _numSet;

        void BeginNumEdit(string id, int value, Action<int> set)
        {
            if (_ek == EK.Num && _numId == id) return;
            if (_ek != EK.None) CommitEdit(false);
            if (_recording) CancelRecord(false);
            _ek = EK.Num;
            _numId = id;
            _numSet = set;
            _numEd.Text = value.ToString();
            _numEd.Caret = _numEd.Text.Length;
            _numEd.SelAll = true;   // typing replaces the old number
            EnsureFocus();
            Touch();
        }

        void BeginTimerInput()
        {
            if (_ek == EK.Timer) return;
            if (_ek != EK.None) CommitEdit(false);
            _ek = EK.Timer;
            _tin.Caret = _tin.Text.Length;
            _ksel[PTimers] = TIn;
            EnsureFocus();
            Touch();
        }

        void CommitEdit(bool restoreFocus)
        {
            switch (_ek)
            {
                case EK.None: return;
                case EK.Label:
                case EK.Value:
                {
                    if (_ei >= 0 && _ei < _cfg.Items.Count)
                    {
                        var it = _cfg.Items[_ei];
                        string lbl = _edL.Text.Trim(), val = _edV.Text.Trim();
                        if (_newItem && lbl.Length == 0 && val.Length == 0) _cfg.Items.RemoveAt(_ei);
                        else
                        {
                            if (lbl.Length > 0 && lbl != _cfg.LabelOf(it)) it.Label = lbl;
                            else if (lbl.Length == 0 && !it.Label.StartsWith("@")) it.Label = "";
                            it.Value = val;
                        }
                        _cfg.Save();
                    }
                    break;
                }
                case EK.NoteItem: SaveNoteEdit(); break;
                case EK.NoteIn: break;   // the draft stays in the field
                case EK.Timer: break;    // text stays in the field; Enter / Start launches it
                case EK.Num:
                    if (int.TryParse(_numEd.Text.Trim(), out int nv)) _numSet?.Invoke(nv);
                    _numSet = null; _numId = null;
                    break;
            }
            EndEdit(restoreFocus);
        }

        void CancelEdit()
        {
            if ((_ek == EK.Label || _ek == EK.Value) && _newItem && _ei >= 0 && _ei < _cfg.Items.Count)
            {
                var it = _cfg.Items[_ei];
                if (it.Label.Length == 0 && it.Value.Length == 0) { _cfg.Items.RemoveAt(_ei); _cfg.Save(); }
            }
            EndEdit(!_kbdOpen && _ek != EK.Num);
        }

        void EndEdit(bool restoreFocus)
        {
            _ek = EK.None;
            _newItem = false;
            _neId = null;
            _numId = null; _numSet = null;
            if (_edL != null) _edL.SelAll = false;
            if (restoreFocus && !_kbdOpen) GiveBackFocus(true);
            Kick();
        }

        // ───────────────────────────── hotkey recording ─────────────────────────────

        void StartRecord(int what)
        {
            if (_recording) return;
            if (_ek != EK.None) CommitEdit(false);
            _recording = true;
            _recWhat = what;
            _recBad = '\0';
            _recOther = false;
            // while recording, none of Shade's own shortcuts may fire
            Native.UnregisterHotKey(Handle, 1);
            Native.UnregisterHotKey(Handle, 2);
            Native.UnregisterHotKey(Handle, 3);
            if (_hook != null) { _hook.CaptureEnabled = false; _hook.AltAltGrEnabled = false; _hook.ComboVk = 0; }
            EnsureFocus();
            Kick();
        }

        void CancelRecord(bool restore)
        {
            if (!_recording) return;
            _recording = false;
            ApplyHotkey();
            if (restore && !_kbdOpen) GiveBackFocus(true);
            Kick();
        }

        void FinishRecord(int mods, int vk)
        {
            if (_recWhat == 0) { _cfg.HotMods = mods; _cfg.HotVk = vk; }
            else if (_recWhat == 2) { _cfg.WaterMods = mods; _cfg.WaterVk = vk; }
            else { _cfg.OpenMods = mods; _cfg.OpenVk = vk; }
            _cfg.Save();
            _recording = false;
            ApplyHotkey();
            if (!_kbdOpen) GiveBackFocus(true);
            Kick();
        }

        /// <summary>A section gets a new letter; the section that had it takes the old one, so letters stay unique.</summary>
        void FinishPageKey(int page, char key)
        {
            var k = _cfg.PageKeys.ToCharArray();
            int other = Array.IndexOf(k, key);
            if (other >= 0 && other != page) k[other] = k[page];
            k[page] = key;
            _cfg.PageKeys = new string(k);
            _cfg.Save();
            _recording = false;
            ApplyHotkey();
            Kick();
        }

        static bool IsModifier(int vk) => vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0x5B || vk == 0x5C || (vk >= 0xA0 && vk <= 0xA5);

        void RecordKeyDown(int vk)
        {
            if (IsModifier(vk) || vk == 0xE8) return;
            _recOther = true;
            int mods = 0;
            if (Native.GetKeyState(0x11) < 0) mods |= 2;
            if (Native.GetKeyState(0x12) < 0) mods |= 1;
            if (Native.GetKeyState(0x10) < 0) mods |= 4;
            if (Native.GetKeyState(0x5B) < 0 || Native.GetKeyState(0x5C) < 0) mods |= 8;
            if (vk == 0x1B && mods == 0) { CancelRecord(true); return; }
            if (_recWhat == 2)
            {
                // AltGr counts as its own modifier (it arrives as Ctrl + Alt); Shade catches AltGr + key itself
                if (Native.GetKeyState(0xA5) < 0) mods = 16;
                if (mods == 0 && vk == 0x08) { FinishRecord(16, 0x56); return; }   // Backspace → AltGr + V
                if (mods == 0 && vk == 0x2E) { FinishRecord(16, 0); return; }      // Delete → no shortcut
                bool fkey = (vk >= 0x70 && vk <= 0x87) || vk == 0x13 || vk == 0x91;
                if (mods == 0 && !fkey) return;
                FinishRecord(mods, vk);
                return;
            }
            if (_recWhat >= 10)
            {
                int page = _recWhat - 10;
                if (mods != 0) return;
                if (vk == 0x08) { FinishPageKey(page, Settings.DefaultPageKeys[page]); return; }   // Backspace → default letter
                if (vk < 'A' || vk > 'Z') return;
                if (Settings.ActionKeys.IndexOf((char)vk) >= 0) { _recBad = (char)vk; Kick(); return; }
                FinishPageKey(page, (char)vk);
                return;
            }
            if (vk == 0x08 && mods == 0) { FinishRecord(0, 0); return; }   // Backspace → default (AltGr / Alt + AltGr)
            bool standalone = (vk >= 0x70 && vk <= 0x87) || vk == 0x2C || vk == 0x13 || vk == 0x91;
            if (mods == 0 && !standalone) return; // needs a modifier
            FinishRecord(mods, vk);
        }

        void RecordKeyUp(int vk, IntPtr lParam)
        {
            if (_recWhat >= 10 || _recWhat == 2) return;
            bool extended = ((lParam.ToInt64() >> 24) & 1) != 0;
            if (vk == 0x12 && extended && !_recOther) FinishRecord(0, 0);   // AltGr (or Alt + AltGr) alone → default
            else if (vk == 0x2C) FinishRecord(0, 0x2C);                      // PrtSc has no keydown
        }

        void ApplyHotkey()
        {
            Native.UnregisterHotKey(Handle, 1);
            Native.UnregisterHotKey(Handle, 2);
            Native.UnregisterHotKey(Handle, 3);
            if (_hook == null)
            {
                _hook = new KeyHook();
                _hook.Hold += () => StartAreaCapture();
                _hook.DoubleTap += () => CaptureFullNow();
                _hook.AltAltGr += ToggleByKeyboard;
                _hook.Combo += () => ShowWaterCard(true);
            }
            _hook.CaptureEnabled = _cfg.HotVk == 0;
            _hotkeyOk = _cfg.HotVk == 0
                ? _hook.Installed
                : Native.RegisterHotKey(Handle, 1, (uint)_cfg.HotMods | 0x4000, (uint)_cfg.HotVk);
            _hook.AltAltGrEnabled = _cfg.OpenVk == 0;
            _openOk = _cfg.OpenVk == 0
                ? _hook.Installed
                : Native.RegisterHotKey(Handle, 2, (uint)_cfg.OpenMods | 0x4000, (uint)_cfg.OpenVk);
            bool altGr = (_cfg.WaterMods & 16) != 0;
            _hook.ComboVk = _cfg.WaterVk != 0 && altGr ? _cfg.WaterVk : 0;
            _waterOk = _cfg.WaterVk == 0 || (altGr
                ? _hook.Installed
                : Native.RegisterHotKey(Handle, 3, (uint)(_cfg.WaterMods & 15) | 0x4000, (uint)_cfg.WaterVk));
        }
    }
}
