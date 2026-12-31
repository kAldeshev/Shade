using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;

namespace Shade
{
    static class Tests
    {
        static int _failed, _done;
        static string _dir;
        static readonly DateTime Now = new DateTime(2026, 12, 30, 10, 0, 0); // a Wednesday
        const string US = "\u001F";

        [STAThread]
        static int Main(string[] args)   // names (or parts of them) of the tests to run; none — all
        {
            _dir = Path.Combine(Path.GetTempPath(), "ShadeTests_" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("SHADE_DIR", _dir);
            foreach (var m in typeof(Tests).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public))
            {
                if (args.Length > 0 && !args.Any(a => m.Name.Contains(a))) continue;
                if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
                Directory.CreateDirectory(_dir);
                try { m.Invoke(null, null); Console.WriteLine("ok    " + m.Name); }
                catch (Exception e) { _failed++; Console.WriteLine("FAIL  " + m.Name + ": " + (e.InnerException ?? e)); }
                _done++;
            }
            try { Directory.Delete(_dir, true); } catch { }
            Console.WriteLine(_failed == 0 ? _done + " passed" : _failed + " of " + _done + " failed");
            return _failed == 0 ? 0 : 1;
        }

        static void Eq<T>(T want, T got, string what = "")
        {
            if (!EqualityComparer<T>.Default.Equals(want, got)) throw new Exception(what + ": expected " + want + ", got " + got);
        }
        static string F(string name) => Path.Combine(_dir, name);
        static FileStream Lock(string name) => new FileStream(F(name), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        static DateTime? When(string s) => NaturalDate.Find(s, Now, out var h) ? h.When : (DateTime?)null;

        // ───────── dates and numbers ─────────

        public static void Dates()
        {
            Eq(new DateTime(2026, 12, 31, 15, 0, 0), When("завтра в 15:00"), "завтра");
            Eq(new DateTime(2027, 1, 1, 18, 0, 0), When("Fri 6pm"), "Fri");
            Eq(Now.AddMinutes(20), When("in 20 minutes"), "in 20 minutes");
            Eq(Now.AddHours(1.5), When("через 1,5 часа"), "1,5 часа");
            Eq(Now.AddDays(14), When("через 2 недели"), "2 недели");
            Eq(Now.AddMinutes(30), When("через полчаса"), "полчаса");
            Eq(Now.AddMinutes(30), When("in half an hour"), "half an hour");
        }

        public static void DatesOutOfRange()
        {
            foreach (var s in new[] { "через 99999999999 дней", "in 99999999999 weeks", "через " + new string('9', 400) + " часов",
                "0000-12-12", "9999-12-31", "2026-13-01", "2026-02-30", "87771234567" })
                Eq(null, When(s), s);
        }

        public static void DigitsOfOtherScripts() => Eq(Now.AddMinutes(20), When("in ٢٠ minutes"));

        public static void Durations()
        {
            bool D(string s, out TimeSpan d, out string l) => NaturalDate.Duration(s, out d, out l);
            Eq(true, D("25 tea", out var t, out var label)); Eq(TimeSpan.FromMinutes(25), t); Eq("tea", label);
            Eq(true, D("1.5h", out t, out _)); Eq(TimeSpan.FromMinutes(90), t);
            Eq(true, D("30 сек", out t, out _)); Eq(TimeSpan.FromSeconds(30), t);
            foreach (var s in new[] { "87771234567", "99999999999999 h", new string('9', 400), "0", "10080", "tea" }) Eq(false, D(s, out _, out _), s);
        }

        public static void EditKeepsTheDate()
        {
            Eq(true, NaturalDate.SameDate("пазвонить завтра в 15:00", "позвонить завтра в 15:00", Now), "typo");
            Eq(true, NaturalDate.SameDate("завтра, 15:00 Анна", "Анне Завтра 15:00", Now), "moved");
            Eq(false, NaturalDate.SameDate("завтра в 15:00", "завтра в 16:00", Now), "time");
            Eq(false, NaturalDate.SameDate("завтра в 15:00", "позвонить", Now), "removed");
            Eq(false, NaturalDate.SameDate("завтра", "31 декабря", Now), "other words");
        }

        // ───────── data files ─────────

        static string Note(string id, string text, string ticks = "0") => id + US + "0" + US + ticks + US + text + "\r\n";

        public static void NotesRoundTrip()
        {
            Eq(true, NoteStore.Save(new List<NoteItem> { new NoteItem { Id = "a", Text = "один\nдва", Rem = 1, When = Now } }));
            var n = NoteStore.Load().Single();
            Eq("один два", n.Text); Eq(1, n.Rem); Eq(Now, n.When);
        }

        public static void NotesLockedAtStart()
        {
            File.WriteAllText(F("notes.txt"), Note("a", "one") + Note("b", "two"));
            List<NoteItem> list;
            using (Lock("notes.txt"))
            {
                list = NoteStore.Load();
                Eq(0, list.Count); Eq(true, NoteStore.Unread);
                list.Add(new NoteItem { Id = "c", Text = "new" });
                Eq(false, NoteStore.Save(list), "saved over an unread file");
            }
            Eq(true, NoteStore.Save(list)); Eq(false, NoteStore.Unread);
            Eq("c,a,b", string.Join(",", NoteStore.Load().Select(n => n.Id)));
        }

        public static void NotesDamagedLine()
        {
            string text = Note("a", "one") + Note("b", "two", "9000000000000000000") + "garbage\r\n" + Note("c", "three");
            File.WriteAllText(F("notes.txt"), text);
            Eq("one,two,three", string.Join(",", NoteStore.Load().Select(n => n.Text)));
            Eq(text, File.ReadAllText(F("notes.txt.damaged")));
        }

        public static void BackupIsKeptAndUsed()
        {
            NoteStore.Save(new List<NoteItem> { new NoteItem { Text = "old" } });
            NoteStore.Save(new List<NoteItem> { new NoteItem { Text = "new" } });
            Eq(false, File.Exists(F("notes.txt.tmp")), "tmp");
            Eq("new", NoteStore.Load().Single().Text);
            File.Delete(F("notes.txt"));
            Eq("old", NoteStore.Load().Single().Text);
        }

        public static void OldSingleNote()
        {
            File.WriteAllText(F("note.txt"), "one\r\n\r\ntwo\r\n");
            Eq(2, NoteStore.Load().Count);
        }

        public static void WaterLockedAtStart()
        {
            File.WriteAllText(F("water.txt"), DateTime.Now.Ticks + "|250\r\n");
            WaterLog w;
            using (Lock("water.txt")) { w = WaterLog.Load(); w.Sips.Add(new WaterSip { At = DateTime.Now, Ml = 100 }); Eq(false, w.Save()); }
            Eq(true, w.Save());
            Eq(350, WaterLog.Load().Sips.Sum(s => s.Ml));
        }

        public static void SettingsRoundTrip()
        {
            Eq(0, new Settings().VideoKeepDays, "default");
            var s = Settings.Load(); s.Lang = "ru"; s.VideoKeepDays = 7; s.PanelW = 800; s.Items[0].Value = "x=y";
            s.Timers.Add(new TimerItem { Start = Now, End = Now.AddHours(1), Label = "t" });
            s.Save(); s = Settings.Load();
            Eq("ru", s.Lang); Eq(7, s.VideoKeepDays); Eq(800, s.PanelW); Eq("x=y", s.Items[0].Value); Eq(4, s.Items.Count); Eq("t", s.Timers.Single().Label);
        }

        public static void SettingsDamagedLine()
        {
            File.WriteAllText(F("settings.ini"), "lang=ru\r\ntimer=9000000000000000000|1|0||x\r\nvideokeep=7\r\n");
            var s = Settings.Load();
            Eq("ru", s.Lang); Eq(7, s.VideoKeepDays); Eq(false, s.Unread); Eq(true, File.Exists(F("settings.ini.damaged")));
        }

        public static void SettingsLockedAtStart()
        {
            File.WriteAllText(F("settings.ini"), "lang=ru\r\n");
            Settings s;
            using (Lock("settings.ini")) s = Settings.Load();
            Eq(true, s.Unread); Eq(0, s.VideoKeepDays);
            s.Save();
            Eq("lang=ru\r\n", File.ReadAllText(F("settings.ini")));
        }

        // ───────── recordings ─────────

        public static void PruneOnlyOwnNames()
        {
            Directory.CreateDirectory(VideoStore.Dir);
            foreach (var n in new[] { "Shade_20200101_120000", "Shade_my_course", "Shade_20200101_120000 (1)", "course", "Shade_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") })
            {
                string p = Path.Combine(VideoStore.Dir, n + ".mp4");
                File.WriteAllText(p, "x"); File.SetCreationTime(p, new DateTime(2020, 1, 1));
            }
            var gone = new List<string>();
            var real = VideoStore.Discard;
            VideoStore.Discard = p => { gone.Add(Path.GetFileName(p)); File.Delete(p); return true; };
            try { Eq(false, new VideoStore().Prune(0)); Eq(true, new VideoStore().Prune(30)); }
            finally { VideoStore.Discard = real; }
            Eq("Shade_20200101_120000.mp4", string.Join(",", gone));
        }

