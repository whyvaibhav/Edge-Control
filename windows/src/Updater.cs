// Edge Control for Windows - in-app updater (GitHub Releases, in-place exe swap, C# 5).
// Only talks to the public GitHub API; never sends machine/user identifiers.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace EdgeControl
{
    public enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Installing, Error }

    public sealed class Updater
    {
        public const string Repo = "whyvaibhav/Edge-Control";

        private const string TempName = "EdgeControl.update.tmp";
        private static readonly Regex AssetRx = new Regex(@"^Edge-Control-Windows-.*\.exe$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly Settings settings;
        private readonly Action quitApp;
        private readonly object gate = new object();     // guards the state snapshot
        private readonly object installLock = new object();

        private UpdateState state = UpdateState.Idle;
        private string latestVersion = "";
        private double progress;
        private string message = "";
        private bool checkRunning;
        private bool installRunning;

        // Info about the release found by the last successful check.
        private string assetUrl, assetDigest, assetName;
        private long assetSize;

        private Timer timer;

        // ---- internal test seams (no public / environment overrides) ----
        internal string ReleasesUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";
        internal string ExePathOverride = null;
        internal Func<string, string, bool> StartProcess = DefaultStartProcess;
        internal Action AfterVerifyHook = null;   // invoked after verification, before the swap

        public event EventHandler Changed;

        static Updater()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
            }
            catch (Exception)
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { }
            }
        }

        public Updater(Settings settings, Action quitApp)
        {
            this.settings = settings;
            this.quitApp = quitApp;
        }

        // ------------------------------------------------------------------ snapshot

        public UpdateState State { get { lock (gate) { return state; } } }
        public string LatestVersion { get { lock (gate) { return latestVersion ?? ""; } } }
        public double Progress { get { lock (gate) { return progress; } } }
        public string Message { get { lock (gate) { return message ?? ""; } } }

        public static string CurrentVersion
        {
            get
            {
                try
                {
                    Assembly asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
                    object[] attrs = asm.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                    if (attrs.Length > 0)
                    {
                        string v = ((AssemblyInformationalVersionAttribute)attrs[0]).InformationalVersion ?? "";
                        Match m = Regex.Match(v.Trim(), @"^v?(\d+(\.\d+)*)");
                        if (m.Success) return m.Groups[1].Value;
                    }
                }
                catch (Exception) { }
                return "0.0.0";
            }
        }

        private void Set(UpdateState s, string msg, double prog, bool raise)
        {
            lock (gate) { state = s; message = msg ?? ""; progress = prog; }
            if (raise) Raise();
        }

        private void Raise()
        {
            EventHandler h = Changed;
            if (h == null) return;
            foreach (Delegate d in h.GetInvocationList())
            {
                try { ((EventHandler)d)(this, EventArgs.Empty); } catch (Exception) { }
            }
        }

        // ------------------------------------------------------------------ version helpers

        internal static bool TryParseVersion(string text, out int[] core, out string pre)
        {
            core = null; pre = "";
            if (text == null) return false;
            string t = text.Trim();
            if (t.Length > 0 && (t[0] == 'v' || t[0] == 'V')) t = t.Substring(1);
            int cut = t.IndexOfAny(new char[] { '-', '+' });
            if (cut >= 0)
            {
                if (t[cut] == '-') pre = t.Substring(cut + 1);
                t = t.Substring(0, cut);
            }
            if (t.Length == 0) return false;
            string[] parts = t.Split('.');
            int[] nums = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                int n;
                if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out n)) return false;
                nums[i] = n;
            }
            core = nums;
            return true;
        }

        /// <summary>Compares two versions; null when either is not parseable.</summary>
        internal static int? Compare(string a, string b)
        {
            int[] ca, cb; string pa, pb;
            if (!TryParseVersion(a, out ca, out pa) || !TryParseVersion(b, out cb, out pb)) return null;
            int len = Math.Max(ca.Length, cb.Length);
            for (int i = 0; i < len; i++)
            {
                int x = i < ca.Length ? ca[i] : 0, y = i < cb.Length ? cb[i] : 0;
                if (x != y) return x < y ? -1 : 1;
            }
            if (pa.Length == 0 && pb.Length == 0) return 0;
            if (pa.Length > 0 && pb.Length == 0) return -1;   // 1.4.0-beta < 1.4.0
            if (pa.Length == 0 && pb.Length > 0) return 1;
            int c = string.Compare(pa, pb, StringComparison.OrdinalIgnoreCase);
            return c < 0 ? -1 : (c > 0 ? 1 : 0);
        }

        internal static bool IsNewer(string latest, string current)
        {
            int? c = Compare(latest, current);
            return c.HasValue && c.Value > 0;
        }

        // ------------------------------------------------------------------ check

        public void CheckAsync(bool userInitiated)
        {
            lock (gate)
            {
                if (checkRunning || installRunning) return;
                if (state == UpdateState.Downloading || state == UpdateState.Installing) return;
                checkRunning = true;
            }
            ThreadPool.QueueUserWorkItem(delegate { RunCheck(userInitiated); });
        }

        private void RunCheck(bool user)
        {
            UpdateState prevState; string prevMsg; double prevProg;
            lock (gate) { prevState = state; prevMsg = message; prevProg = progress; }
            try
            {
                if (user) Set(UpdateState.Checking, "Checking for updates...", 0, true);
                string json;
                string err = Download(ReleasesUrl, out json);
                if (err != null) { FailCheck(user, err, prevState, prevMsg, prevProg); return; }

                string tag, htmlUrl; List<AssetInfo> assets;
                if (!ParseRelease(json, out tag, out htmlUrl, out assets))
                {
                    FailCheck(user, "Couldn't read the release information from GitHub.", prevState, prevMsg, prevProg);
                    return;
                }
                string cur = CurrentVersion;
                AssetInfo win = null;
                foreach (AssetInfo a in assets)
                    if (a.Name != null && AssetRx.IsMatch(a.Name)) { win = a; break; }

                if (win == null)
                {
                    lock (gate) { latestVersion = tag; assetUrl = null; }
                    Set(UpdateState.UpToDate, "No Windows build in the latest release yet", 0, true);
                    return;
                }
                if (IsNewer(tag, cur))
                {
                    lock (gate)
                    {
                        latestVersion = tag; assetUrl = win.Url; assetDigest = win.Digest;
                        assetName = win.Name; assetSize = win.Size;
                    }
                    Set(UpdateState.Available, "Version " + tag + " is available", 0, true);
                }
                else
                {
                    lock (gate) { latestVersion = tag; assetUrl = null; }
                    Set(UpdateState.UpToDate, "You're up to date (v" + cur + ")", 0, true);
                }
            }
            catch (Exception ex)
            {
                FailCheck(user, "Update check failed: " + ex.Message, prevState, prevMsg, prevProg);
            }
            finally
            {
                lock (gate) { checkRunning = false; }
            }
        }

        private void FailCheck(bool user, string msg, UpdateState prevState, string prevMsg, double prevProg)
        {
            if (user) Set(UpdateState.Error, msg, 0, true);
            else Set(prevState == UpdateState.Checking || prevState == UpdateState.Error ? UpdateState.Idle : prevState,
                prevState == UpdateState.Checking || prevState == UpdateState.Error ? "" : prevMsg, prevProg, false);
        }

        private sealed class AssetInfo
        {
            public string Name, Url, Digest; public long Size;
        }

        private static bool ParseRelease(string json, out string tag, out string htmlUrl, out List<AssetInfo> assets)
        {
            tag = null; htmlUrl = null; assets = new List<AssetInfo>();
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                Dictionary<string, object> root = js.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return false;
                string t = Str(root, "tag_name");
                if (string.IsNullOrEmpty(t)) return false;
                t = t.Trim();
                if (t.Length > 0 && (t[0] == 'v' || t[0] == 'V')) t = t.Substring(1);
                tag = t;
                htmlUrl = Str(root, "html_url");
                IEnumerable arr = root.ContainsKey("assets") ? root["assets"] as IEnumerable : null;
                if (arr != null)
                {
                    foreach (object o in arr)
                    {
                        Dictionary<string, object> d = o as Dictionary<string, object>;
                        if (d == null) continue;
                        AssetInfo a = new AssetInfo();
                        a.Name = Str(d, "name");
                        a.Url = Str(d, "browser_download_url");
                        a.Digest = Str(d, "digest");
                        object sz;
                        if (d.TryGetValue("size", out sz) && sz != null)
                        {
                            try { a.Size = Convert.ToInt64(sz, System.Globalization.CultureInfo.InvariantCulture); } catch (Exception) { }
                        }
                        assets.Add(a);
                    }
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) return v as string;
            return null;
        }

        private HttpWebRequest NewRequest(string url, string accept, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "EdgeControl-Windows/" + CurrentVersion;
            req.Accept = accept;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            IWebProxy px = WebRequest.DefaultWebProxy;
            if (px != null) { try { px.Credentials = CredentialCache.DefaultCredentials; } catch (Exception) { } }
            req.Proxy = px;
            return req;
        }

        /// <summary>GETs text. Returns null on success, else a friendly error message.</summary>
        private string Download(string url, out string body)
        {
            body = null;
            try
            {
                HttpWebRequest req = NewRequest(url, "application/vnd.github+json", 15000);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                    body = r.ReadToEnd();
                return null;
            }
            catch (WebException wex)
            {
                return FriendlyWebError(wex);
            }
            catch (Exception ex)
            {
                return "Update check failed: " + ex.Message;
            }
        }

        private static string FriendlyWebError(WebException wex)
        {
            HttpWebResponse r = wex.Response as HttpWebResponse;
            if (r != null)
            {
                int code = (int)r.StatusCode;
                if (code == 403 || code == 429)
                    return "GitHub is limiting requests right now. Try again in a little while.";
                if (code == 407)
                    return "Your network proxy requires sign-in, so GitHub can't be reached.";
                if (code == 404)
                    return "No release was found on GitHub yet.";
                return "GitHub returned an error (" + code + "). Try again later.";
            }
            if (wex.Status == WebExceptionStatus.Timeout)
                return "GitHub didn't respond in time. Check your connection and try again.";
            return "Couldn't reach GitHub. Check your internet connection.";
        }

        // ------------------------------------------------------------------ install

        public void InstallAsync()
        {
            lock (gate)
            {
                if (state != UpdateState.Available || installRunning || checkRunning) return;
                installRunning = true;
            }
            Thread t = new Thread(RunInstall);
            t.IsBackground = true;
            t.Name = "EdgeControl.Updater";
            t.Start();
        }

        private string ExePath()
        {
            if (!string.IsNullOrEmpty(ExePathOverride)) return ExePathOverride;
            try { return Process.GetCurrentProcess().MainModule.FileName; }
            catch (Exception) { return Assembly.GetEntryAssembly().Location; }
        }

        private void RunInstall()
        {
            string tmp = null;
            bool swapped = false;
            lock (installLock)
            {
                try
                {
                    string url, digest, name; long size; string ver;
                    lock (gate) { url = assetUrl; digest = assetDigest; name = assetName; size = assetSize; ver = latestVersion; }
                    if (string.IsNullOrEmpty(url)) { Fail("No update is ready to install."); return; }

                    string expected = ParseSha256(digest);
                    if (expected == null) { Fail("Release has no checksum — not installing"); return; }
                    if (size <= 0) { Fail("Release has no file size — not installing"); return; }
                    Uri u;
                    if (!Uri.TryCreate(url, UriKind.Absolute, out u) ||
                        !(u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback)))
                    { Fail("The download address is not secure — not installing"); return; }

                    string exe = ExePath();
                    string dir = Path.GetDirectoryName(exe);
                    tmp = Path.Combine(dir, TempName);
                    string old = exe + ".old";

                    if (!DirWritable(dir))
                    {
                        Fail("Edge Control can't update itself in this folder. Move the app to a folder you own (like Documents) or reinstall it manually.");
                        return;
                    }

                    // ---- download
                    Set(UpdateState.Downloading, "Downloading version " + ver + "...", 0, true);
                    string derr = DownloadFile(url, tmp, size, expected);
                    if (derr != null) { Fail(derr); return; }

                    // ---- verify
                    Set(UpdateState.Installing, "Verifying download...", 1, true);
                    string verr = VerifyExe(tmp, ver);
                    if (verr != null) { Fail(verr); return; }

                    Action hook = AfterVerifyHook;
                    if (hook != null) hook();

                    // ---- swap
                    Set(UpdateState.Installing, "Installing...", 1, true);
                    try { if (File.Exists(old)) File.Delete(old); }
                    catch (Exception) { /* maybe still locked by a previous run; Move below reports it */ }
                    try { File.Move(exe, old); }
                    catch (UnauthorizedAccessException) { Fail("Edge Control can't update itself in this folder. Move the app to a folder you own or reinstall it manually."); return; }
                    catch (Exception ex) { Fail("Couldn't prepare the update: " + ex.Message); return; }
                    try
                    {
                        File.Move(tmp, exe);
                        swapped = true;
                    }
                    catch (Exception ex)
                    {
                        string rb = "";
                        try { if (File.Exists(exe)) File.Delete(exe); File.Move(old, exe); }
                        catch (Exception rex) { rb = " (restore failed: " + rex.Message + ")"; }
                        Fail("Couldn't install the update: " + ex.Message.TrimEnd((char)46) + ". The previous version was kept." + rb);
                        return;
                    }

                    // ---- relaunch
                    Set(UpdateState.Installing, "Restarting...", 1, true);
                    bool started;
                    try { started = StartProcess(exe, "--after-update " + Process.GetCurrentProcess().Id); }
                    catch (Exception) { started = false; }
                    if (!started)
                    {
                        Fail("Updated to version " + ver + ", but couldn't restart. Please start Edge Control again.");
                        return;
                    }
                    Action q = quitApp;
                    if (q != null) { try { q(); } catch (Exception) { } }
                }
                catch (Exception ex)
                {
                    Fail("Update failed: " + ex.Message);
                }
                finally
                {
                    if (!swapped && tmp != null) { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { } }
                    lock (gate) { installRunning = false; }
                }
            }
        }

        private void Fail(string msg)
        {
            Set(UpdateState.Error, msg, 0, true);
        }

        internal static string ParseSha256(string digest)
        {
            if (string.IsNullOrEmpty(digest)) return null;
            Match m = Regex.Match(digest.Trim(), @"^sha256:([0-9a-fA-F]{64})$");
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
        }

        private static bool DirWritable(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, "EdgeControl.write-test." + Guid.NewGuid().ToString("N") + ".tmp");
                using (File.Create(probe)) { }
                File.Delete(probe);
                return true;
            }
            catch (Exception) { return false; }
        }

        private string DownloadFile(string url, string path, long expectedSize, string expectedSha)
        {
            try
            {
                try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
                HttpWebRequest req = NewRequest(url, "application/octet-stream", 30000);
                long total = expectedSize;
                long got = 0;
                DateTime lastRaise = DateTime.MinValue;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.ContentLength > 0 && resp.ContentLength != expectedSize)
                    {
                        return "The downloaded update has the wrong size — not installing";
                    }
                    using (Stream s = resp.GetResponseStream())
                    using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] buf = new byte[81920];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            got += n;
                            if (got > expectedSize) { return "The downloaded update is larger than expected — not installing"; }
                            fs.Write(buf, 0, n);
                            sha.TransformBlock(buf, 0, n, null, 0);
                            DateTime now = DateTime.UtcNow;
                            if ((now - lastRaise).TotalMilliseconds >= 100)
                            {
                                lastRaise = now;
                                Set(UpdateState.Downloading, "Downloading... " + (int)(100.0 * got / total) + "%",
                                    Math.Min(1.0, (double)got / total), true);
                            }
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        fs.Flush();
                        if (got != expectedSize) return "The download was incomplete — not installing";
                        string actual = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                        if (actual != expectedSha) return "The downloaded update failed its checksum — not installing";
                    }
                }
                return null;
            }
            catch (WebException wex)
            {
                return "Download failed. " + FriendlyWebError(wex);
            }
            catch (UnauthorizedAccessException)
            {
                return "Edge Control can't update itself in this folder. Move the app to a folder you own or reinstall it manually.";
            }
            catch (Exception ex)
            {
                return "Download failed: " + ex.Message;
            }
        }

        private static string VerifyExe(string path, string releaseVersion)
        {
            try
            {
                byte[] head = new byte[2];
                using (FileStream fs = File.OpenRead(path))
                {
                    if (fs.Read(head, 0, 2) != 2 || head[0] != (byte)'M' || head[1] != (byte)'Z')
                        return "The downloaded file is not a Windows program — not installing";
                }
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(path);
                if (!string.Equals(fvi.ProductName, "Edge Control", StringComparison.Ordinal))
                    return "The downloaded file is not Edge Control — not installing";
                // FileVersion is "X.Y.Z.0"; compare its first three segments with the release version.
                int[] fv, rv; string p1, p2;
                if (!TryParseVersion(fvi.FileVersion, out fv, out p1) || !TryParseVersion(releaseVersion, out rv, out p2))
                    return "The downloaded file has no readable version — not installing";
                for (int i = 0; i < 3; i++)
                {
                    int a = i < fv.Length ? fv[i] : 0, b = i < rv.Length ? rv[i] : 0;
                    if (a != b)
                    {
                        if (a < b) return "The downloaded file is older than the release — not installing";
                        break;
                    }
                }
                return null;
            }
            catch (Exception ex)
            {
                return "Couldn't verify the download: " + ex.Message;
            }
        }

        private static bool DefaultStartProcess(string file, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(file, args);
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Path.GetDirectoryName(file);
            Process p = Process.Start(psi);
            return p != null;
        }

        // ------------------------------------------------------------------ background checks

        public void StartBackgroundChecks()
        {
            lock (gate)
            {
                if (timer != null) return;
                // One-shot timer rescheduled after each tick so checks never pile up.
                timer = new Timer(OnTick, null, TimeSpan.FromSeconds(15), Timeout.InfiniteTimeSpan);
            }
        }

        private void OnTick(object _)
        {
            try
            {
                if (settings != null && settings.AutoCheckUpdates) CheckAsync(false);
            }
            catch (Exception) { }
            try
            {
                lock (gate)
                {
                    if (timer != null) timer.Change(TimeSpan.FromHours(6), Timeout.InfiniteTimeSpan);
                }
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ cleanup

        public static void CleanupOldFiles()
        {
            string exe;
            try { exe = Process.GetCurrentProcess().MainModule.FileName; }
            catch (Exception) { return; }
            CleanupFor(exe);
        }

        internal static void CleanupFor(string exe)
        {
            string[] targets = new string[] { exe + ".old", Path.Combine(Path.GetDirectoryName(exe), TempName) };
            foreach (string f in targets)
            {
                for (int i = 0; i < 5; i++)
                {
                    try
                    {
                        if (!File.Exists(f)) break;
                        File.Delete(f);
                        break;
                    }
                    catch (Exception) { Thread.Sleep(200); }
                }
            }
        }
    }
}
