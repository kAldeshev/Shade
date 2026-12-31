using System;
using System.IO;
using System.Text;
using System.Threading;

namespace Shade
{
    /// <summary>
    /// Reading and writing of the small text files in the data folder. A write goes to a temporary file that
    /// then takes the place of the old one, which stays as .bak: a crash half-way never leaves a cut file.
    /// </summary>
    static class DataFile
    {
        /// <summary>
        /// The lines of the file; an empty array if there is none. Returns null when the file exists but can't be
        /// read (another program holds it): the caller must not save over it then.
        /// </summary>
        public static string[] Read(string path, bool wait = true)
        {
            for (int i = 0; ; i++)
            {
                try
                {
                    // replacing was cut off between its two renames: the previous version is what is left
                    string p = File.Exists(path) || !File.Exists(path + ".bak") ? path : path + ".bak";
                    return ReadShared(p);
                }
                catch (FileNotFoundException) { return new string[0]; }
                catch (DirectoryNotFoundException) { return new string[0]; }
                catch (Exception)
                {
                    if (!wait || i >= 9) return null;
                    Thread.Sleep(100);
                }
            }
        }

        /// <summary>The previous version of the file, or null.</summary>
        public static string[] ReadBackup(string path)
        {
            try { return ReadShared(path + ".bak"); } catch { return null; }
        }

        static string[] ReadShared(string path)
        {
            // FileShare.ReadWrite: a program that merely has the file open for writing doesn't stop us
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(fs, Encoding.UTF8))
            {
                var lines = new System.Collections.Generic.List<string>();
                string s;
                while ((s = r.ReadLine()) != null) lines.Add(s);
                return lines.ToArray();
            }
        }

        /// <summary>Some lines made no sense: keep the file as it was, since the next save will drop them.</summary>
        public static void KeepDamaged(string path)
        {
            try { File.Copy(path, path + ".damaged", true); } catch { }
        }

        public static bool Write(string path, string text)
        {
            var enc = new UTF8Encoding(false);
            string tmp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var b = enc.GetBytes(text);
                    fs.Write(b, 0, b.Length);
                    fs.Flush(true);
                }
                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", true);
                        else File.Move(tmp, path);
                        return true;
                    }
                    catch (IOException) { Thread.Sleep(50); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(50); }
                }
                // someone holds the file so that it can't be replaced; writing into it may still work
                if (File.Exists(path)) File.Copy(path, path + ".bak", true);
                File.WriteAllText(path, text, enc);
                try { File.Delete(tmp); } catch { }
                return true;
            }
            catch { return false; }
        }
    }
}
