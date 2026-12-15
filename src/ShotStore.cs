using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Shade
{
    sealed class Shot
    {
        public string Path;
        public Bitmap Thumb;
        public TextureBrush Brush;
        public void Dispose() { Brush?.Dispose(); Brush = null; Thumb?.Dispose(); Thumb = null; }
    }

    /// <summary>
    /// The last 10 screenshots. Full images live on disk only;
    /// memory holds just small 16:9 thumbnails (~180 KB each).
    /// </summary>
    sealed class ShotStore
    {
        public const int Max = 10, TW = 288, TH = 162;
        public readonly List<Shot> Items = new List<Shot>();
        readonly Control _ui;

        public ShotStore(Control ui) { _ui = ui; }

        public static string Dir => System.IO.Path.Combine(Settings.Dir, "Shots");
        static string ThumbDir => System.IO.Path.Combine(Dir, "thumbs");
        static string ThumbOf(string p) => System.IO.Path.Combine(ThumbDir, System.IO.Path.GetFileName(p));

        public void Load()
        {
            try
            {
                Directory.CreateDirectory(ThumbDir);
                var files = Directory.GetFiles(Dir, "*.png");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                Array.Reverse(files);
                for (int i = 0; i < files.Length; i++)
                {
                    if (Items.Count >= Max) { Delete(files[i]); continue; }
                    var s = Open(files[i]);
                    if (s != null) Items.Add(s);
                }
            }
            catch { }
        }

        static Shot Open(string p)
        {
            try
            {
                string tp = ThumbOf(p);
                Bitmap th;
                if (File.Exists(tp)) th = Gfx.LoadPArgb(tp);
                else
                {
                    using (var full = Gfx.LoadPArgb(p)) th = Gfx.CoverCrop(full, TW, TH);
                    try { th.Save(tp, ImageFormat.Png); } catch { }
                }
                return new Shot { Path = p, Thumb = th };
            }
            catch { return null; }
        }

        int _saving;
        /// <summary>A screenshot is still being written to disk.</summary>
        public bool Busy => Volatile.Read(ref _saving) > 0;

        /// <summary>Takes ownership of bmp: saves it in the background, then calls done on the UI thread.</summary>
        public void Add(Bitmap bmp, Action<Shot> done)
        {
            string name = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png";
            Interlocked.Increment(ref _saving);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Shot s = null;
                try
                {
                    Directory.CreateDirectory(ThumbDir);
                    string p = System.IO.Path.Combine(Dir, name);
                    bmp.Save(p, ImageFormat.Png);
                    var th = Gfx.CoverCrop(bmp, TW, TH);
                    try { th.Save(ThumbOf(p), ImageFormat.Png); } catch { }
                    s = new Shot { Path = p, Thumb = th };
                }
                catch { }
                finally { bmp.Dispose(); Interlocked.Decrement(ref _saving); }
                try
                {
                    _ui.BeginInvoke(new Action(() =>
                    {
                        if (s != null)
                        {
                            Items.Insert(0, s);
                            while (Items.Count > Max)
                            {
                                var old = Items[Items.Count - 1];
                                Items.RemoveAt(Items.Count - 1);
                                old.Dispose();
                                Delete(old.Path);
                            }
                        }
                        done?.Invoke(s);
                    }));
                }
                catch { }
            });
        }

        static DateTime TimeOf(string path)
        {
            var n = System.IO.Path.GetFileNameWithoutExtension(path);
            if (DateTime.TryParseExact(n, "yyyyMMdd_HHmmss_fff", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var t)) return t;
            try { return File.GetLastWriteTime(path); } catch { return DateTime.Now; }
        }

        /// <summary>Deletes screenshots older than keepDays (0 = keep). Returns true if anything changed.</summary>
        public bool Prune(int keepDays)
        {
            if (keepDays <= 0) return false;
            var limit = DateTime.Now.AddDays(-keepDays);
            bool changed = false;
            for (int i = Items.Count - 1; i >= 0; i--)
                if (TimeOf(Items[i].Path) < limit) { Remove(i); changed = true; }
            return changed;
        }

        public void Remove(int i)
        {
            if (i < 0 || i >= Items.Count) return;
            var s = Items[i];
            Items.RemoveAt(i);
            s.Dispose();
            Delete(s.Path);
        }

        static void Delete(string p)
        {
            try { File.Delete(p); } catch { }
            try { File.Delete(ThumbOf(p)); } catch { }
        }
    }
}
