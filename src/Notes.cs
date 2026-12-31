using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Media;
using System.Text;
using System.Text.RegularExpressions;

namespace Shade
{
    sealed class NoteItem
    {
        public string Id = NewId();
        public string Text = "";
        /// <summary>0 — no decision yet, 1 — reminder set, 2 — dismissed, 3 — done.</summary>
        public int Rem;
        public DateTime When;

        static int _seq;
        public static string NewId() => DateTime.Now.Ticks.ToString("x") + (_seq++ & 0xFFF).ToString("x");
    }

    static class NoteStore
    {
        static string FilePath => Path.Combine(Settings.Dir, "notes.txt");
        static string OldPath => Path.Combine(Settings.Dir, "note.txt");

        /// <summary>notes.txt couldn't be read; what is in it joins the list as soon as it can be (see <see cref="Save"/>).</summary>
        public static bool Unread { get; private set; }

        public static List<NoteItem> Load()
        {
            var list = Read(true);
            Unread = list == null;
            return list ?? new List<NoteItem>();
        }

        /// <summary>null — the file is there but can't be read.</summary>
        static List<NoteItem> Read(bool wait)
        {
            var list = new List<NoteItem>();
            bool old = !File.Exists(FilePath) && !File.Exists(FilePath + ".bak");
            var lines = DataFile.Read(old ? OldPath : FilePath, wait);
            if (lines == null) return null;
            if (old)
            {
                // v1.1 single note → one item per line
                foreach (var line in lines)
                    if (line.Trim().Length > 0) list.Add(new NoteItem { Text = line.Trim() });
                return list;
            }
            bool damaged = false;
            foreach (var line in lines)
            {
                if (line.Length == 0) continue;
                var p = line.Split(new[] { '\u001F' }, 4);
                if (p.Length < 4) { damaged = true; continue; }
                var n = new NoteItem { Id = p[0], Text = p[3] };
                if (int.TryParse(p[1], out int rem) && long.TryParse(p[2], out long t) && t >= 0 && t <= DateTime.MaxValue.Ticks)
                {
                    n.Rem = rem;
                    n.When = new DateTime(t);
                }
                else damaged = true;   // the reminder is lost, the text isn't
                list.Add(n);
            }
            if (damaged) DataFile.KeepDamaged(FilePath);
            return list;
        }

