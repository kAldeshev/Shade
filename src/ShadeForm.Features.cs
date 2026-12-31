using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Shade
{
    sealed partial class ShadeForm
    {
        CaptureOverlay _overlay;
        ColorPicker _picker;
        long _overlayAt;
        Color? _pulseColor;

        // ───────────────────────────── feedback ─────────────────────────────

        void Flash(string id)
        {
            _a.To("cp:" + id, 1, 0.16f);
            After(1100, () => { _a.To("cp:" + id, 0, 0.35f); Kick(); });
            Kick();
        }

        void Pulse(Color? color = null)
        {
            _pulseColor = color;
            _a.To("pulse", 1, 0.12f);
            After(color.HasValue ? 700 : 260, () => { _a.To("pulse", 0, 0.5f); Kick(); });
            After(1600, () => { if (!_a.IsActive("pulse")) _pulseColor = null; });
            Kick();
        }

        // ───────────────────────────── screenshots ─────────────────────────────

        void OnHotkey()
        {
            if (_overlay != null)
            {
                // second press shortly after the first → whole screen
                if (!_overlay.Busy && Now - _overlayAt < 450) _overlay.CaptureFull();
                return;
            }
            StartAreaCapture();
        }

        void StartAreaCapture()
        {
            if (_overlay != null || _picker != null) return;
            if (_state != St.Collapsed) Collapse(false);
            var scr = Screen.FromPoint(Cursor.Position);
            var b = scr.Bounds;
            ScreenGrab grab;
            try { grab = new ScreenGrab(b); } catch { return; }
            string hint = _cfg.HotVk != 0
                ? L("Drag to select  ·  press again for full screen  ·  Esc to cancel", "Выделите область  ·  ещё раз — весь экран  ·  Esc — отмена")
                : TextOnRelease
                ? L("Drag to select  ·  on release: Shift — edit, Ctrl — copy text  ·  Esc to cancel", "Выделите область  ·  при отпускании: Shift — редактор, Ctrl — текст  ·  Esc — отмена")
                : L("Drag to select  ·  hold Shift on release to edit  ·  Esc to cancel", "Выделите область  ·  Shift при отпускании — редактор  ·  Esc — отмена");
            var ov = new CaptureOverlay(grab, b, Native.ScaleOf(b), hint) { TextOnCtrl = TextOnRelease };
            _overlay = ov;
            _overlayAt = Now;
            ov.Captured += (bmp, act) =>
            {
                if (act == CaptureAction.Edit) OpenAnnotator(bmp);
                else if (act == CaptureAction.Text) OnCapturedText(bmp, scr.WorkingArea, b);
                else OnCaptured(bmp, scr.WorkingArea, b);
            };
            ov.FormClosed += (s, e) => { if (_overlay == ov) _overlay = null; TrimSoon(); };
            ov.Show();
        }

        void CaptureFullNow()
        {
            if (_overlay != null) { _overlay.CaptureFull(); return; }
            var scr = Screen.FromPoint(Cursor.Position);
            var b = scr.Bounds;
            try
            {
                Bitmap bmp;
                using (var grab = new ScreenGrab(b)) bmp = grab.Crop(new Rectangle(0, 0, b.Width, b.Height));
                OnCaptured(bmp, scr.WorkingArea, b);
            }
            catch { }
        }

        void OnCaptured(Bitmap bmp, Rectangle wa, Rectangle mon)
        {
            Clip.Image(bmp, null);
            string path = null;
            if (_cfg.ShowResult)
            {
                Bitmap thumb = null;
                try { thumb = Gfx.CoverCrop(bmp, 224, 144); } catch { }
                float s = Native.ScaleOf(mon);
                var card = new CardToast(wa, s,
                    L("Screenshot copied", "Снимок скопирован"), bmp.Width + " × " + bmp.Height, L("Click to open", "Нажмите, чтобы открыть"),
                    thumb, null,
                    new[]
                    {
                        // same names and order as the buttons on a tile in Screenshots
                        new CardToast.Btn(L("Extract text", "Извлечь текст"), () => ExtractText(path, wa, s)),
                        new CardToast.Btn(L("Edit", "Править"), () => { if (path != null) AnnotateFile(path); }),
                        new CardToast.Btn(L("Pin", "Закрепить"), () => { if (path != null) PinFile(path); }),
                    },
                    () => { if (path != null) OpenPath(path); });
                card.Show();
            }
            else Pulse();

            _store.Add(bmp, shot =>
            {
                if (shot != null) path = shot.Path;
                Render();
                TrimSoon();
            });
        }

        // ───────────────────────────── text from screenshots ─────────────────────────────

        /// <summary>
        /// Ctrl on release → copy the text of the area instead of the picture. Built and tested, but off
        /// for now: text is read from saved screenshots instead ("Extract text" on the card, a tile or X).
        /// </summary>
        static readonly bool TextOnRelease = false;

        /// <summary>The screenshot whose text is being read; its tile says so.</summary>
        string _reading;

        /// <summary>X on a screenshot in Screenshots, or its "Extract text" button.</summary>
        void ExtractShotText(int i)
        {
            if (i >= 0 && i < _store.Items.Count) ExtractText(_store.Items[i].Path, _wa, _d);
        }

        /// <summary>
        /// "Extract text" of a saved screenshot (a tile, X, or the card after a capture): the text goes
        /// to the clipboard, a card shows how it starts.
        /// </summary>
        async void ExtractText(string path, Rectangle wa, float s)
        {
            if (path == null || _reading != null) return;
            Bitmap bmp;
            try
            {
                var bytes = File.ReadAllBytes(path);
                using (var ms = new MemoryStream(bytes))
                using (var img = Image.FromStream(ms))
                    bmp = new Bitmap(img);
            }
            catch
            {
                ShotUnread(path);
                return;
            }

            _reading = path; Kick();
            try { await ReadText(bmp, wa, s, true); }
            catch { }
            finally { _reading = null; Kick(); }
        }

        /// <summary>Ctrl on release (when <see cref="TextOnRelease"/>): the text of the area goes to the clipboard; the picture is not kept.</summary>
        void OnCapturedText(Bitmap bmp, Rectangle wa, Rectangle mon) => _ = ReadText(bmp, wa, Native.ScaleOf(mon), _cfg.ShowResult);

        /// <summary>Reads the text of <paramref name="bmp"/> (and disposes it), copies it and shows how it went.</summary>
        async Task ReadText(Bitmap bmp, Rectangle wa, float s, bool card)
        {
            Bitmap thumb = null;
            try { thumb = Gfx.CoverCrop(bmp, 224, 144); } catch { }
            Ocr.Result r;
            try { r = await Ocr.ReadAsync(bmp); }
            finally { bmp.Dispose(); }

            switch (r.Status)
            {
                case Ocr.Status.Ok:
                    if (!Clip.Text(r.Text))
                    {
                        new CardToast(wa, s, L("Couldn't copy the text", "Не удалось скопировать текст"),
                            L("The clipboard is busy, try again", "Буфер обмена занят, повторите"), null, thumb).Show();
                        break;
                    }
                    if (card)
                    {
                        // the start of the text, on one line; the card cuts it with an ellipsis
                        string preview = Regex.Replace(r.Text, @"\s+", " ");
                        if (preview.Length > 200) preview = preview.Substring(0, 200);
                        new CardToast(wa, s, L("Text copied", "Текст скопирован"), preview, null, thumb).Show();
                    }
                    else { thumb?.Dispose(); Pulse(); }
                    break;
                case Ocr.Status.Empty:
                    new CardToast(wa, s, L("No text found", "Текст не найден"),
                        L("Capture small text zoomed in", "Мелкий текст снимайте крупнее"), null, thumb).Show();
                    break;
                case Ocr.Status.NoLanguage:
                    thumb?.Dispose();
                    new CardToast(wa, s, L("Text recognition is unavailable", "Распознавание недоступно"),
                        L("Add a language in Windows Settings", "Добавьте язык в Параметрах Windows"), null, null, null,
                        new[] { new CardToast.Btn(L("Open Settings", "Открыть параметры"), () => OpenPath("ms-settings:regionlanguage")) }).Show();
                    break;
                default:
                    new CardToast(wa, s, L("Couldn't read the text", "Не удалось распознать текст"),
                        L("Try again", "Попробуйте ещё раз"), null, thumb).Show();
                    break;
            }
        }

        void CopyShot(int i)
        {
            if (i < 0 || i >= _store.Items.Count) return;
            try
            {
                var bytes = File.ReadAllBytes(_store.Items[i].Path);
                using (var ms = new MemoryStream(bytes))
                using (var img = new Bitmap(ms))
                    Clip.Image(img, bytes);
                Flash("shot:" + i);
            }
            catch { ShotUnread(_store.Items[i].Path); }
        }

        /// <summary>A screenshot leaves the list only if its file is gone; any other failure may pass.</summary>
        void ShotUnread(string path)
        {
            int i = _store.Items.FindIndex(x => x.Path == path);
            if (!File.Exists(path)) { if (i >= 0) { _store.Remove(i); Kick(); } return; }
            new CardToast(_wa, _d, L("Couldn't open the screenshot", "Не удалось открыть снимок"), L("Try again", "Попробуйте ещё раз")).Show();
        }

        void OpenShot(int i)
        {
            if (i >= 0 && i < _store.Items.Count) OpenPath(_store.Items[i].Path);
        }

        static void OpenPath(string p)
        {
            try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); } catch { }
        }

        void OpenFolder()
        {
            try { Directory.CreateDirectory(ShotStore.Dir); Process.Start("explorer.exe", "\"" + ShotStore.Dir + "\""); } catch { }
        }

        void PinShot(int i)
        {
            if (i >= 0 && i < _store.Items.Count) PinFile(_store.Items[i].Path);
        }

        void PinFile(string path)
        {
            Bitmap bmp;
            try { bmp = Gfx.LoadPArgb(path); } catch { return; }
            if (_state == St.Expanded) Collapse();
            var scr = Screen.FromPoint(Cursor.Position);
            new PinWindow(bmp, scr.WorkingArea, Native.ScaleOf(scr.Bounds), _cfg).Show();
        }

        void AnnotateShot(int i)
        {
            if (i >= 0 && i < _store.Items.Count) AnnotateFile(_store.Items[i].Path);
        }

        void AnnotateFile(string path)
        {
            Bitmap bmp;
            try { bmp = Gfx.Load24(path); } catch { return; }
            OpenAnnotator(bmp);
        }

        void OpenAnnotator(Bitmap bmp)
        {
            if (_state == St.Expanded) Collapse(false);
            var an = new Annotator(bmp, _cfg);
            an.Done += result =>
            {
                Pulse();
                _store.Add(result, s => { Render(); TrimSoon(); });
            };
            an.Show();
        }

        // ───────────────────────────── often in use ─────────────────────────────

        void ClickField(int i)
        {
            if (i < 0 || i >= _cfg.Items.Count) return;
            string v = _cfg.Items[i].Value;
            if (string.IsNullOrEmpty(v)) { BeginFieldEdit(i, EK.Value); return; }
            if (Clip.Text(v)) Flash("fld:" + i);
        }

        void AddItem()
        {
            if (_page != POften) GoPage(POften);
            _cfg.Items.Add(new FieldItem());
            int i = _cfg.Items.Count - 1;
            BeginFieldEdit(i, EK.Label);
            _newItem = true;
            _edL.Text = ""; _edL.Caret = 0;
            After(30, () => EnsureVisible(POften, i * 64, i * 64 + 60));
            Touch();
        }

        void DeleteItem(int i)
        {
            if (i < 0 || i >= _cfg.Items.Count) return;
            if ((_ek == EK.Label || _ek == EK.Value) && _ei == i) _ek = EK.None;
            _cfg.Items.RemoveAt(i);
            _cfg.Save();
            _ksel[POften] = Math.Min(_ksel[POften], _cfg.Items.Count - 1);
            EndEdit(!_kbdOpen);
        }

        // ───────────────────────────── notes ─────────────────────────────

        NoteItem _undoNote;
        int _undoIndex;
        long _undoAt;

        void SaveNotes() => NoteStore.Save(_notes);

        NoteItem NoteById(string id) => id == null ? null : _notes.Find(n => n.Id == id);

        int TimerIndexOfNote(string id)
        {
            for (int i = 0; i < _cfg.Timers.Count; i++) if (_cfg.Timers[i].NoteId == id) return i;
            return -1;
        }

        void RemoveNoteTimer(string id)
        {
            bool any = false;
            for (int i = _cfg.Timers.Count - 1; i >= 0; i--)
                if (_cfg.Timers[i].NoteId == id) { _cfg.Timers.RemoveAt(i); any = true; }
            if (any) _cfg.Save();
        }

        string ReminderTitle(string text)
        {
            string t = text;
            if (NaturalDate.Find(text, DateTime.Now, out var h)) t = NaturalDate.Strip(text, h);
            if (t.Length == 0) t = L("Reminder", "Напоминание");
            return t.Length > 80 ? t.Substring(0, 79) + "…" : t;
        }

        /// <summary>Reads the date from the note text and applies the "Reminders from notes" setting.</summary>
        void ApplyNoteDate(NoteItem n)
        {
            var now = DateTime.Now;
            var old = n.When;
            int oldRem = n.Rem;
            if (_cfg.NoteRemind != 2 && NaturalDate.Find(n.Text, now, out var h) && h.When > now)
            {
                n.When = h.When;
                if (oldRem == 1 && old == n.When) { UpdateNoteTimer(n); return; }
                if (oldRem == 2 && old == n.When) return;   // already declined for this time
                RemoveNoteTimer(n.Id);
                n.Rem = 0;
                if (_cfg.NoteRemind == 0) CreateNoteReminder(n.Id);
            }
            else
            {
                RemoveNoteTimer(n.Id);
                n.When = default;
                n.Rem = 0;
            }
        }

        void UpdateNoteTimer(NoteItem n)
        {
            int i = TimerIndexOfNote(n.Id);
            if (i < 0) return;
            _cfg.Timers[i].Label = ReminderTitle(n.Text);
            _cfg.Save();
        }

        void AddNoteFromInput()
        {
            string text = _nin.Text.Trim();
            if (text.Length == 0) return;
            var n = new NoteItem { Text = text };
            _notes.Insert(0, n);
            ApplyNoteDate(n);
            _nin.Text = ""; _nin.Caret = 0; _nin.SelAll = false;
            SaveNotes();
            _scrollT[PNote] = 0; _a.To("scroll:" + PNote, 0, 0.25f);
            Flash("ni:" + n.Id);
            Touch();
        }

        void SaveNoteEdit()
        {
            var n = NoteById(_neId);
            if (n == null || _ned == null) return;
            string text = _ned.Text.Trim();
            if (text.Length == 0) { string id = n.Id; _neId = null; DeleteNote(id); return; }
            if (text == n.Text) return;
            // "tomorrow" was said on the day the note was written: an edit elsewhere in the text doesn't move the reminder
            bool keep = n.When != default && (_cfg.NoteRemind == 2 || NaturalDate.SameDate(n.Text, text, DateTime.Now));
            n.Text = text;
            if (keep) UpdateNoteTimer(n); else ApplyNoteDate(n);
            SaveNotes();
        }

        void DeleteNote(string id)
        {
            int i = _notes.FindIndex(x => x.Id == id);
            if (i < 0) return;
            if (_ek == EK.NoteItem && _neId == id) { _ek = EK.None; _neId = null; }
            _undoNote = _notes[i]; _undoIndex = i; _undoAt = Now;
            _notes.RemoveAt(i);
            RemoveNoteTimer(id);
            _nLastY.Remove(id); _nLay.Remove(id); _nH.Remove(id);
            SaveNotes();
            _ksel[PNote] = Math.Min(_ksel[PNote], _notes.Count - 1);
            if (_ksel[PNote] < 0) _ksel[PNote] = -2;
            After(6100, Render);
            Kick();
        }

        void UndoDeleteNote()
        {
            var n = _undoNote;
            if (n == null) return;
            _undoNote = null;
            _notes.Insert(Math.Min(_undoIndex, _notes.Count), n);
            if (n.Rem == 1)
            {
                if (n.When > DateTime.Now) { n.Rem = 0; CreateNoteReminder(n.Id); }
                else n.Rem = 3;
            }
            SaveNotes();
            Kick();
        }

        void MoveNote(int from, int to)
        {
            if (from < 0 || from >= _notes.Count || to < 0 || to >= _notes.Count || from == to) return;
            var n = _notes[from];
            _notes.RemoveAt(from);
            _notes.Insert(to, n);
            SaveNotes();
            Kick();
        }

        void CreateNoteReminder(string id)
        {
            var n = NoteById(id);
            if (n == null || n.When <= DateTime.Now) return;
            RemoveNoteTimer(id);
            InsertTimer(new TimerItem { Kind = 1, NoteId = id, Start = DateTime.Now, End = n.When, Label = ReminderTitle(n.Text) });
            n.Rem = 1;
            SaveNotes();
            Kick();
        }

        void DismissNoteReminder(string id)
        {
            var n = NoteById(id);
            if (n == null) return;
            n.Rem = 2;
            SaveNotes();
            Kick();
        }

        void CancelNoteReminder(string id)
        {
            RemoveNoteTimer(id);
            DismissNoteReminder(id);
        }

        /// <summary>After loading: notes and timers agree about which reminders exist.</summary>
        void SyncNoteReminders()
        {
            if (NoteStore.Unread) return;   // no notes to compare with yet
            var now = DateTime.Now;
            bool notesChanged = false, timersChanged = false;
            foreach (var n in _notes)
            {
                if (n.Rem == 1 && TimerIndexOfNote(n.Id) < 0)
                {
                    if (n.When > now) { InsertTimer(new TimerItem { Kind = 1, NoteId = n.Id, Start = now, End = n.When, Label = ReminderTitle(n.Text) }, false); timersChanged = true; }
                    else { n.Rem = 3; notesChanged = true; }
                }
                else if (n.Rem == 0 && _cfg.NoteRemind == 0 && n.When > now)
                {
                    InsertTimer(new TimerItem { Kind = 1, NoteId = n.Id, Start = now, End = n.When, Label = ReminderTitle(n.Text) }, false);
                    n.Rem = 1; notesChanged = timersChanged = true;
                }
            }
            foreach (var t in _cfg.Timers)
                if (t.NoteId != null && NoteById(t.NoteId) == null) { t.NoteId = null; timersChanged = true; }
            if (notesChanged) SaveNotes();
            if (timersChanged) _cfg.Save();
        }

        void GoToNote(string id)
        {
            int i = _notes.FindIndex(n => n.Id == id);
            if (i < 0) return;
            GoPage(PNote);
            _ksel[PNote] = i;
            NoteEnsureVisible(i);
            Flash("ni:" + id);
        }

        void GoToReminder(string id)
        {
            int i = TimerIndexOfNote(id);
            if (i < 0) return;
            GoPage(PTimers);
            _ksel[PTimers] = TList + i;
            After(30, () => EnsureVisible(PTimers, i * 62, i * 62 + 58));
            Flash("tmr:" + i);
        }

        void SetNoteRemind(int i)
        {
            _cfg.NoteRemind = i;
            _cfg.Save();
            if (i == 0) SyncNoteReminders();
            _nLay.Clear();
            Kick();
        }

        // ───────────────────────────── timers ─────────────────────────────

        /// <summary>
        /// "25 tea" / "1.5 h" / "через 20 минут" → timer (kind 0);
        /// "завтра в 9 позвонить" / "15:00 meeting" / "Dec 25" → reminder at a date (kind 1).
        /// </summary>
        bool ParseTimerInput(string s, out int kind, out TimeSpan d, out DateTime when, out string label)
        {
            kind = 0; d = TimeSpan.Zero; when = default; label = null;
            s = (s ?? "").Trim();
            if (s.Length == 0) return false;
            var now = DateTime.Now;
            if (NaturalDate.Find(s, now, out var h) && h.When > now)
            {
                label = NaturalDate.Strip(s, h);
                if (h.Relative) { d = h.When - now; return d.TotalSeconds >= 1; }
                kind = 1; when = h.When;
                return true;
            }
            return NaturalDate.Duration(s, out d, out label);
        }

        string HumanDur(TimeSpan d)
        {
            if (d.TotalMinutes < 1) return (int)d.TotalSeconds + L(" s", " с");
            if (d.TotalHours < 1) return (int)Math.Round(d.TotalMinutes) + L(" min", " мин");
            if (d.TotalDays < 1) return d.TotalHours.ToString("0.#") + L(" h", " ч");
            return NaturalDate.Remaining(d, _cfg.Ru);
        }

        void StartFromInput()
        {
            string text = _tin.Text.Trim();
            if (ParseTimerInput(text, out int kind, out var d, out var when, out var label))
            {
                if (kind == 0) AddTimer(d, label);
                else AddReminder(text, when);
                _tin.Text = ""; _tin.Caret = 0; _tin.SelAll = false;
            }
            else
            {
                BeginTimerInput();
                _tin.SelAll = _tin.Text.Length > 0;
                Flash("tin");
            }
            Kick();
        }

        /// <summary>A reminder typed on the Timers page also becomes a note, linked both ways.</summary>
        void AddReminder(string text, DateTime when)
        {
            var n = new NoteItem { Text = text, When = when, Rem = 1 };
            _notes.Insert(0, n);
            SaveNotes();
            InsertTimer(new TimerItem { Kind = 1, NoteId = n.Id, Start = DateTime.Now, End = when, Label = ReminderTitle(text) });
            int i = TimerIndexOfNote(n.Id);
            if (i >= 0) Flash("tmr:" + i);
        }

        void AddTimer(TimeSpan d, string label)
        {
            var now = DateTime.Now;
            InsertTimer(new TimerItem
            {
                Start = now, End = now + d,
                Label = string.IsNullOrWhiteSpace(label) ? L("Timer", "Таймер") + " · " + HumanDur(d) : label.Trim(),
            });
        }

        void InsertTimer(TimerItem t, bool save = true)
        {
            int at = 0;
            while (at < _cfg.Timers.Count && _cfg.Timers[at].End <= t.End) at++;
            _cfg.Timers.Insert(at, t);
            if (save) _cfg.Save();
            if (!_sec.Enabled) _sec.Start();
            Kick();
        }

        void CancelTimer(int i)
        {
            if (i < 0 || i >= _cfg.Timers.Count) return;
            var t = _cfg.Timers[i];
            _cfg.Timers.RemoveAt(i);
            _cfg.Save();
            if (t.NoteId != null) DismissNoteReminder(t.NoteId);
            Kick();
        }

        void SetTimerSound(int i)
        {
            _cfg.TimerSound = Math.Max(0, Math.Min(Sounds.Count - 1, i));
            _cfg.Save();
            Sounds.Play(_cfg.TimerSound, true);
            Kick();
        }

        void SecondTick()
        {
            CheckTimers();
            CheckPomo();
            if (_cfg.Timers.Count == 0 && _rec == null && !_pRun) _sec.Stop();
            if (_state == St.Collapsed || _page == PTimers || _page == PRec || _page == PPomo) Render();
        }

        void CheckTimers()
        {
            var now = DateTime.Now;
            bool changed = false;
            for (int i = 0; i < _cfg.Timers.Count; i++)
            {
                var t = _cfg.Timers[i];
                if (t.End > now) continue;
                _cfg.Timers.RemoveAt(i--);
                changed = true;
                ShowAlarm(t);
            }
            if (changed) { _cfg.Save(); Kick(); }
        }

        void ShowAlarm(TimerItem t)
        {
            string label = t.Label;
            CardToast card;
            if (t.Kind == 1)
            {
                var n = NoteById(t.NoteId);
                if (n != null) { n.Rem = 3; SaveNotes(); }
                string noteId = t.NoteId;
                card = new CardToast(_wa, _d, label,
                    L("Reminder", "Напоминание") + " · " + t.End.ToString("H:mm"), null, null, null,
                    new[]
                    {
                        new CardToast.Btn(L("+10 min", "+10 мин"), () => Snooze(t, noteId)),
                        new CardToast.Btn(L("Done", "Готово"), null, true),
                    },
                    noteId != null ? (Action)(() => { OpenPinned(PNote); GoToNote(noteId); }) : null, sticky: true);
            }
            else
            {
                card = new CardToast(_wa, _d, label,
                    L("Time is up", "Время вышло") + " · " + t.End.ToString("H:mm"), null, null, null,
                    new[]
                    {
                        new CardToast.Btn(L("+5 min", "+5 мин"), () => AddTimer(TimeSpan.FromMinutes(5), label)),
                        new CardToast.Btn("OK", null, true),
                    },
                    null, sticky: true);
            }
            card.Silent = true;
            card.FormClosed += (s, e) => Sounds.Stop();
            card.Show();
            if (_cfg.TimerSound > 0) Sounds.Play(_cfg.TimerSound);
            Pulse();
        }

        void Snooze(TimerItem t, string noteId)
        {
            var now = DateTime.Now;
            var n = NoteById(noteId);
            InsertTimer(new TimerItem { Kind = 1, NoteId = n != null ? noteId : null, Start = now, End = now.AddMinutes(10), Label = t.Label });
            if (n != null) { n.Rem = 1; n.When = now.AddMinutes(10); SaveNotes(); }
        }

        /// <summary>What fills the collapsed bar: a running pomodoro (its colour), else the timer that ends first; -1 — nothing.</summary>
        float BarProgress(out Color color)
        {
            color = T.Accent;
            if (_pRun) { color = PhaseColor(_pPhase); return PomoProgress(); }
            return TimerProgress();
        }

        /// <summary>Progress (0..1) of the timer (not reminder) that ends first, or -1.</summary>
        float TimerProgress()
        {
            foreach (var t in _cfg.Timers)
            {
                if (t.Kind != 0) continue;
                double total = (t.End - t.Start).TotalSeconds;
                if (total <= 0) return 1;
                return Gfx.Clamp01((float)((DateTime.Now - t.Start).TotalSeconds / total));
            }
            return -1;
        }

        // ───────────────────────────── screen recording ─────────────────────────────

        Recorder _rec;
        RecordPill _recPill;
        RecordFrame _recFrame;
        bool _recStopping;

        void ToggleRecSys() { _cfg.RecSys = !_cfg.RecSys; _cfg.Save(); Kick(); }
        void ToggleRecMic() { _cfg.RecMic = !_cfg.RecMic; _cfg.Save(); Kick(); }

        void StartRecording(bool full)
        {
            if (_rec != null || _overlay != null || _picker != null) return;
            if (_state != St.Collapsed) Collapse(false);
            var scr = Screen.FromPoint(Cursor.Position);
            var b = scr.Bounds;
            if (full)
            {
                After(300, () => BeginRecording(b, b));   // let the panel fold away first
                return;
            }
            ScreenGrab grab;
            try { grab = new ScreenGrab(b); } catch { return; }
            var ov = new CaptureOverlay(grab, b, Native.ScaleOf(b),
                L("Select the area to record  ·  Esc to cancel", "Выделите область для записи  ·  Esc — отмена")) { RegionOnly = true };
            _overlay = ov;
            _overlayAt = Now;
            ov.RegionPicked += r =>
            {
                if (r.Width < 32 || r.Height < 32) return;
                var area = new Rectangle(b.X + r.X, b.Y + r.Y, r.Width, r.Height);
                After(60, () => BeginRecording(area, b));
            };
            ov.FormClosed += (s, e) => { if (_overlay == ov) _overlay = null; };
            ov.Show();
        }

        void BeginRecording(Rectangle area, Rectangle mon)
        {
            if (_rec != null) return;
            try { System.IO.Directory.CreateDirectory(VideoStore.Dir); } catch { }
            var rec = new Recorder(area, VideoStore.NewPath(), _cfg.RecSys, _cfg.RecMic);
            _rec = rec;
            _recStopping = false;
            float d = Native.ScaleOf(mon);
            if (area != mon) { _recFrame = new RecordFrame(rec.Area, d); _recFrame.Show(); }
            _recPill = new RecordPill(rec.Area, mon, d, rec.WantSys, rec.WantMic, _cfg.Ru, () => rec.Elapsed);
            _recPill.StopClicked += StopRecording;
            _recPill.Show();
            rec.Finished += r => { try { BeginInvoke((Action)(() => OnRecordFinished(r))); } catch { } };
            rec.AudioLost += r => { try { BeginInvoke((Action)(() => OnAudioLost(r))); } catch { } };
            rec.Start();
            if (!_sec.Enabled) _sec.Start();
            Kick();
        }

        void OnAudioLost(Recorder r)
        {
            if (_rec != r || _recStopping) return;
            new CardToast(_wa, _d, L("Sound was interrupted", "Звук прервался"),
                L("The video is still recording", "Видео продолжает записываться") + " · " + LostTracks(r), lifeMs: 8000).Show();
        }

        string LostTracks(Recorder r)
        {
            var l = new System.Collections.Generic.List<string>();
            if (r.SysLost) l.Add(L("system sound", "звук системы"));
            if (r.MicLost) l.Add(L("microphone", "микрофон"));
            return string.Join(", ", l);
        }

        void StopRecording()
        {
            if (_rec == null || _recStopping) return;
            _recStopping = true;
            _rec.Stop();
            _recPill?.SetStopping();
            Kick();
        }

        void OnRecordFinished(Recorder r)
        {
            if (_rec == r) _rec = null;
            _recStopping = false;
            try { _recPill?.Close(); } catch { }
            try { _recFrame?.Close(); } catch { }
            _recPill = null; _recFrame = null;
            var scr = Screen.FromRectangle(r.Area);
            float d = Native.ScaleOf(scr.Bounds);
            bool ok = System.IO.File.Exists(r.Path) && r.Duration.TotalSeconds > 0.2;
            if (!ok)
            {
                new CardToast(scr.WorkingArea, d, L("Recording failed", "Не удалось записать"),
                    r.Error != null ? r.Error.Message : L("Nothing was recorded", "Ничего не записано"), null, null, null, null, null, false, 6000).Show();
                Kick();
                TrimSoon();
                return;
            }
            _videos.Add(r.Path, r.Thumb, r.Duration);
            string sub = Clock(r.Duration);
            try { sub += "  ·  " + (new System.IO.FileInfo(r.Path).Length / 1048576.0).ToString("0.0") + L(" MB", " МБ"); } catch { }
            var miss = new System.Collections.Generic.List<string>();
            if (r.WantSys && !r.HasSys) miss.Add(L("system sound", "звук системы"));
            if (r.WantMic && !r.HasMic) miss.Add(L("microphone", "микрофон"));
            string link = miss.Count > 0
                ? L("Not recorded: ", "Не записано: ") + string.Join(", ", miss)
                : L("Click to play", "Нажмите, чтобы открыть");
            if (r.SysLost || r.MicLost) link = L("Sound interrupted: ", "Звук прервался: ") + LostTracks(r);
            Bitmap thumb = null;
            try { if (r.Thumb != null) thumb = Gfx.CoverCrop(r.Thumb, 224, 144); } catch { }
            string path = r.Path;
            new CardToast(scr.WorkingArea, d, L("Recording saved", "Запись сохранена"), sub, link, thumb, null,
                new[] { new CardToast.Btn(L("Show in folder", "Показать в папке"), () => SelectInExplorer(path)) },
                () => OpenPath(path), false, 5000).Show();
            Pulse();
            Kick();
            TrimSoon();
        }

        void OpenVideo(int i)
        {
            if (i >= 0 && i < _videos.Items.Count) OpenPath(_videos.Items[i].Path);
        }

        void ShowVideo(int i)
        {
            if (i >= 0 && i < _videos.Items.Count) SelectInExplorer(_videos.Items[i].Path);
        }

        static void SelectInExplorer(string path)
        {
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
        }

        void OpenVideoFolder()
        {
            try { Directory.CreateDirectory(VideoStore.Dir); Process.Start("explorer.exe", "\"" + VideoStore.Dir + "\""); } catch { }
        }

        void SetVideoKeep(int i)
        {
            _cfg.VideoKeepDays = (int)KeepOptions[i];
            _cfg.Save();
            if (_rec == null && _videos.Prune(_cfg.VideoKeepDays)) Kick();
        }

        // ───────────────────────────── colors ─────────────────────────────

        void StartColorPick()
        {
            if (_picker != null || _overlay != null) return;
            if (_state != St.Collapsed) Collapse(false);
            var scr = Screen.FromPoint(Cursor.Position);
            var b = scr.Bounds;
            ScreenGrab grab;
            try { grab = new ScreenGrab(b); } catch { return; }
            var pk = new ColorPicker(grab, b, Native.ScaleOf(b),
                L("Click to pick  ·  arrows nudge  ·  Esc to cancel", "Клик — выбрать  ·  стрелки — точнее  ·  Esc — отмена"));
            _picker = pk;
            pk.Picked += c => OnColorPicked(c, scr.WorkingArea, b);
            pk.FormClosed += (s, e) => { if (_picker == pk) _picker = null; TrimSoon(); };
            pk.Show();
        }

        void OnColorPicked(Color c, Rectangle wa, Rectangle mon)
        {
            string hex = Gfx.Hex(c);
            Clip.Text(hex);
            _cfg.Colors.Remove(hex);
            _cfg.Colors.Insert(0, hex);
            while (_cfg.Colors.Count > 24) _cfg.Colors.RemoveAt(_cfg.Colors.Count - 1);
            _cfg.Save();
            new CardToast(wa, Native.ScaleOf(mon), hex + " " + L("copied", "скопирован"),
                "RGB " + c.R + ", " + c.G + ", " + c.B, null, null, c, null, null, false, 2200).Show();
            Pulse(c);
        }

        void CopyColor(int i)
        {
            if (i < 0 || i >= _cfg.Colors.Count) return;
            if (Clip.Text(_cfg.Colors[i])) Flash("col:" + i);
        }

        // ───────────────────────────── settings ─────────────────────────────

        void MoveBar(Action change)
        {
            change();
            _cfg.Pos = 0.5;
            _cfg.Save();
            // close at the old place, reopen at the new one so you see where it went
            _a.Set("p", 0);
            _state = St.Collapsed;
            Relayout();
            Expand();
            if (!_kbdOpen) _pinnedUntil = Now + 2500;
        }

        void SetEdge(int i)
        {
            if (i == _cfg.Edge) return;
            MoveBar(() => _cfg.Edge = i);
        }

        void SetMonitor(int i)
        {
            var all = Screen.AllScreens;
            if (i < 0 || i >= all.Length || all[i].DeviceName == _mon.DeviceName) return;
            MoveBar(() => _cfg.Monitor = all[i].DeviceName);
        }

        void SetHideBar(bool hide)
        {
            _cfg.HideBar = hide;
            _cfg.Save();
            _a.To("tgv:hidebar", hide ? 1 : 0, 0.28f);
            Kick();
        }

        // ───────────────────────────── updates ─────────────────────────────

        void AutoCheckUpdate()
        {
            if (!_cfg.AutoUpdate) return;
            if (DateTime.UtcNow.Ticks - _cfg.UpdateChecked < TimeSpan.FromHours(20).Ticks) return;
            var s = _upd.State;
            if (s == Updater.St.Checking || s == Updater.St.Available || s == Updater.St.Downloading || s == Updater.St.Ready) return;
            _cfg.UpdateChecked = DateTime.UtcNow.Ticks;
            _cfg.Save();
            _upd.Check();
        }

        /// <summary>The button in Settings: check, or download and install what was found.</summary>
        void UpdateAction()
        {
            switch (_upd.State)
            {
                case Updater.St.Available: _upd.Download(); break;
                case Updater.St.Checking:
                case Updater.St.Downloading:
                case Updater.St.Ready: break;
                default:
                    _cfg.UpdateChecked = DateTime.UtcNow.Ticks;
                    _cfg.Save();
                    _upd.Check();
                    break;
            }
        }

        Timer _updWait;

        void OnUpdateChanged()
        {
            if (_upd.State == Updater.St.Ready) TryInstallUpdate();
            Kick();
        }

        /// <summary>Something the restart would cut short: a recording, a capture, the editor, a screenshot being saved.</summary>
        bool UpdateMustWait()
        {
            if (_rec != null || _overlay != null || _picker != null || _store.Busy) return true;
            foreach (Form f in Application.OpenForms) if (f is Annotator) return true;
            return false;
        }

        /// <summary>A verified installer is ready: hand over to it at the first quiet moment.</summary>
        void TryInstallUpdate()
        {
            if (_upd.State != Updater.St.Ready || _quitting) { _updWait?.Stop(); return; }
            if (UpdateMustWait())
            {
                if (_updWait == null) { _updWait = new Timer { Interval = 1000 }; _updWait.Tick += (s, e) => TryInstallUpdate(); }
                _updWait.Start();
                return;
            }
            _updWait?.Stop();
            if (_upd.Install(AutoStart.Enabled)) Quit();
        }

        void SetLang(int i)
        {
            _cfg.Lang = i == 1 ? "ru" : "en";
            _cfg.Save();
            Kick();
        }

        void SetKeep(int i)
        {
            _cfg.KeepDays = (int)KeepOptions[i];
            _cfg.Save();
            if (_store.Prune(_cfg.KeepDays)) Kick();
        }
    }
}
