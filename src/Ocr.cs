using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace Shade
{
    /// <summary>
    /// Text from a screenshot, read by the OCR built into Windows (Windows.Media.Ocr): offline, nothing
    /// extra to ship. Windows has a recognizer only for the languages installed in it.
    ///
    /// Russian and English are read by both engines and merged word by word. The Russian engine reads a
    /// Latin word made only of look-alike letters ("Open", "copy") as Cyrillic ("Ореп", "сору"): it looks
    /// right, but search and links break. The English engine turns Cyrillic into nonsense ("OTUéT").
    /// So each word comes from the engine of its own script; a word that could be either follows the
    /// words around it.
    /// </summary>
    static class Ocr
    {
        public enum Status { Ok, Empty, NoLanguage, Failed }

        public sealed class Result
        {
            public readonly Status Status;
            public readonly string Text;
            public Result(Status s, string text = null) { Status = s; Text = text; }
        }

        /// <summary>Recognizes on a worker thread. The caller must not touch <paramref name="bmp"/> until the task ends.</summary>
        public static Task<Result> ReadAsync(Bitmap bmp) => Task.Run(() =>
        {
            try { return Read(bmp); }
            catch { return new Result(Status.Failed); }
        });

        static Result Read(Bitmap bmp)
        {
            if (!PickEngines(out var cyr, out var lat)) return new Result(Status.NoLanguage);
            using (var sb = Prepare(bmp))
            {
                var a = cyr != null ? Run(cyr, sb) : null;
                var b = lat != null ? Run(lat, sb) : null;
                string text = (a != null ? Merge(a, b) : Plain(b)).Trim();
                return text.Length > 0 ? new Result(Status.Ok, text) : new Result(Status.Empty);
            }
        }

        // ───────────────────────────── engines ─────────────────────────────

        static readonly string[] CyrTags = { "ru", "uk", "be", "bg", "kk", "mk", "sr-Cyrl" };

        static bool IsCyrTag(string tag)
        {
            foreach (var c in CyrTags)
                if (tag.Equals(c, StringComparison.OrdinalIgnoreCase) || tag.StartsWith(c + "-", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// One Cyrillic and one Latin-script engine when both are installed (the user's own language
        /// first), otherwise whichever exists. False when Windows has no recognizer at all.
        /// </summary>
        static bool PickEngines(out OcrEngine cyr, out OcrEngine lat)
        {
            cyr = lat = null;
            var tags = new List<string>();
            foreach (var l in OcrEngine.AvailableRecognizerLanguages) tags.Add(l.LanguageTag);
            string mine = OcrEngine.TryCreateFromUserProfileLanguages()?.RecognizerLanguage?.LanguageTag;

            string cyrTag = mine != null && IsCyrTag(mine) ? mine : tags.Find(IsCyrTag);
            string latTag = mine != null && !IsCyrTag(mine) ? mine
                : tags.Find(t => t.StartsWith("en", StringComparison.OrdinalIgnoreCase)) ?? tags.Find(t => !IsCyrTag(t));

            if (cyrTag != null) cyr = OcrEngine.TryCreateFromLanguage(new Language(cyrTag));
            if (latTag != null) lat = OcrEngine.TryCreateFromLanguage(new Language(latTag));
            return cyr != null || lat != null;
        }

        /// <summary>
        /// The picture the engines read: twice the size (small screen text reads far better), with a
        /// margin of the edge colour so letters touching the selection edge are not lost.
        /// </summary>
        static SoftwareBitmap Prepare(Bitmap src)
        {
            const int pad = 16;
            const double maxPixels = 12e6; // keeps the 32-bit process comfortable on large screens
            double k = Math.Min(2, Math.Sqrt(maxPixels / ((double)src.Width * src.Height)));
            k = Math.Max(1, k);
            k = Math.Min(k, (OcrEngine.MaxImageDimension - 2.0 * pad) / Math.Max(src.Width, src.Height));
            int iw = Math.Max(1, (int)Math.Round(src.Width * k)), ih = Math.Max(1, (int)Math.Round(src.Height * k));
            int w = iw + 2 * pad, h = ih + 2 * pad;

            using (var big = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(big))
                using (var ia = new ImageAttributes())
                {
                    g.Clear(src.GetPixel(0, 0));
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    ia.SetWrapMode(WrapMode.TileFlipXY); // no dark fringe from beyond the edge
                    g.DrawImage(src, new Rectangle(pad, pad, iw, ih), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
                var d = big.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var bytes = new byte[w * h * 4];
                    for (int y = 0; y < h; y++) Marshal.Copy(d.Scan0 + y * d.Stride, bytes, y * w * 4, w * 4);
                    return SoftwareBitmap.CreateCopyFromBuffer(CryptographicBuffer.CreateFromByteArray(bytes), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
                }
                finally { big.UnlockBits(d); }
            }
        }

        sealed class Word
        {
            public string Text;
            public RectangleF R;
            public bool Touched; // overlaps a word of the other engine
        }

        sealed class Line
        {
            public string Text;
            public readonly List<Word> Words = new List<Word>();
        }

        static List<Line> Run(OcrEngine engine, SoftwareBitmap sb)
        {
            var res = Wait(engine.RecognizeAsync(sb));
            var lines = new List<Line>();
            foreach (var l in res.Lines)
            {
                var line = new Line { Text = l.Text };
                foreach (var w in l.Words)
                {
                    var r = w.BoundingRect;
                    line.Words.Add(new Word { Text = w.Text, R = new RectangleF((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height) });
                }
                if (line.Words.Count > 0) lines.Add(line);
            }
            return lines;
        }

        /// <summary>Blocks this worker thread until the operation ends; GetResults throws if it failed.</summary>
        static T Wait<T>(IAsyncOperation<T> op)
        {
            using (var done = new ManualResetEventSlim())
            {
                op.Completed = (o, s) => done.Set(); // runs at once if the operation has already ended
                done.Wait();
                return op.GetResults();
            }
        }

        static string Plain(List<Line> lines)
        {
            var sb = new StringBuilder();
            foreach (var l in lines) sb.Append(l.Text).Append("\r\n");
            return sb.ToString();
        }

        // ───────────────────────────── merging ─────────────────────────────

        enum Kind { None, Lat, Cyr, Either }

        sealed class Pick
        {
            public Word W;
            public Kind K;
            public string Out;   // the text when the word is what it seems
            public string Latin; // for Either: the Latin reading
        }

        static string Merge(List<Line> cyr, List<Line> lat)
        {
            var latWords = new List<Word>();
            if (lat != null) foreach (var l in lat) latWords.AddRange(l.Words);

            var rows = new List<List<Pick>>();
            int allLat = 0, allCyr = 0;
            foreach (var line in cyr)
            {
                var row = new List<Pick>();
                foreach (var w in line.Words)
                {
                    var p = Classify(w, latWords);
                    if (p.K == Kind.Lat) allLat++; else if (p.K == Kind.Cyr) allCyr++;
                    row.Add(p);
                }
                rows.Add(row);
            }
            // no Cyrillic anywhere: the Latin engine's own reading is the best one
            if (lat != null && allCyr == 0) return Plain(lat);

            // words only the Latin engine found
            if (lat != null)
                foreach (var line in lat)
                {
                    List<Pick> fresh = null;
                    foreach (var w in line.Words)
                    {
                        if (w.Touched) continue;
                        var p = new Pick { W = w, K = Kind.Lat, Out = w.Text };
                        var home = RowFor(rows, w.R);
                        if (home != null) home.Add(p);
                        else (fresh ?? (fresh = new List<Pick>())).Add(p);
                    }
                    if (fresh != null) InsertRow(rows, fresh);
                }

            var sb = new StringBuilder();
            foreach (var row in rows)
            {
                row.Sort((x, y) => x.W.R.X.CompareTo(y.W.R.X));
                int nLat = 0, nCyr = 0;
                foreach (var p in row) { if (p.K == Kind.Lat) nLat++; else if (p.K == Kind.Cyr) nCyr++; }
                // a word that could be either follows its line, then the whole text; Latin when still unsure
                bool latinLine = nLat != nCyr ? nLat > nCyr : allLat != allCyr ? allLat > allCyr : true;
                for (int i = 0; i < row.Count; i++)
                {
                    var p = row[i];
                    string s = p.Out;
                    if (p.K == Kind.Either)
                    {
                        // a capitalized word inside a sentence is a name: in a Russian line that is
                        // usually an English one ("Нажмите Open")
                        bool latin = latinLine || (i > 0 && IsTitleCase(p.W.Text) && !EndsSentence(row[i - 1].Out));
                        s = latin ? p.Latin : p.W.Text;
                    }
                    if (i > 0) sb.Append(' ');
                    sb.Append(s);
                }
                sb.Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>Which script a word of the Cyrillic engine really is in, given the Latin engine's reading of the same spot.</summary>
        static Pick Classify(Word w, List<Word> latWords)
        {
            var p = new Pick { W = w, Out = w.Text };
            string e = Cover(w, latWords);
            bool hasCyr = false, hasLat = false;
            foreach (char c in w.Text) { if (IsCyr(c)) hasCyr = true; else if (IsLatin(c)) hasLat = true; }
            if (!hasCyr)
            {
                if (hasLat) { p.K = Kind.Lat; if (e != null) p.Out = Better(w.Text, e); } // the Latin engine reads Latin better
                return p; // digits and punctuation stay as read
            }
            // both engines saw the same shapes ("Ореп" / "Open", "КХ-7З4О" / "KX-7340")
            bool same = e != null && IsPlain(e) && Close(Shape(w.Text), Shape(e));
            // letters followed by digits make a code, and codes are Latin
            if (same && LetterThenDigit(w.Text)) { p.K = Kind.Lat; p.Out = e; return p; }
            string t = ToLatin(w.Text);
            if (t == null || IsRussianLetter(w.Text)) p.K = Kind.Cyr; // has a letter Latin cannot look like
            else if (e == null) { p.K = Kind.Either; p.Latin = t; }
            else if (same) { p.K = Kind.Either; p.Latin = Better(t, e); }
            else p.K = Kind.Cyr;                                      // the Latin engine saw something else: real Cyrillic
            return p;
        }

        /// <summary>
        /// Of two Latin readings, the Latin engine's, unless they differ only where digits and letters
        /// look alike: then the one that mixes them less ("OK", not "0K").
        /// </summary>
        static string Better(string mine, string theirs)
        {
            if (Shape(mine) != Shape(theirs)) return theirs;
            return Mixes(mine) < Mixes(theirs) ? mine : theirs;
        }

        static int Mixes(string s)
        {
            int n = 0;
            for (int i = 1; i < s.Length; i++)
                if ((char.IsDigit(s[i - 1]) && char.IsLetter(s[i])) || (char.IsLetter(s[i - 1]) && char.IsDigit(s[i]))) n++;
            return n;
        }

        /// <summary>The Latin engine's words that lie inside this word, as one string, or null when they don't cover it.</summary>
        static string Cover(Word w, List<Word> latWords)
        {
            List<Word> hit = null;
            RectangleF u = RectangleF.Empty;
            foreach (var e in latWords)
            {
                float i = Area(RectangleF.Intersect(e.R, w.R)), ea = Area(e.R);
                if (i <= 0 || ea <= 0) continue;
                if (i >= 0.3f * ea) e.Touched = true;
                if (i < 0.6f * ea) continue;
                if (hit == null) { hit = new List<Word>(); u = e.R; } else u = RectangleF.Union(u, e.R);
                hit.Add(e);
            }
            if (hit == null) return null;
            float inter = Area(RectangleF.Intersect(u, w.R));
            float union = Area(u) + Area(w.R) - inter;
            if (union <= 0 || inter / union < 0.5f) return null;
            hit.Sort((x, y) => x.R.X.CompareTo(y.R.X));
            var sb = new StringBuilder();
            foreach (var h in hit) { if (sb.Length > 0) sb.Append(' '); sb.Append(h.Text); }
            return sb.ToString();
        }

        static List<Pick> RowFor(List<List<Pick>> rows, RectangleF r)
        {
            List<Pick> best = null;
            float bestGap = float.MaxValue;
            foreach (var row in rows)
            {
                if (row.Count == 0) continue;
                var lr = Bounds(row);
                float ov = Math.Min(lr.Bottom, r.Bottom) - Math.Max(lr.Top, r.Top);
                if (ov < 0.5f * Math.Min(lr.Height, r.Height)) continue;
                float gap = r.Left > lr.Right ? r.Left - lr.Right : lr.Left > r.Right ? lr.Left - r.Right : 0;
                if (gap > 3 * lr.Height || gap >= bestGap) continue;
                bestGap = gap; best = row;
            }
            return best;
        }

        static void InsertRow(List<List<Pick>> rows, List<Pick> fresh)
        {
            float top = Bounds(fresh).Top;
            int at = rows.FindIndex(r => r.Count > 0 && Bounds(r).Top > top);
            if (at < 0) rows.Add(fresh); else rows.Insert(at, fresh);
        }

        static RectangleF Bounds(List<Pick> row)
        {
            var r = row[0].W.R;
            for (int i = 1; i < row.Count; i++) r = RectangleF.Union(r, row[i].W.R);
            return r;
        }

        static float Area(RectangleF r) => r.Width <= 0 || r.Height <= 0 ? 0 : r.Width * r.Height;

        // ───────────────────────────── letters ─────────────────────────────

        // Cyrillic letters the Russian engine puts in place of Latin ones, and those Latin letters
        const string CyrLook = "аеорсухпгиіјѕАВЕКМНОРСТУХІЈЅ";
        const string LatLook = "aeopcyxnruijsABEKMHOPCTYXIJS";

        static bool IsCyr(char c) => c >= 'Ѐ' && c <= 'ӿ';
        static bool IsLatin(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= 'À' && c <= 'ɏ' && char.IsLetter(c));

        /// <summary>The word in Latin look-alikes, or null if a letter has none.</summary>
        static string ToLatin(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (!IsCyr(c)) { sb.Append(c); continue; }
                int i = CyrLook.IndexOf(c);
                if (i < 0) return null;
                sb.Append(LatLook[i]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// The word as shapes, for comparing what the two engines saw: Cyrillic look-alikes become Latin,
        /// and the digits the engines mix up with letters fold together (0/O, 3/З, 1/l/I). Case is kept.
        /// </summary>
        static string Shape(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                int i = CyrLook.IndexOf(c);
                char m = i >= 0 ? LatLook[i] : c;
                switch (m)
                {
                    case '0': m = 'O'; break;
                    case 'З': case 'з': m = '3'; break;
                    case '1': case 'I': case '|': m = 'l'; break;
                }
                sb.Append(m);
            }
            return sb.ToString();
        }

        /// <summary>A reading of the Latin engine that is real Latin, not its version of Cyrillic ("OTUéT", "KBapTan•").</summary>
        static bool IsPlain(string s)
        {
            foreach (char c in s)
                if (c >= 0x80 && "«»—–…’“”".IndexOf(c) < 0) return false;
            return true;
        }

        static bool LetterThenDigit(string s)
        {
            bool letter = false;
            foreach (char c in s)
            {
                if (char.IsLetter(c)) letter = true;
                else if (char.IsDigit(c) && letter) return true;
            }
            return false;
        }

        /// <summary>"и", "с", "о", "у" on their own are Russian words; as Latin letters they would hardly stand alone.</summary>
        static bool IsRussianLetter(string s)
        {
            char only = '\0';
            foreach (char c in s)
            {
                if (!char.IsLetter(c)) continue;
                if (only != '\0') return false;
                only = c;
            }
            return only != '\0' && "иИсСоОуУ".IndexOf(only) >= 0;
        }

        /// <summary>Same word, allowing a misread letter in longer words. Case counts: "KaK" is not "как".</summary>
        static bool Close(string a, string b)
        {
            int n = Math.Max(a.Length, b.Length);
            if (n <= 3) return a == b;
            if (Math.Abs(a.Length - b.Length) > n / 4) return false;
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                var t = prev; prev = cur; cur = t;
            }
            return prev[b.Length] <= n / 4;
        }

        static bool IsTitleCase(string s)
        {
            int letters = 0;
            foreach (char c in s)
            {
                if (!char.IsLetter(c)) continue;
                if (letters == 0 ? !char.IsUpper(c) : !char.IsLower(c)) return false;
                letters++;
            }
            return letters >= 2;
        }

        static bool EndsSentence(string s)
        {
            if (string.IsNullOrEmpty(s)) return true;
            char c = s[s.Length - 1];
            return c == '.' || c == '!' || c == '?' || c == ':' || c == '…' || c == '—' || c == '-';
        }
    }
}