        /// <summary>After a failed load nothing is written until the file can be read; its notes are then added to <paramref name="list"/>.</summary>
        public static bool Save(List<NoteItem> list)
        {
            if (Unread)
            {
                var disk = Read(false);
                if (disk == null) return false;
                foreach (var n in disk) if (!list.Exists(x => x.Id == n.Id)) list.Add(n);
                Unread = false;
            }
            var sb = new StringBuilder();
            foreach (var n in list)
                sb.Append(n.Id).Append('\u001F').Append(n.Rem).Append('\u001F').Append(n.When.Ticks).Append('\u001F')
                  .AppendLine((n.Text ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\u001F", " "));
            return DataFile.Write(FilePath, sb.ToString());
        }
    }

    /// <summary>
    /// Finds a date and/or time written in plain Russian or English:
    /// "завтра в 15:00", "в пятницу вечером", "25 декабря в 10", "через 2 часа",
    /// "tomorrow 9am", "next friday at 6pm", "Dec 25 10:30", "in 20 minutes", "15.01 14:30".
    /// </summary>
    static class NaturalDate
    {
        public struct Hit
        {
            public DateTime When;
            public int S1, L1, S2, L2;      // fragments to highlight (L2 == 0 → none)
            public bool HasDate, HasTime, Relative;
        }

        const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

        const string RuMon = "январ[яь]|янв|феврал[яь]|фев|марта?|мар|апрел[яь]|апр|ма[яй]|июн[яь]|июл[яь]|августа?|авг|сентябр[яь]|сент?|октябр[яь]|окт|ноябр[яь]|ноя|декабр[яь]|дек";
        const string EnMon = "january|jan|february|feb|march|mar|april|apr|may|june|jun|july|jul|august|aug|september|sept|sep|october|oct|november|nov|december|dec";

        static readonly Regex ReRelRu = new Regex(@"\bчерез\s+(?:(\d+(?:[.,]\d+)?)\s*)?(полчаса|минут[уы]?|мин|час(?:а|ов)?|ч|д(?:ень|ня|ней)|недел[юиь]|сек(?:унд[уы]?)?)(?![\p{L}])", O);
        static readonly Regex ReRelEn = new Regex(@"\bin\s+(?:(\d+(?:\.\d+)?|an?|half\s+an)\s*)(minutes?|mins?|min|hours?|hrs?|h|days?|weeks?|seconds?|secs?|sec)\b", O);

        static readonly Regex ReIso = new Regex(@"\b(\d{4})-(\d{2})-(\d{2})\b", O);
        static readonly Regex ReNum = new Regex(@"\b(\d{1,2})[./](\d{2})(?:[./](\d{4}|\d{2}))?(?![\d.,:/])", O);
        static readonly Regex ReDayMon = new Regex(@"\b(\d{1,2})(?:st|nd|rd|th)?\s+(" + RuMon + "|" + EnMon + @")\.?(?![\p{L}])(?:\s+(\d{4}))?", O);
        static readonly Regex ReMonDay = new Regex(@"\b(" + EnMon + @")\.?\s+(\d{1,2})(?:st|nd|rd|th)?\b(?:,?\s+(\d{4}))?", O);
        static readonly Regex ReKw = new Regex(@"(?<![\p{L}])(послезавтра|сегодня|завтра|day after tomorrow|today|tonight|tomorrow)(?![\p{L}])", O);
        static readonly Regex ReWeek = new Regex(@"(?<![\p{L}])(?:(?:next|this|on|в|во|на|в\s+следующ(?:ий|ую|ее)|следующ(?:ий|ую|ее))\s+)?(monday|tuesday|wednesday|thursday|friday|saturday|sunday|tue|wed|thu|fri|понедельник|вторник|сред[ау]|четверг|пятниц[ау]|суббот[ау]|воскресенье|пн|вт|ср|чт|пт|сб|вс)(?![\p{L}])", O);

        static readonly Regex ReT1 = new Regex(@"(?<![\d.:/])(\d{1,2}):(\d{2})(?:\s*(am|pm|a\.m\.|p\.m\.))?(?![\d])", O);
        static readonly Regex ReT3 = new Regex(@"(?<![\d.:/])(\d{1,2})(?::(\d{2}))?\s*(?:час(?:а|ов)?\s+)?(утра|дня|вечера|ночи)(?![\p{L}])", O);
        static readonly Regex ReT2 = new Regex(@"(?<![\d.:/])(\d{1,2})\s*(am|pm|a\.m\.|p\.m\.)(?![\p{L}])", O);
        static readonly Regex ReT4 = new Regex(@"(?<![\p{L}])(?:в|во|к|at|by)\s+(\d{1,2})(?:\s*(?:час(?:а|ов)?|ч|h|o'clock))?(?![\d.,:/%]|\s*(?:мин|min|раз|руб|кг|kg|\$|дн|день|дня|недел|лет|год|челов|people|times|x\b))", O);
        static readonly Regex ReT5 = new Regex(@"(?<![\p{L}])(полдень|полночь|noon|midnight)(?![\p{L}])", O);
        static readonly Regex RePart = new Regex(@"(?<![\p{L}])(утром|днём|днем|вечером|ночью|morning|afternoon|evening|tonight)(?![\p{L}])", O);

        public static bool Find(string text, DateTime now, out Hit hit)
        {
            hit = new Hit();
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = PlainDigits(text);

            // relative: "через 2 часа", "in 20 minutes"
            var m = ReRelRu.Match(text);
            if (!m.Success) m = ReRelEn.Match(text);
            if (m.Success)
            {
                var span = Relative(m);
                if (span > TimeSpan.Zero)
                {
                    hit.When = now + span; hit.S1 = m.Index; hit.L1 = m.Length; hit.Relative = true;
                    return true;
                }
            }

            bool hasDate = FindDate(text, now, out DateTime date, out int ds, out int dl, out int weekday);
            bool hasTime = FindTime(text, out int hh, out int mm, out int ts, out int tl, out bool soft);
            if (hasDate && hasTime && Overlap(ds, dl, ts, tl)) hasTime = false;
            if (!hasDate && !hasTime) return false;

            DateTime when;
            if (hasDate)
            {
                if (weekday >= 0)
                {
                    int add = ((weekday - (int)now.DayOfWeek) + 7) % 7;
                    date = now.Date.AddDays(add);
                    if (add == 0 && (!hasTime || date.AddHours(hh).AddMinutes(mm) <= now)) date = date.AddDays(7);
                }
                if (hasTime) when = date.AddHours(hh).AddMinutes(mm);
                else
                {
                    when = date.AddHours(9);
                    if (when <= now && date == now.Date) when = now.AddHours(1).Date.AddHours(now.AddHours(1).Hour);
                }
            }
            else
            {
                when = now.Date.AddHours(hh).AddMinutes(mm);
                if (when <= now) when = when.AddDays(1);
            }

            hit.When = when; hit.HasDate = hasDate; hit.HasTime = hasTime;
            if (hasDate && hasTime)
            {
                if (ds <= ts) { hit.S1 = ds; hit.L1 = dl; hit.S2 = ts; hit.L2 = tl; }
                else { hit.S1 = ts; hit.L1 = tl; hit.S2 = ds; hit.L2 = dl; }
                MergeIfAdjacent(text, ref hit);
            }
            else if (hasDate) { hit.S1 = ds; hit.L1 = dl; }
            else { hit.S1 = ts; hit.L1 = tl; }
            return true;
        }

        static bool Overlap(int a, int al, int b, int bl) => a < b + bl && b < a + al;

        static void MergeIfAdjacent(string text, ref Hit h)
        {
            int gapStart = h.S1 + h.L1, gapLen = h.S2 - gapStart;
            if (gapLen < 0 || gapLen > 6) return;
            string gap = text.Substring(gapStart, gapLen).Trim().Trim(',').Trim().ToLowerInvariant();
            if (gap.Length == 0 || gap == "в" || gap == "во" || gap == "at" || gap == "к" || gap == "by")
            {
                h.L1 = h.S2 + h.L2 - h.S1; h.S2 = 0; h.L2 = 0;
            }
        }

        static TimeSpan Relative(Match m)
        {
            string n = m.Groups[1].Value.Replace(',', '.').ToLowerInvariant();
            string u = m.Groups[2].Value.ToLowerInvariant();
            double v = 1;
            if (n.Length > 0 && !double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                if (char.IsDigit(n[0])) return TimeSpan.Zero;   // more digits than a double holds
                v = n.StartsWith("half") ? 0.5 : 1;
            }
            if (u == "полчаса") return TimeSpan.FromMinutes(30);
            if (u.StartsWith("сек") || u.StartsWith("sec")) return Span(v, 1);
            if (u.StartsWith("мин") || u.StartsWith("min")) return Span(v, 60);
            if (u.StartsWith("ч") || u.StartsWith("h")) return Span(v, 3600);
            if (u.StartsWith("д") || u.StartsWith("day")) return Span(v, 86400);
            if (u.StartsWith("нед") || u.StartsWith("week")) return Span(v, 7 * 86400);
            return TimeSpan.Zero;
        }

        /// <summary>Zero when it is 10 years or more: TimeSpan and DateTime throw on what doesn't fit.</summary>
        static TimeSpan Span(double v, double unitSeconds)
        {
            double s = v * unitSeconds;
            return s >= 0 && s < 3660.0 * 86400 ? TimeSpan.FromSeconds(s) : TimeSpan.Zero;
        }

        /// <summary>\d also matches digits of other scripts, which int.Parse rejects. The length stays the same.</summary>
        static string PlainDigits(string s)
        {
            StringBuilder sb = null;
            for (int i = 0; i < s.Length; i++)
                if (s[i] > '9' && char.IsDigit(s[i])) (sb ?? (sb = new StringBuilder(s)))[i] = (char)('0' + (int)char.GetNumericValue(s[i]));
            return sb == null ? s : sb.ToString();
        }

        static readonly Regex ReDur = new Regex(
            @"^(\d+(?:[.,]\d+)?)\s*(h|hr|hrs|hours?|ч|час|часа|часов|m|min|mins|minutes?|м|мин|минут|минуты|минута|s|sec|secs|seconds?|с|сек|секунд|секунды)?(?=\s|$)\s*(.*)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>"25 tea", "1.5 h", "30s": a length from a second to a week, minutes unless a unit is given.</summary>
        public static bool Duration(string s, out TimeSpan d, out string label)
        {
            d = TimeSpan.Zero; label = null;
            var m = ReDur.Match(PlainDigits(s));
            if (!m.Success) return false;
            if (!double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return false;
            string u = m.Groups[2].Value.ToLowerInvariant();
            d = Span(v, u.StartsWith("h") || u.StartsWith("ч") ? 3600 : u.StartsWith("s") || u.StartsWith("с") ? 1 : 60);
            label = s.Substring(m.Groups[3].Index, m.Groups[3].Length);
            return d.TotalSeconds >= 1 && d.TotalDays < 7;
        }

        /// <summary>Both texts name the date in the same words (or neither names one), so an edit left it alone.</summary>
        public static bool SameDate(string a, string b, DateTime now)
        {
            bool ha = Find(a, now, out var x), hb = Find(b, now, out var y);
            if (ha != hb) return false;
            return !ha || string.Equals(Words(a, x), Words(b, y), StringComparison.OrdinalIgnoreCase);
        }

        static string Words(string s, Hit h) =>
            Regex.Replace(s.Substring(h.S1, h.L1) + (h.L2 > 0 ? " " + s.Substring(h.S2, h.L2) : ""), @"[\s,]+", " ").Trim();

        static int MonthOf(string s)
        {
            s = s.ToLowerInvariant();
            string[] ru = { "янв", "фев", "мар", "апр", "ма", "июн", "июл", "авг", "сен", "окт", "ноя", "дек" };
            string[] en = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
            for (int i = 0; i < 12; i++) if (s.StartsWith(en[i])) return i + 1;
            for (int i = 0; i < 12; i++) if (s.StartsWith(ru[i])) return i + 1;
            return 0;
        }

        static bool MakeDate(int y, int mo, int d, DateTime now, bool yearGiven, out DateTime date)
        {
            date = default;
            if (y < 1 || y >= 9999 || mo < 1 || mo > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo)) return false;
            date = new DateTime(y, mo, d);
            if (!yearGiven && date < now.Date) { if (d > DateTime.DaysInMonth(y + 1, mo)) return false; date = new DateTime(y + 1, mo, d); }
            return true;
        }

        static int Year(string s, int def)
        {
            if (string.IsNullOrEmpty(s)) return def;
            int y = int.Parse(s);
            return y < 100 ? 2000 + y : y;
        }

        static bool FindDate(string text, DateTime now, out DateTime date, out int s, out int l, out int weekday)
        {
            date = now.Date; s = l = 0; weekday = -1;
            Match m;
            if ((m = ReIso.Match(text)).Success &&
                MakeDate(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), now, true, out date))
            { s = m.Index; l = m.Length; return true; }

            for (m = ReNum.Match(text); m.Success; m = m.NextMatch())
            {
                bool yg = m.Groups[3].Success && m.Groups[3].Value.Length > 0;
                if (MakeDate(Year(m.Groups[3].Value, now.Year), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value), now, yg, out date))
                { s = m.Index; l = m.Length; return true; }
            }

            if ((m = ReDayMon.Match(text)).Success)
            {
                bool yg = m.Groups[3].Success && m.Groups[3].Value.Length > 0;
                if (MakeDate(Year(m.Groups[3].Value, now.Year), MonthOf(m.Groups[2].Value), int.Parse(m.Groups[1].Value), now, yg, out date))
                { s = m.Index; l = m.Length; return true; }
            }
            if ((m = ReMonDay.Match(text)).Success)
            {
                bool yg = m.Groups[3].Success && m.Groups[3].Value.Length > 0;
                if (MakeDate(Year(m.Groups[3].Value, now.Year), MonthOf(m.Groups[1].Value), int.Parse(m.Groups[2].Value), now, yg, out date))
                { s = m.Index; l = m.Length; return true; }
            }

            if ((m = ReKw.Match(text)).Success)
            {
                string k = m.Groups[1].Value.ToLowerInvariant();
                int add = k == "послезавтра" || k == "day after tomorrow" ? 2 : k == "завтра" || k == "tomorrow" ? 1 : 0;
                date = now.Date.AddDays(add); s = m.Index; l = m.Length;
                return true;
            }

            if ((m = ReWeek.Match(text)).Success)
            {
                string w = m.Groups[1].Value.ToLowerInvariant();
                int d = -1;
                if (w.StartsWith("mon") || w.StartsWith("пон") || w == "пн") d = 1;
                else if (w.StartsWith("tue") || w.StartsWith("вто") || w == "вт") d = 2;
                else if (w.StartsWith("wed") || w.StartsWith("сре") || w == "ср") d = 3;
                else if (w.StartsWith("thu") || w.StartsWith("чет") || w == "чт") d = 4;
                else if (w.StartsWith("fri") || w.StartsWith("пят") || w == "пт") d = 5;
                else if (w.StartsWith("sat") || w.StartsWith("суб") || w == "сб") d = 6;
                else if (w.StartsWith("sun") || w.StartsWith("вос") || w == "вс") d = 0;
                if (d >= 0) { weekday = d; s = m.Index; l = m.Length; return true; }
            }
            return false;
        }

        static bool FindTime(string text, out int h, out int mi, out int s, out int l, out bool soft)
        {
            h = mi = s = l = 0; soft = false;
            Match m;
            for (m = ReT1.Match(text); m.Success; m = m.NextMatch())
            {
                h = int.Parse(m.Groups[1].Value); mi = int.Parse(m.Groups[2].Value);
                if (!AmPm(m.Groups[3].Value, ref h) || h > 23 || mi > 59) continue;
                s = m.Index; l = m.Length; return true;
            }
            if ((m = ReT3.Match(text)).Success)
            {
                h = int.Parse(m.Groups[1].Value);
                mi = m.Groups[2].Success && m.Groups[2].Value.Length > 0 ? int.Parse(m.Groups[2].Value) : 0;
                string p = m.Groups[3].Value.ToLowerInvariant();
                if (h <= 12 && mi <= 59)
                {
                    if ((p == "дня" || p == "вечера") && h < 12) h += 12;
                    if (p == "ночи" && h == 12) h = 0;
                    if (p == "утра" && h == 12) h = 0;
                    s = m.Index; l = m.Length; return true;
                }
            }
            if ((m = ReT2.Match(text)).Success)
            {
                h = int.Parse(m.Groups[1].Value); mi = 0;
                if (h >= 1 && h <= 12 && AmPm(m.Groups[2].Value, ref h)) { s = m.Index; l = m.Length; return true; }
            }
            if ((m = ReT4.Match(text)).Success)
            {
                h = int.Parse(m.Groups[1].Value); mi = 0;
                if (h <= 23)
                {
                    if (h >= 1 && h <= 7) h += 12; // "в 5", "at 6" usually mean the evening
                    s = m.Index; l = m.Length; soft = true; return true;
                }
            }
            if ((m = ReT5.Match(text)).Success)
            {
                string k = m.Groups[1].Value.ToLowerInvariant();
                h = k == "полдень" || k == "noon" ? 12 : 0; mi = 0;
                s = m.Index; l = m.Length; return true;
            }
            if ((m = RePart.Match(text)).Success)
            {
                string k = m.Groups[1].Value.ToLowerInvariant();
                h = k == "утром" || k == "morning" ? 9 : k == "днём" || k == "днем" || k == "afternoon" ? 14 : k == "ночью" ? 22 : 19;
                mi = 0; s = m.Index; l = m.Length; soft = true; return true;
            }
            return false;
        }

        static bool AmPm(string p, ref int h)
        {
            if (string.IsNullOrEmpty(p)) return true;
            if (h < 1 || h > 12) return false;
            bool pm = p.ToLowerInvariant().StartsWith("p");
            if (pm && h < 12) h += 12;
            if (!pm && h == 12) h = 0;
            return true;
        }

        /// <summary>The text without the date fragments, for a reminder title.</summary>
        public static string Strip(string text, Hit h)
        {
            var sb = new StringBuilder(text);
            if (h.L2 > 0) sb.Remove(h.S2, h.L2);
            if (h.L1 > 0) sb.Remove(h.S1, h.L1);
            string s = Regex.Replace(sb.ToString(), @"\s{2,}", " ").Trim().Trim(',', '-', '—', ':', '.').Trim();
            return s;
        }

        static CultureInfo _ru, _en;
        static CultureInfo Ci(bool ru) => ru ? (_ru ?? (_ru = new CultureInfo("ru-RU"))) : (_en ?? (_en = new CultureInfo("en-US")));

        /// <summary>"Tomorrow at 15:00", "Fri, 19 Dec at 9:00", "Сегодня в 18:30".</summary>
        public static string Human(DateTime w, DateTime now, bool ru)
        {
            string t = w.ToString("H:mm");
            if (w.Date == now.Date) return (ru ? "Сегодня в " : "Today at ") + t;
            if (w.Date == now.Date.AddDays(1)) return (ru ? "Завтра в " : "Tomorrow at ") + t;
            if (w.Date == now.Date.AddDays(-1)) return (ru ? "Вчера в " : "Yesterday at ") + t;
            string fmt = w.Year == now.Year ? (ru ? "ddd, d MMM" : "ddd, MMM d") : (ru ? "d MMM yyyy" : "MMM d, yyyy");
            string d = w.ToString(fmt, Ci(ru)).Replace(".", "");
            if (d.Length > 0) d = char.ToUpper(d[0]) + d.Substring(1);
            return d + (ru ? " в " : " at ") + t;
        }

        /// <summary>Short "date" form for list rows: "Fri 19 Dec · 15:00".</summary>
        public static string Remaining(TimeSpan t, bool ru)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            if (t.TotalDays >= 1) return (int)t.TotalDays + (ru ? " д " : " d ") + t.Hours + (ru ? " ч" : " h");
            int h = (int)t.TotalHours;
            return h > 0 ? h + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes + ":" + t.Seconds.ToString("00");
        }
    }