        /// <summary>Records a 64 × 64 corner of the screen with a microphone that fails at once.</summary>
        public static void SoundFailureKeepsTheVideo()
        {
            var real = Recorder.OpenAudio;
            Recorder.OpenAudio = loopback =>
            {
                var c = (AudioCap)FormatterServices.GetUninitializedObject(typeof(AudioCap)); // no device: every call throws
                c.Rate = 48000;
                return c;
            };
            try
            {
                int told = 0;
                var r = new Recorder(new Rectangle(0, 0, 64, 64), F("a.mp4"), false, true);
                r.AudioLost += _ => told++;
                r.Start();
                Thread.Sleep(1500); r.Stop(); r.Wait(15000);
                Eq(null, r.Error, "error"); Eq(true, r.MicLost); Eq(false, r.SysLost); Eq(1, told);
                Eq(true, new FileInfo(F("a.mp4")).Length > 1000, "file");
            }
            finally { Recorder.OpenAudio = real; }
        }

        /// <summary>Stop right after the start: still a clip the app accepts (longer than 0.2 s).</summary>
        public static void ShortRecording()
        {
            foreach (int ms in new[] { 0, 300, 1000 })
            {
                var r = new Recorder(new Rectangle(0, 0, 320, 200), F("s" + ms + ".mp4"), false, false);
                r.Start(); Thread.Sleep(ms); r.Stop(); r.Wait(10000);
                Eq(null, r.Error, ms + " ms"); Eq(true, r.Duration.TotalSeconds > 0.2 && r.Duration.TotalSeconds < 2, ms + " ms: " + r.Duration);
                Eq(true, new FileInfo(r.Path).Length > 1000, ms + " ms: file");
            }
        }

        // ───────── keyboard ─────────

        /// <summary>The hook thinks AltGr is held, but it isn't: V has to reach the program.</summary>
        public static void MissedAltGrRelease()
        {
            const System.Reflection.BindingFlags B = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var t = typeof(KeyHook);
            var k = (KeyHook)FormatterServices.GetUninitializedObject(t); // without installing a real hook
            t.GetField("_sw", B).SetValue(k, System.Diagnostics.Stopwatch.StartNew());
            t.GetField("_hold", B).SetValue(k, new System.Windows.Forms.Timer());
            k.ComboVk = 0x56;
            t.GetField("_down", B).SetValue(k, true);
            IntPtr m = Marshal.AllocHGlobal(32);
            Marshal.StructureToPtr(new Native.KBDLLHOOKSTRUCT { vkCode = 0x56 }, m, false);
            var res = (IntPtr)t.GetMethod("Callback", B).Invoke(k, new object[] { 0, IntPtr.Zero, m });
            Marshal.FreeHGlobal(m);
            Eq(false, res == (IntPtr)1, "swallowed");
            Eq(false, (bool)t.GetField("_down", B).GetValue(k), "_down");
        }
    }
}
