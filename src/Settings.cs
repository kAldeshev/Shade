using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Shade
{
    sealed class FieldItem
    {
        public string Label = "", Value = "";
    }

    sealed class TimerItem
    {
        public DateTime Start, End;
        public string Label = "";
        public int Kind;          // 0 — timer (duration), 1 — reminder (date and time)
        public string NoteId;     // linked note, if any
    }

    sealed class Settings
    {
        public double Scale = 1.0;            // 0.1 … 1.3
        public int PanelW = 740, PanelH = 400; // panel size at 100 %, logical px
        public int BarLen = 72, BarThick = 5;   // the collapsed bar on the edge, px at 100 % Windows scaling
        public int Edge = 1;                  // 0 top, 1 bottom, 2 left, 3 right
        public string Monitor = "";
        public double Pos = 0.5;
        public string Lang = "en";
        public int HotMods = 0, HotVk = 0;    // HotVk == 0 → AltGr (hold / double tap)
        public int OpenMods = 0, OpenVk = 0;  // OpenVk == 0 → Alt + AltGr
        public bool ShowResult;
        public bool HideBar;
        public bool AutoUpdate = true;        // look for a new release once a day
        public long UpdateChecked;            // UTC ticks of the last automatic check                  // no strip on the edge; open with Alt+AltGr / tray
        public int KeepDays = 0;              // 0 → keep (last 10) forever
        public List<FieldItem> Items = DefaultItems();
        public List<string> Colors = new List<string>();
        public List<TimerItem> Timers = new List<TimerItem>();
        /// <summary>Letters of the sections, in page order: Screenshots, Recording, Often, Notes, Timers, Pomodoro, Water, Colors, Settings.</summary>
        public string PageKeys = DefaultPageKeys;
        public const string DefaultPageKeys = "FRQWETVCG";
        /// <summary>Letters the sections use for actions (pin, add, area, full screen, text, reminder); never a section key.</summary>
        public const string ActionKeys = "APSXY";
        public static bool ValidPageKeys(string k)
        {
            if (k == null || k.Length != DefaultPageKeys.Length) return false;
            for (int i = 0; i < k.Length; i++)
                if (k[i] < 'A' || k[i] > 'Z' || ActionKeys.IndexOf(k[i]) >= 0 || k.IndexOf(k[i]) != i) return false;
            return true;
        }
        // Pomodoro: lengths in minutes; Auto 0 — by hand, 1 — breaks start by themselves, 2 — everything does
        public int PomoFocus = 25, PomoShort = 5, PomoLong = 15, PomoAuto = 1;
        public string PomoState = "", PomoDay = "";   // saved run state and today's count (see Pomodoro)
        // Water: daily goal and glass in ml; reminder every N minutes (0 — off) between From and To o'clock
        public int WaterGoal = 2000, WaterGlass = 250, WaterEvery = 60, WaterFrom = 9, WaterTo = 21;
        public int WaterMods = 16, WaterVk = 0x56;    // AltGr + V (mods bit 16 = AltGr); WaterVk 0 → no shortcut
        public int NoteRemind = 1;            // reminders from note dates: 0 auto, 1 ask, 2 off
        public int TimerSound = 1;            // Sounds index, 0 = off
        public bool RecSys = true, RecMic;    // recording: system sound / microphone
        public int VideoKeepDays = 30;        // 0 → keep forever

        public const int MinGlass = 100, MaxGlass = 600, MinGoal = 500, MaxGoal = 5000;

        /// <summary>Before 1.0.7 there were 7 sections; Pomodoro and Water come after Timers and get T / V (or the first free letter).</summary>
        static string MigratePageKeys(string k)
        {
            if (k == null || k.Length != 7) return k;
            string head = k.Substring(0, 5), tail = k.Substring(5);
            var add = new StringBuilder();
            foreach (char want in "TV")
            {
                char c = want;
                if (k.IndexOf(c) >= 0 || add.ToString().IndexOf(c) >= 0)
                    for (c = 'A'; c <= 'Z'; c++)
                        if (k.IndexOf(c) < 0 && add.ToString().IndexOf(c) < 0 && ActionKeys.IndexOf(c) < 0) break;
                add.Append(c);
            }
            return head + add + tail;
        }

        public const double MinScale = 0.1, MaxScale = 1.3;
        public const int MinPW = 700, MaxPW = 1400, MinPH = 360, MaxPH = 900;
        public const int MinBL = 40, MaxBL = 300, MinBT = 3, MaxBT = 12;

        public bool Ru => Lang == "ru";
        public string L(string en, string ru) => Ru ? ru : en;

        static List<FieldItem> DefaultItems() => new List<FieldItem>
        {
            new FieldItem { Label = "@email" }, new FieldItem { Label = "@phone" },
            new FieldItem { Label = "@name" }, new FieldItem { Label = "@phone2" },
        };

        /// <summary>Default rows keep a token so they follow the UI language.</summary>
        public string LabelOf(FieldItem it)
        {
            switch (it.Label)
            {
                case "@email": return L("My email", "Моя почта");
                case "@phone": return L("Phone", "Телефон");
                case "@name": return L("Full name", "Имя и фамилия");
                case "@phone2": return L("Phone 2", "Телефон 2");
            }
            return string.IsNullOrEmpty(it.Label) ? L("Untitled", "Без названия") : it.Label;
        }

        // SHADE_DIR: a separate data folder (lets a test copy run next to the real one)
        public static string Dir => Environment.GetEnvironmentVariable("SHADE_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Shade");
        static string FilePath => Path.Combine(Dir, "settings.ini");
        static string NotePath => Path.Combine(Dir, "note.txt");

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                var inv = CultureInfo.InvariantCulture;
                bool itemsSeen = false;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int k = line.IndexOf('=');
                    if (k <= 0) continue;
                    string key = line.Substring(0, k).Trim(), v = line.Substring(k + 1);
                    switch (key)
                    {
                        case "scale": double.TryParse(v, NumberStyles.Float, inv, out s.Scale); break;
                        case "panelw": int.TryParse(v, out s.PanelW); break;
                        case "panelh": int.TryParse(v, out s.PanelH); break;
                        case "barlen": int.TryParse(v, out s.BarLen); break;
                        case "barthick": int.TryParse(v, out s.BarThick); break;
                        case "edge": int.TryParse(v, out s.Edge); break;
                        case "monitor": s.Monitor = v; break;
                        case "pos": double.TryParse(v, NumberStyles.Float, inv, out s.Pos); break;
                        case "lang": s.Lang = v == "ru" ? "ru" : "en"; break;
                        case "hotmods": int.TryParse(v, out s.HotMods); break;
                        case "hotvk": int.TryParse(v, out s.HotVk); break;
                        case "openmods": int.TryParse(v, out s.OpenMods); break;
                        case "openvk": int.TryParse(v, out s.OpenVk); break;
                        case "showresult": s.ShowResult = v == "1"; break;
                        case "hidebar": s.HideBar = v == "1"; break;
                        case "autoupdate": s.AutoUpdate = v == "1"; break;
                        case "updatechecked": long.TryParse(v, out s.UpdateChecked); break;
                        case "keepdays": int.TryParse(v, out s.KeepDays); break;
                        case "item":
                        {
                            if (!itemsSeen) { s.Items.Clear(); itemsSeen = true; }
                            int sep = v.IndexOf('\u001F');
                            s.Items.Add(sep < 0 ? new FieldItem { Label = v } : new FieldItem { Label = v.Substring(0, sep), Value = v.Substring(sep + 1) });
                            break;
                        }
                        case "noitems": if (!itemsSeen) { s.Items.Clear(); itemsSeen = true; } break;
                        // v1.0 format
                        case "field0": case "field1": case "field2": case "field3":
                            if (!itemsSeen) s.Items[key[5] - '0'].Value = v;
                            break;
                        case "color": if (v.Length == 7 && v[0] == '#') s.Colors.Add(v); break;
                        case "timer":
                        {
                            var p = v.Split(new[] { '|' }, 5);
                            if (p.Length >= 3 && long.TryParse(p[0], out long a) && long.TryParse(p[1], out long b))
                            {
                                if (p.Length == 5 && int.TryParse(p[2], out int kind))
                                    s.Timers.Add(new TimerItem { Start = new DateTime(a), End = new DateTime(b), Kind = kind, NoteId = p[3].Length > 0 ? p[3] : null, Label = p[4] });
                                else
                                    s.Timers.Add(new TimerItem { Start = new DateTime(a), End = new DateTime(b), Label = v.Split(new[] { '|' }, 3)[2] });
                            }
                            break;
                        }
                        case "noteremind": int.TryParse(v, out s.NoteRemind); break;
                        case "pagekeys": { string pk = MigratePageKeys(v.Trim().ToUpperInvariant()); if (ValidPageKeys(pk)) s.PageKeys = pk; break; }
                        case "pomofocus": int.TryParse(v, out s.PomoFocus); break;
                        case "pomoshort": int.TryParse(v, out s.PomoShort); break;
                        case "pomolong": int.TryParse(v, out s.PomoLong); break;
                        case "pomoauto": int.TryParse(v, out s.PomoAuto); break;
                        case "pomostate": s.PomoState = v; break;
                        case "pomoday": s.PomoDay = v; break;
                        case "watergoal": int.TryParse(v, out s.WaterGoal); break;
                        case "waterglass": int.TryParse(v, out s.WaterGlass); break;
                        case "waterevery": int.TryParse(v, out s.WaterEvery); break;
                        case "waterfrom": int.TryParse(v, out s.WaterFrom); break;
                        case "waterto": int.TryParse(v, out s.WaterTo); break;
                        case "watermods": int.TryParse(v, out s.WaterMods); break;
                        case "watervk": int.TryParse(v, out s.WaterVk); break;
                        case "timersound": int.TryParse(v, out s.TimerSound); break;
                        case "recsys": s.RecSys = v == "1"; break;
                        case "recmic": s.RecMic = v == "1"; break;
                        case "videokeep": int.TryParse(v, out s.VideoKeepDays); break;
                    }
                }
            }
            catch { }
            if (s.Scale < MinScale || s.Scale > MaxScale) s.Scale = 1.0;
            if (s.PanelW < MinPW || s.PanelW > MaxPW) s.PanelW = 740;
            if (s.PanelH < MinPH || s.PanelH > MaxPH) s.PanelH = 400;
            if (s.BarLen < MinBL || s.BarLen > MaxBL) s.BarLen = 72;
            if (s.BarThick < MinBT || s.BarThick > MaxBT) s.BarThick = 5;
            if (s.Edge < 0 || s.Edge > 3) s.Edge = 1;
            if (s.Pos < 0 || s.Pos > 1) s.Pos = 0.5;
            if (s.KeepDays < 0) s.KeepDays = 0;
            if (s.NoteRemind < 0 || s.NoteRemind > 2) s.NoteRemind = 1;
            if (s.TimerSound < 0 || s.TimerSound >= Sounds.Count) s.TimerSound = 1;
            if (s.VideoKeepDays < 0) s.VideoKeepDays = 30;
            if (s.PomoFocus < 5 || s.PomoFocus > 90) s.PomoFocus = 25;
            if (s.PomoShort < 1 || s.PomoShort > 30) s.PomoShort = 5;
            if (s.PomoLong < 5 || s.PomoLong > 60) s.PomoLong = 15;
            if (s.PomoAuto < 0 || s.PomoAuto > 2) s.PomoAuto = 1;
            if (s.WaterGlass < MinGlass || s.WaterGlass > MaxGlass) s.WaterGlass = 250;
            if (s.WaterGoal < MinGoal || s.WaterGoal > MaxGoal) s.WaterGoal = 2000;
            if (s.WaterEvery < 0 || s.WaterEvery > 240) s.WaterEvery = 60;
            if (s.WaterFrom < 0 || s.WaterFrom > 23) s.WaterFrom = 9;
            if (s.WaterTo < 1 || s.WaterTo > 24 || s.WaterTo <= s.WaterFrom) { s.WaterFrom = 9; s.WaterTo = 21; }
            return s;
        }

        static string Clean(string s) => (s ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\u001F", " ");

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var inv = CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                sb.Append("scale=").AppendLine(Scale.ToString(inv));
                sb.Append("panelw=").AppendLine(PanelW.ToString(inv));
                sb.Append("panelh=").AppendLine(PanelH.ToString(inv));
                sb.Append("barlen=").AppendLine(BarLen.ToString(inv));
                sb.Append("barthick=").AppendLine(BarThick.ToString(inv));
                sb.Append("edge=").AppendLine(Edge.ToString());
                sb.Append("monitor=").AppendLine(Monitor ?? "");
                sb.Append("pos=").AppendLine(Pos.ToString(inv));
                sb.Append("lang=").AppendLine(Lang);
                sb.Append("hotmods=").AppendLine(HotMods.ToString());
                sb.Append("hotvk=").AppendLine(HotVk.ToString());
                sb.Append("openmods=").AppendLine(OpenMods.ToString());
                sb.Append("openvk=").AppendLine(OpenVk.ToString());
                sb.Append("showresult=").AppendLine(ShowResult ? "1" : "0");
                sb.Append("hidebar=").AppendLine(HideBar ? "1" : "0");
                sb.Append("autoupdate=").AppendLine(AutoUpdate ? "1" : "0");
                sb.Append("updatechecked=").AppendLine(UpdateChecked.ToString());
                sb.Append("keepdays=").AppendLine(KeepDays.ToString());
                if (Items.Count == 0) sb.AppendLine("noitems=1");
                foreach (var it in Items) sb.Append("item=").Append(Clean(it.Label)).Append('\u001F').AppendLine(Clean(it.Value));
                foreach (var c in Colors) sb.Append("color=").AppendLine(c);
                foreach (var t in Timers) sb.Append("timer=").Append(t.Start.Ticks).Append('|').Append(t.End.Ticks).Append('|').Append(t.Kind).Append('|').Append(t.NoteId ?? "").Append('|').AppendLine(Clean(t.Label).Replace("|", "/"));
                sb.Append("noteremind=").AppendLine(NoteRemind.ToString());
                sb.Append("pagekeys=").AppendLine(PageKeys);
                sb.Append("timersound=").AppendLine(TimerSound.ToString());
                sb.Append("recsys=").AppendLine(RecSys ? "1" : "0");
                sb.Append("recmic=").AppendLine(RecMic ? "1" : "0");
                sb.Append("videokeep=").AppendLine(VideoKeepDays.ToString());
                sb.Append("pomofocus=").AppendLine(PomoFocus.ToString());
                sb.Append("pomoshort=").AppendLine(PomoShort.ToString());
                sb.Append("pomolong=").AppendLine(PomoLong.ToString());
                sb.Append("pomoauto=").AppendLine(PomoAuto.ToString());
                sb.Append("pomostate=").AppendLine(Clean(PomoState));
                sb.Append("pomoday=").AppendLine(Clean(PomoDay));
                sb.Append("watergoal=").AppendLine(WaterGoal.ToString());
                sb.Append("waterglass=").AppendLine(WaterGlass.ToString());
                sb.Append("waterevery=").AppendLine(WaterEvery.ToString());
                sb.Append("waterfrom=").AppendLine(WaterFrom.ToString());
                sb.Append("waterto=").AppendLine(WaterTo.ToString());
                sb.Append("watermods=").AppendLine(WaterMods.ToString());
                sb.Append("watervk=").AppendLine(WaterVk.ToString());
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        public static string LoadNote()
        {
            try { return File.Exists(NotePath) ? File.ReadAllText(NotePath, Encoding.UTF8) : ""; } catch { return ""; }
        }

        public static void SaveNote(string text)
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(NotePath, text ?? "", new UTF8Encoding(false)); } catch { }
        }

        public string HotkeyText() => HotVk == 0 ? "AltGr" : KeyText(HotMods, HotVk);
        public string OpenKeyText() => OpenVk == 0 ? "Alt + AltGr" : KeyText(OpenMods, OpenVk);
        public string WaterKeyText() => WaterVk == 0 ? L("Off", "Выкл.") : KeyText(WaterMods, WaterVk);

        public static string KeyText(int mods, int vk)
        {
            var sb = new StringBuilder();
            if ((mods & 16) != 0) sb.Append("AltGr + ");
            if ((mods & 8) != 0) sb.Append("Win + ");
            if ((mods & 2) != 0) sb.Append("Ctrl + ");
            if ((mods & 1) != 0) sb.Append("Alt + ");
            if ((mods & 4) != 0) sb.Append("Shift + ");
            sb.Append(KeyName(vk));
            return sb.ToString();
        }

        static string KeyName(int vk)
        {
            var k = (Keys)vk;
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60);
            switch (k)
            {
                case Keys.Snapshot: return "PrtSc";
                case Keys.OemMinus: return "-";
                case Keys.Oemplus: return "=";
                case Keys.Oemtilde: return "`";
                case Keys.OemOpenBrackets: return "[";
                case Keys.Oem6: return "]";
                case Keys.Oem1: return ";";
                case Keys.Oem7: return "'";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemQuestion: return "/";
                case Keys.Oem5: return "\\";
                case Keys.Space: return "Space";
                case Keys.Pause: return "Pause";
                case Keys.Scroll: return "ScrLk";
                case Keys.Insert: return "Ins";
            }
            return k.ToString();
        }
    }

    static class AutoStart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool Enabled
        {
            get
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k?.GetValue("Shade") is string; }
                catch { return false; }
            }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    {
                        if (value) k.SetValue("Shade", "\"" + Application.ExecutablePath + "\"");
                        else k.DeleteValue("Shade", false);
                    }
                }
                catch { }
            }
        }
    }
}
