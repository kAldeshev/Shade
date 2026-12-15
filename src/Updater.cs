using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Shade
{
    /// <summary>
    /// Updates from GitHub Releases: reads the latest release, downloads its installer,
    /// checks the file against the SHA-256 digest GitHub publishes for it, then runs it.
    /// The installer closes Shade, installs over it and starts it again (also when it fails).
    /// Only the installed copy updates itself; any other copy just opens the release page.
    /// All events arrive on the UI thread (WebClient posts to the caller's context).
    /// </summary>
    sealed class Updater
    {
        public enum St { Idle, Checking, UpToDate, Available, Downloading, Ready, Failed }

        const string Repo = "kAldeshev/Shade";
        const string LatestApi = "https://api.github.com/repos/" + Repo + "/releases/latest";
        const string DownloadPrefix = "https://github.com/" + Repo + "/releases/download/";
        public const string ReleasesPage = "https://github.com/" + Repo + "/releases/latest";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{3C975FF4-672A-4790-A694-19009E308C31}_is1";
        const int CheckTimeoutMs = 30000, StallTimeoutMs = 60000;

        public St State { get; private set; }
        public Version Current { get; }
        public Version Latest { get; private set; }
        public int Percent { get; private set; }
        /// <summary>Why the last step failed: "net", "checksum" or "other".</summary>
        public string Error { get; private set; }
        /// <summary>This process is the copy the installer manages, so it can update itself.</summary>
        public bool CanInstall { get; }
        public event Action Changed;

        string _url, _sha, _file;
        WebClient _wc;
        int _lastActivity;
        readonly System.Windows.Forms.Timer _dog = new System.Windows.Forms.Timer { Interval = 1000 };

        /// <summary>A test copy (SHADE_DIR set) never installs anything; SHADE_VERSION fakes its version.</summary>
        public static bool TestMode => Environment.GetEnvironmentVariable("SHADE_DIR") != null;

        public Updater()
        {
            var v = typeof(Updater).Assembly.GetName().Version;
            Current = new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            if (TestMode && Version.TryParse(Environment.GetEnvironmentVariable("SHADE_VERSION") ?? "", out var fake)) Current = fake;
            CanInstall = TestMode || IsInstalledCopy();
            _dog.Tick += (s, e) => Watchdog();
        }

        static bool IsInstalledCopy()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                {
                    string loc = k?.GetValue("InstallLocation") as string;
                    if (string.IsNullOrEmpty(loc)) return false;
                    string a = Path.GetFullPath(loc).TrimEnd('\\'), b = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd('\\');
                    return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        /// <summary>Removes installers left in %TEMP% by earlier updates (they can't delete themselves).</summary>
        public static void CleanTemp()
        {
            if (TestMode) return;
            try
            {
                foreach (var d in Directory.GetDirectories(Path.GetTempPath(), "Shade-update-*"))
                    try { if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d) > TimeSpan.FromMinutes(10)) Directory.Delete(d, true); } catch { }
            }
            catch { }
        }

        public static string Text(Version v) => v == null ? "" : v.ToString(3);

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var wc = new WebClient { Encoding = Encoding.UTF8 };
            wc.Headers[HttpRequestHeader.UserAgent] = "Shade-updater";
            return wc;
        }

        public void Check()
        {
            if (State == St.Checking || State == St.Downloading || State == St.Ready) return;
            Reset();
            Set(St.Checking);
            var wc = _wc = Client();
            wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            wc.DownloadStringCompleted += (s, e) =>
            {
                if (wc != _wc) return;              // superseded or timed out
                Done();
                if (e.Cancelled) { Fail(null); return; }
                if (e.Error != null) { Fail(e.Error); return; }
                try { Parse(e.Result); }
                catch (Exception ex) { Fail(ex); }
            };
            Watch();
            wc.DownloadStringAsync(new Uri(LatestApi));
        }

        void Parse(string json)
        {
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            string tag = root.TryGetValue("tag_name", out var t) ? t as string : null;
            if (tag == null || !Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) throw new InvalidDataException("No version in the release.");
            Latest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
            if (Latest <= Current) { Set(St.UpToDate); return; }

            _url = _sha = null;
            if (root.TryGetValue("assets", out var a) && a is IEnumerable assets)
                foreach (var o in assets)
                {
                    if (!(o is Dictionary<string, object> asset)) continue;
                    string name = asset.TryGetValue("name", out var n) ? n as string : null;
                    if (name == null || !name.StartsWith("Shade-Setup-", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string url = asset.TryGetValue("browser_download_url", out var u) ? u as string : null;
                    string digest = asset.TryGetValue("digest", out var d) ? d as string : null;
                    // only this repository's own release files, and only with a published checksum
                    if (url == null || !url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) continue;
                    if (digest == null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) || digest.Length != 7 + 64) continue;
                    _url = url; _sha = digest.Substring(7).ToLowerInvariant();
                    break;
                }
            if (_url == null) throw new InvalidDataException("The release has no verified installer.");
            Set(St.Available);
        }

        /// <summary>The installed copy downloads the update; any other copy opens the release page.</summary>
        public void Download()
        {
            if (State != St.Available) return;
            if (!CanInstall)
            {
                try { Process.Start(ReleasesPage); } catch { }
                return;
            }
            Reset();
            try
            {
                // a fresh folder of our own, so nothing else can be waiting at that path
                string dir = Path.Combine(Path.GetTempPath(), "Shade-update-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                _file = Path.Combine(dir, "Shade-Setup-" + Text(Latest) + ".exe");
            }
            catch (Exception ex) { Fail(ex); return; }
            Percent = 0;
            Set(St.Downloading);
            var wc = _wc = Client();
            wc.DownloadProgressChanged += (s, e) =>
            {
                if (wc != _wc) return;
                _lastActivity = Environment.TickCount;
                if (e.ProgressPercentage != Percent) { Percent = e.ProgressPercentage; Changed?.Invoke(); }
            };
            wc.DownloadFileCompleted += (s, e) =>
            {
                if (wc != _wc) return;
                Done();
                if (e.Cancelled || e.Error != null) { Discard(); Fail(e.Error); return; }
                if (!HashMatches(_file, _sha)) { Discard(); Error = "checksum"; Set(St.Failed); return; }
                Set(St.Ready);
            };
            Watch();
            wc.DownloadFileAsync(new Uri(_url), _file);
        }

        /// <summary>Starts the verified installer. It closes Shade, updates it and starts it again.</summary>
        /// <param name="startup">Keep "start with Windows" as it is now (a silent setup would otherwise repeat the first install's choice).</param>
        public bool Install(bool startup)
        {
            if (State != St.Ready || TestMode || !CanInstall) return false;
            try
            {
                string args = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH /MERGETASKS=\"" + (startup ? "startup" : "!startup") + "\"";
                Process.Start(new ProcessStartInfo(_file, args) { UseShellExecute = false });
                return true;
            }
            catch (Exception ex) { Fail(ex); return false; }
        }

        static bool HashMatches(string file, string expected)
        {
            try
            {
                using (var sha = SHA256.Create())
                using (var fs = File.OpenRead(file))
                {
                    var sb = new StringBuilder(64);
                    foreach (byte b in sha.ComputeHash(fs)) sb.Append(b.ToString("x2"));
                    return sb.ToString() == expected;
                }
            }
            catch { return false; }
        }

        // A stalled connection never completes on its own (async WebClient has no timeout).
        void Watch() { _lastActivity = Environment.TickCount; _dog.Start(); }
        void Done() => _dog.Stop();

        void Watchdog()
        {
            int idle = Environment.TickCount - _lastActivity;
            bool stuck = State == St.Checking ? idle > CheckTimeoutMs : State == St.Downloading && idle > StallTimeoutMs;
            if (!stuck) { if (State != St.Checking && State != St.Downloading) Done(); return; }
            bool downloading = State == St.Downloading;
            Reset();                                 // its completion is ignored from now on
            if (downloading) Discard();
            Fail(null);
        }

        void Discard()
        {
            try { if (_file != null) Directory.Delete(Path.GetDirectoryName(_file), true); } catch { }
        }

        void Reset()
        {
            Done();
            var wc = _wc;
            _wc = null;
            if (wc == null) return;
            try { wc.CancelAsync(); wc.Dispose(); } catch { }
        }

        /// <param name="ex">null — timed out or cancelled</param>
        void Fail(Exception ex)
        {
            Error = ex == null || ex is WebException ? "net" : "other";
            Set(St.Failed);
        }

        void Set(St s)
        {
            State = s;
            Changed?.Invoke();
        }
    }
}
