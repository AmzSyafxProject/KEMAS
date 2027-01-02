// KEMAS - Platform services: updates (GitHub), installer, scheduled tasks, display info.  (no WPF dependencies)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace Kemas
{
    // ===================================================================== DISPLAY
    public static class Display
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);

        /// Refresh rate of the main screen (60, 120, 144, 165, 240 ...). Falls back to 60.
        public static int RefreshRate()
        {
            try
            {
                var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
                if (EnumDisplaySettings(null, -1, ref dm) && dm.dmDisplayFrequency >= 30 && dm.dmDisplayFrequency <= 500) return dm.dmDisplayFrequency;
            }
            catch { }
            return 60;
        }
    }

    // ===================================================================== SCHEDULED TASKS (start with Windows / auto clean)
    public static class Tasks
    {
        public const string StartupTask = "KEMAS Startup";
        public const string CleanTask = "KEMAS Auto Clean";

        static int Schtasks(string args)
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit(15000); return p.ExitCode; }
            }
            catch (Exception ex) { Log.Error("schtasks " + args, ex); return -1; }
        }

        // Read the exact registered task, not localized schtasks output. A
        // missing task is distinct from access denied, unavailable service or
        // any other failed query; only the GetTask call can prove absence.
        internal static bool? ReadTaskPresence(string name)
        {
            object service = null, folder = null, task = null;
            try
            {
                var type = Type.GetTypeFromProgID("Schedule.Service");
                if (type == null) return null;
                service = Activator.CreateInstance(type);
                type.InvokeMember("Connect", BindingFlags.InvokeMethod | BindingFlags.OptionalParamBinding,
                    null, service, new object[] { Type.Missing, Type.Missing, Type.Missing, Type.Missing });
                folder = type.InvokeMember("GetFolder", BindingFlags.InvokeMethod, null, service, new object[] { @"\" });
                if (folder == null) return null;
                try
                {
                    task = folder.GetType().InvokeMember("GetTask", BindingFlags.InvokeMethod, null, folder, new object[] { name });
                    return task != null ? (bool?)true : null;
                }
                catch (Exception ex)
                {
                    var cause = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                    // HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND) for this exact task.
                    if (cause.HResult == unchecked((int)0x80070002)) return false;
                    Log.Error("Task Scheduler task query", cause);
                    return null;
                }
            }
            catch (Exception ex) { Log.Error("Task Scheduler connection", ex); return null; }
            finally
            {
                foreach (var obj in new[] { task, folder, service })
                    if (obj != null && Marshal.IsComObject(obj))
                        try { Marshal.FinalReleaseComObject(obj); } catch { }
            }
        }

        internal static bool DisableVerified(string name, Func<string, bool?> query, Func<string, int> delete)
        {
            try
            {
                bool? before = query(name);
                if (before == false) return true;
                if (before != true) return false;
                delete(name);
                // Even a nonzero delete result may mean another actor removed
                // the task first. A fresh, definitive absence is the only success.
                return query(name) == false;
            }
            catch (Exception ex) { Log.Error("Task Scheduler disable", ex); return false; }
        }

        static bool Disable(string name)
        {
            return DisableVerified(name, ReadTaskPresence,
                n => Schtasks("/Delete /F /TN \"" + n + "\""));
        }

        // Runs elevated at logon without a UAC prompt each time (that is why a task is used, not the Run key).
        public static bool SetStartup(bool on)
        {
            if (!on) return Disable(StartupTask);
            return Schtasks("/Create /F /TN \"" + StartupTask + "\" /TR \"\\\"" + Installer.LaunchPath + "\\\" --tray\" /SC ONLOGON /RL HIGHEST /DELAY 0000:20") == 0;
        }

        public static bool SetAutoClean(string mode)
        {
            if (mode == "off") return Disable(CleanTask);
            string sched = mode == "weekly" ? "/SC WEEKLY /D SUN /ST 12:00" : "/SC DAILY /ST 12:00";
            return Schtasks("/Create /F /TN \"" + CleanTask + "\" /TR \"\\\"" + Installer.LaunchPath + "\\\" --autoclean\" " + sched + " /RL HIGHEST") == 0;
        }

        public static void RemoveAll() { SetStartup(false); SetAutoClean("off"); }
    }

    // ===================================================================== INSTALLER
    public static class Installer
    {
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\KEMAS";

        public static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }
        // What scheduled tasks launch. Store build: the app execution alias, so the task starts KEMAS with its package identity.
        public static string LaunchPath
        {
            get { return AppInfo.IsStore ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\kemas.exe") : ExePath; }
        }
        public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KEMAS"); } }
        public static string InstalledExe { get { return Path.Combine(InstallDir, "KEMAS.exe"); } }

        public static bool IsInstalledCopy
        {
            get { return string.Equals(Path.GetFullPath(ExePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase); }
        }

        public static bool IsInstalled { get { return File.Exists(InstalledExe); } }

        public static void Install()
        {
            Directory.CreateDirectory(InstallDir);
            if (!IsInstalledCopy) File.Copy(ExePath, InstalledExe, true);
            var startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "KEMAS.lnk");
            var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "KEMAS.lnk");
            Shortcut(startMenu, InstalledExe);
            Shortcut(desktop, InstalledExe);
            using (var k = Registry.LocalMachine.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "KEMAS");
                k.SetValue("DisplayVersion", AppInfo.Version);
                k.SetValue("Publisher", "Amzar Syafiq");
                k.SetValue("DisplayIcon", InstalledExe + ",0");
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + InstalledExe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + InstalledExe + "\" --uninstall --quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024) + 1, RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                if (!string.IsNullOrEmpty(AppInfo.UpdateRepo)) k.SetValue("URLInfoAbout", "https://github.com/" + AppInfo.UpdateRepo);
            }
        }

        public static void UpdateRegistryVersion()
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(UninstallKey, true)) if (k != null) k.SetValue("DisplayVersion", AppInfo.Version); } catch { }
        }

        static void Shortcut(string lnk, string target)
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                var st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(target) });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "KEMAS - " + AppInfo.Tagline });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                Marshal.FinalReleaseComObject(sc); Marshal.FinalReleaseComObject(shell);
            }
            catch (Exception ex) { Log.Error("Shortcut", ex); }
        }

        public static void Uninstall(bool removeData)
        {
            Tasks.RemoveAll();
            foreach (var lnk in new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "KEMAS.lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "KEMAS.lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "KEMAS.lnk") })
                try { if (File.Exists(lnk)) File.Delete(lnk); } catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false); } catch { }
            string cmd = "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + InstallDir + "\"";
            if (removeData) cmd += " & rmdir /s /q \"" + AppInfo.DataDir + "\"";
            try { Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() }); } catch { }
        }

        public static void CleanupOldFiles()
        {
            if (AppInfo.IsStore) return;
            try { var old = ExePath + ".old"; if (File.Exists(old)) File.Delete(old); } catch { }
        }
    }

    // ===================================================================== UPDATER (GitHub Releases)
    [DataContract] public class GhAsset { [DataMember(Name = "name")] public string Name; [DataMember(Name = "browser_download_url")] public string Url; [DataMember(Name = "size")] public long Size; }
    [DataContract]
    public class GhRelease
    {
        [DataMember(Name = "tag_name")] public string Tag;
        [DataMember(Name = "name")] public string Title;
        [DataMember(Name = "body")] public string Body;
        [DataMember(Name = "html_url")] public string Page;
        [DataMember(Name = "draft")] public bool Draft;
        [DataMember(Name = "prerelease")] public bool Prerelease;
        [DataMember(Name = "assets")] public List<GhAsset> Assets;
    }

    public class UpdateInfo
    {
        public Version Version; public string Tag, Notes, Page, ExeUrl, HashUrl, SigUrl; public long Size;
    }

    public static class Updater
    {
        public static bool Configured { get { return !AppInfo.IsStore && !string.IsNullOrEmpty(AppInfo.UpdateRepo); } }

        // only the official KEMAS releases on GitHub are trusted as an update source
        static bool IsTrustedUrl(Uri u)
        {
            if (u == null || u.Scheme != Uri.UriSchemeHttps) return false;
            string h = u.Host.ToLowerInvariant();
            return h == "github.com" || h == "api.github.com" || h == "objects.githubusercontent.com" || h == "release-assets.githubusercontent.com" || h.EndsWith(".githubusercontent.com");
        }
        static bool IsOfficialAsset(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || !IsTrustedUrl(u) || u.Host.ToLowerInvariant() != "github.com") return false;
            return u.AbsolutePath.StartsWith("/" + AppInfo.UpdateRepo + "/releases/download/", StringComparison.OrdinalIgnoreCase);
        }

        // Release signing: every update must carry an RSA-3072 signature made with a key that is NOT on GitHub.
        // Even if the GitHub account were taken over, a swapped exe without a valid signature is rejected.
        const string SigKeyModulus = "nkSY4VY07a3+CW+qFTypFXB3YZN0oslgs4vfCMXOqjTeOSZlaCKLxClsrBcKoJLuJQ9ExoUZtUG1x/kHO7SyHOXJzV/e4JYT4LeVnaUSRQF0kK+OcV+g+9u5j3vBrkS1oKT5M6t68nR2l9MwdH9wa30CaEjJXh3hbmrZHTJQ1XK3aqPtRSyPxhdO5Xv8PfLNQS4R9sOl7dR0aPyIhb5wKX+a7NUQ9Wy/BKwdlMfqs9jchxM07/buhb3uFZRxrhV/VzdhhE+HSmEkNaO7rEdLTzSIKUi+pMcqvn80Fl8Q/pmyquEQ4QRqIMXVJtz18CDUvf1QWlT8U+Dhh/A8skUMv5BmsPmuR9Mh1QsEPzZEfw24RzRE2meAzSyaXyqQWYXj0rMFTmd1yTASFd/w9aR8eymZZf9Pu5dbrB2DSkHjdNk/XpKnqqtLeBMgEcA5w9UT8jSDbptMuET7gF0k3dc8EY5cVDgxz/NJLoYMVUEzxkmRsykhh6gaT4pAr0ClWnSF";
        public static bool VerifySignature(string file, byte[] sig)
        {
            try
            {
                var prm = new RSAParameters { Modulus = Convert.FromBase64String(SigKeyModulus), Exponent = new byte[] { 1, 0, 1 } };
                byte[] hash;
                using (var sha = SHA256.Create()) using (var f = File.OpenRead(file)) hash = sha.ComputeHash(f);
                using (var rsa = new RSACryptoServiceProvider()) { rsa.ImportParameters(prm); return rsa.VerifyHash(hash, CryptoConfig.MapNameToOID("SHA256"), sig); }
            }
            catch { return false; }
        }
        static byte[] GetBytes(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "KEMAS-Updater/" + AppInfo.Version;
            req.Timeout = 15000;
            using (var resp = req.GetResponse())
            {
                if (!IsTrustedUrl(resp.ResponseUri)) throw new InvalidDataException("Update server was not trusted.");
                using (var s = resp.GetResponseStream()) using (var ms = new MemoryStream()) { s.CopyTo(ms); if (ms.Length > 4096) throw new InvalidDataException("Signature file is too large."); return ms.ToArray(); }
            }
        }

        static string Get(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "KEMAS-Updater/" + AppInfo.Version;
            req.Accept = "application/vnd.github+json";
            req.Timeout = 15000;
            using (var resp = req.GetResponse())
            {
                if (!IsTrustedUrl(resp.ResponseUri)) throw new InvalidDataException("Update server was not trusted.");
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
            }
        }

        public static Version ParseTag(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            var t = new string(tag.TrimStart('v', 'V').TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
            Version v;
            if (t.Count(c => c == '.') == 0) t += ".0";
            return Version.TryParse(t, out v) ? v : null;
        }

        /// Returns update info when a newer release exists, otherwise null. Throws on network errors.
        public static UpdateInfo Check()
        {
            if (!Configured) return null;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var rel = Json.Read<GhRelease>(Get("https://api.github.com/repos/" + AppInfo.UpdateRepo + "/releases/latest"));
            if (rel == null || rel.Draft || rel.Prerelease) return null;
            var v = ParseTag(rel.Tag);
            if (v == null || v <= AppInfo.ParsedVersion) return null;
            var info = new UpdateInfo { Version = v, Tag = rel.Tag, Notes = rel.Body ?? "", Page = rel.Page };
            if (rel.Assets != null)
                foreach (var a in rel.Assets)
                {
                    if (!IsOfficialAsset(a.Url)) continue;
                    if (a.Name.Equals("KEMAS.exe", StringComparison.OrdinalIgnoreCase)) { info.ExeUrl = a.Url; info.Size = a.Size; }
                    else if (a.Name.Equals("KEMAS.exe.sha256", StringComparison.OrdinalIgnoreCase)) info.HashUrl = a.Url;
                    else if (a.Name.Equals("KEMAS.exe.sig", StringComparison.OrdinalIgnoreCase)) info.SigUrl = a.Url;
                }
            // an update without its published SHA-256 fingerprint is never offered
            return info.ExeUrl == null || info.HashUrl == null || info.SigUrl == null ? null : info;
        }

        /// Downloads the new exe, verifies it, swaps it in place and returns the path to restart.
        public static string DownloadAndApply(UpdateInfo info, Action<double> progress)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string dir = Path.Combine(AppInfo.DataDir, "update");
            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, "KEMAS.new.exe");
            if (!IsOfficialAsset(info.ExeUrl) || !IsOfficialAsset(info.HashUrl) || !IsOfficialAsset(info.SigUrl)) throw new InvalidDataException("Update source is not the official KEMAS release.");
            if (File.Exists(tmp)) File.Delete(tmp);
            var req = (HttpWebRequest)WebRequest.Create(info.ExeUrl);
            req.UserAgent = "KEMAS-Updater/" + AppInfo.Version;
            req.Timeout = 30000;
            using (var resp = req.GetResponse())
            using (var src = resp.GetResponseStream())
            using (var dst = File.Create(tmp))
            {
                if (!IsTrustedUrl(resp.ResponseUri)) throw new InvalidDataException("Update server was not trusted.");
                long total = resp.ContentLength > 0 ? resp.ContentLength : info.Size, done = 0;
                var buf = new byte[81920]; int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n); done += n;
                    if (progress != null && total > 0) progress((double)done / total);
                }
            }
            // integrity: right size, a real 64-bit/32-bit Windows program, and the published SHA-256 must match (mandatory)
            long len = new FileInfo(tmp).Length;
            if (len < 200000 || len > 200L * 1024 * 1024 || (info.Size > 0 && len != info.Size)) { File.Delete(tmp); throw new InvalidDataException("Downloaded file has an unexpected size."); }
            var head = new byte[2];
            using (var f = File.OpenRead(tmp)) f.Read(head, 0, 2);
            if (head[0] != 'M' || head[1] != 'Z') { File.Delete(tmp); throw new InvalidDataException("Downloaded file is not a valid program."); }
            string expected = Get(info.HashUrl).Trim().Split(' ', '\t', '\n', '\r')[0].ToLowerInvariant();
            if (expected.Length != 64 || !expected.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) { File.Delete(tmp); throw new InvalidDataException("The published fingerprint is invalid."); }
            string actual;
            using (var sha = SHA256.Create()) using (var f = File.OpenRead(tmp))
                actual = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
            if (expected != actual) { File.Delete(tmp); throw new InvalidDataException("Update file failed the security check (SHA-256 mismatch)."); }
            byte[] sig = null;
            try { sig = GetBytes(info.SigUrl); } catch { }
            if (sig == null || !VerifySignature(tmp, sig)) { File.Delete(tmp); throw new InvalidDataException("Update file failed the security check (invalid release signature)."); }
            try
            {
                var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(tmp);
                if (vi.ProductName == null || !vi.ProductName.StartsWith("KEMAS", StringComparison.OrdinalIgnoreCase)) { File.Delete(tmp); throw new InvalidDataException("Downloaded file is not KEMAS."); }
            }
            catch (InvalidDataException) { throw; }
            catch { File.Delete(tmp); throw new InvalidDataException("Downloaded file could not be verified."); }
            // a running exe can be renamed (not overwritten) on Windows
            string exe = Installer.ExePath, old = exe + ".old";
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try { File.Move(tmp, exe); }
            catch { File.Move(old, exe); throw; }
            return exe;
        }
    }
}

