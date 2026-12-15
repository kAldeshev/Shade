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
    /// Updates from GitHub Releases: reads the latest release, downloads its installer and its
    /// signature (.sig), checks the file against the SHA-256 digest GitHub publishes and the
    /// signature against a public key built into Shade (UpdateKey), then runs it. Without the
    /// release key's signature nothing is installed, even if the GitHub account is compromised.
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
        /// <summary>Why the last step failed: "net", "checksum", "signature" or "other".</summary>
        public string Error { get; private set; }
        /// <summary>This process is the copy the installer manages, so it can update itself.</summary>
        public bool CanInstall { get; }
        public event Action Changed;

        string _url, _sha, _sigUrl, _file;
        byte[] _sig;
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

            _url = _sha = _sigUrl = null;
            string setupName = null;
            var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetValue("assets", out var a) && a is IEnumerable assets)
                foreach (var o in assets)
                {
                    if (!(o is Dictionary<string, object> asset)) continue;
                    string name = asset.TryGetValue("name", out var n) ? n as string : null;
                    string url = asset.TryGetValue("browser_download_url", out var u) ? u as string : null;
                    // only this repository's own release files
                    if (name == null || url == null || !url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) continue;
                    links[name] = url;
                    if (_url != null || !name.StartsWith("Shade-Setup-", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    // and only an installer with a published checksum
                    string digest = asset.TryGetValue("digest", out var d) ? d as string : null;
                    if (digest == null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) || digest.Length != 7 + 64) continue;
                    _url = url; _sha = digest.Substring(7).ToLowerInvariant(); setupName = name;
                }
            if (_url == null) throw new InvalidDataException("The release has no verified installer.");
            links.TryGetValue(setupName + ".sig", out _sigUrl);
            if (_sigUrl == null && CanInstall) { Error = "signature"; Set(St.Failed); return; }   // unsigned: never installed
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
            _sig = null;
            Set(St.Downloading);
            // the signature first (a few hundred bytes), then the installer
            var sc = _wc = Client();
            sc.DownloadStringCompleted += (s, e) =>
            {
                if (sc != _wc) return;
                Done();
                if (e.Cancelled || e.Error != null) { Discard(); Fail(e.Error); return; }
                try { string t = e.Result.Trim(); _sig = t.Length <= 2048 ? Convert.FromBase64String(t) : null; } catch { _sig = null; }
                if (_sig == null) { Discard(); Error = "signature"; Set(St.Failed); return; }
                DownloadInstaller();
            };
            Watch();
            sc.DownloadStringAsync(new Uri(_sigUrl));
        }

        void DownloadInstaller()
        {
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
                string hash = Sha256Hex(_file);
                if (hash == null || hash != _sha) { Discard(); Error = "checksum"; Set(St.Failed); return; }
                if (!SignatureValid(Text(Latest), hash, _sig)) { Discard(); Error = "signature"; Set(St.Failed); return; }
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

        static string Sha256Hex(string file)
        {
            try
            {
                using (var sha = SHA256.Create())
                using (var fs = File.OpenRead(file))
                {
                    var sb = new StringBuilder(64);
                    foreach (byte b in sha.ComputeHash(fs)) sb.Append(b.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return null; }
        }

        /// <summary>
        /// The release signature: RSA-PSS / SHA-256 over "Shade-Setup\n&lt;version&gt;\n&lt;sha256 hex&gt;"
        /// (installer\signing.ps1). Binding the version stops an old signed installer from being
        /// passed off as a newer release.
        /// </summary>
        public static bool SignatureValid(string version, string sha256hex, byte[] sig)
        {
            if (sig == null || sig.Length == 0 || string.IsNullOrEmpty(version) || string.IsNullOrEmpty(sha256hex)) return false;
            byte[] msg = Encoding.UTF8.GetBytes("Shade-Setup\n" + version + "\n" + sha256hex);
            foreach (string key in UpdateKey.Keys)
            {
                try
                {
                    using (var rsa = new RSACng())
                    {
                        rsa.FromXmlString(key);
                        if (rsa.KeySize >= 3072 && rsa.VerifyData(msg, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)) return true;
                    }
                }
                catch { }
            }
            return false;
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