    /// <summary>Alert sounds for timers and reminders (Windows' own WAV files).</summary>
    static class Sounds
    {
        static readonly string[] Files = { null, "Windows Notify Calendar.wav", "Alarm01.wav", "Alarm03.wav", "Ring05.wav", "Alarm10.wav" };
        static readonly bool[] Loops = { false, false, true, true, true, true };
        public const int Count = 6;
        static SoundPlayer _p;
        static System.Windows.Forms.Timer _stop;

        public static string Name(int i, bool ru)
        {
            switch (i)
            {
                case 0: return ru ? "Без звука" : "Off";
                case 1: return ru ? "Мягкий" : "Soft";
                case 2: return ru ? "Будильник" : "Alarm";
                case 3: return ru ? "Колокол" : "Bell";
                case 4: return ru ? "Звонок" : "Ring";
                default: return ru ? "Ретро" : "Retro";
            }
        }

        /// <summary>Plays sound i; looping ones repeat until <see cref="Stop"/> or maxMs.</summary>
        public static void Play(int i, bool preview = false)
        {
            Stop();
            if (i <= 0 || i >= Files.Length) return;
            try
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", Files[i]);
                if (!File.Exists(f)) { SystemSounds.Exclamation.Play(); return; }
                _p = new SoundPlayer(f);
                if (Loops[i] && !preview) _p.PlayLooping(); else _p.Play();
                _stop = new System.Windows.Forms.Timer { Interval = preview ? 3000 : (Loops[i] ? 60000 : 15000) };
                _stop.Tick += (s, e) => Stop();
                _stop.Start();
            }
            catch { }
        }

        public static void Stop()
        {
            try { _stop?.Stop(); _stop?.Dispose(); } catch { }
            _stop = null;
            try { _p?.Stop(); _p?.Dispose(); } catch { }
            _p = null;
        }
    }
}