namespace Kemas
{
    // ===================================================================== HELP & SUPPORT (report by email)
    public static class Support
    {
        public const string Email = "amzarsyaf2002@gmail.com";

        public static string Edition { get { return AppInfo.IsStore ? "Microsoft Store" : Installer.IsInstalledCopy ? "Installed (GitHub)" : "Portable (GitHub)"; } }

        public static string WindowsVersion()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string name = Convert.ToString(k.GetValue("ProductName")), disp = Convert.ToString(k.GetValue("DisplayVersion")), build = Convert.ToString(k.GetValue("CurrentBuild"));
                    int b; int.TryParse(build, out b);
                    if (b >= 22000 && name.Contains("Windows 10")) name = name.Replace("Windows 10", "Windows 11");   // the registry still says 10 on 11
                    object ubr = k.GetValue("UBR");
                    return (name + " " + disp).Trim() + " (build " + build + (ubr != null ? "." + ubr : "") + ", " + (Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit") + ")";
                }
            }
            catch { return Environment.OSVersion.VersionString; }
        }

        /// Recent error.log lines with the user's profile path masked.
        public static string RecentErrors(int maxChars)
        {
            try
            {
                if (!File.Exists(AppInfo.ErrorLog)) return "(none)";
                var lines = File.ReadAllLines(AppInfo.ErrorLog);
                var text = string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 25)));
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(home)) text = text.Replace(home, "%USERPROFILE%");
                if ((Environment.UserName ?? "").Length >= 3) text = text.Replace(Environment.UserName, "<user>");
                if (text.Length > maxChars) text = "..." + text.Substring(text.Length - maxChars);
                return text.Trim().Length == 0 ? "(none)" : text;
            }
            catch { return "(unreadable)"; }
        }

        public static string Subject(string category) { return "KEMAS " + AppInfo.Version + " - " + category; }

        public static string Body(string category, string message, bool diagnostics, int errorChars)
        {
            var sb = new StringBuilder();
            sb.Append("Type: ").Append(category).Append("\n\n");
            sb.Append(string.IsNullOrWhiteSpace(message) ? "(no message)" : message.Trim()).Append("\n");
            if (diagnostics)
            {
                double total, free; int pct;
                try { Memory.Info(out total, out free, out pct); } catch { total = 0; pct = 0; }
                sb.Append("\n---- Diagnostics ----\n");
                sb.Append("KEMAS: ").Append(AppInfo.Version).Append(" · ").Append(Edition).Append("\n");
                sb.Append("Windows: ").Append(WindowsVersion()).Append("\n");
                sb.Append("Memory: ").Append(Fmt.Size(total)).Append(" (").Append(pct).Append("% used)\n");
                sb.Append("Language: ").Append(Settings.Current != null ? Settings.Current.Language : "?").Append("\n");
                sb.Append("Recent errors:\n").Append(RecentErrors(errorChars)).Append("\n");
            }
            return sb.ToString();
        }

        static string Enc(string s) { return Uri.EscapeDataString(s ?? "").Replace("%0A", "%0D%0A"); }

        public static string MailtoUrl(string category, string message, bool diag)
        {
            // mail apps cap the whole link at about 2000 characters
            var body = Body(category, message, diag, 500);
            if (body.Length > 1500) body = body.Substring(0, 1500) + "\n...";
            return "mailto:" + Email + "?subject=" + Enc(Subject(category)) + "&body=" + Enc(body);
        }

        public static string GmailUrl(string category, string message, bool diag)
        {
            var body = Body(category, message, diag, 2500);
            return "https://mail.google.com/mail/?view=cm&fs=1&to=" + Uri.EscapeDataString(Email) + "&su=" + Uri.EscapeDataString(Subject(category)) + "&body=" + Uri.EscapeDataString(body);
        }

        public static bool Open(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); return true; }
            catch (Exception ex) { Log.Error("Support open", ex); return false; }
        }
    }
}
