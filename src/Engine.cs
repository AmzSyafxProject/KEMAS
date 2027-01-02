// KEMAS - Engine: cleaner, organizer, memory, programs, startup apps.  (no WPF dependencies)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Runtime.Serialization;
using Microsoft.Win32;
using Brush = System.Windows.Media.Brush;

namespace Kemas
{
    public static class Native
    {
        [DllImport("psapi.dll")] public static extern bool EmptyWorkingSet(IntPtr hProcess);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);
        [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")] public static extern uint DnsFlushResolverCache();
        [DllImport("secur32.dll", CharSet = CharSet.Unicode)] public static extern bool GetUserNameEx(int format, StringBuilder name, ref uint size);
        [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool MoveFileEx(string existing, string newName, int flags);

        // ---- fast directory walk (FindFirstFileEx + large fetch: several times faster than DirectoryInfo on big trees)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WIN32_FIND_DATA
        {
            public uint dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime, ftLastAccessTime, ftLastWriteTime;
            public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileExW(string name, int infoLevel, out WIN32_FIND_DATA data, int searchOp, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool FindNextFileW(IntPtr h, out WIN32_FIND_DATA data);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);

        public static readonly bool IsWindows = Environment.OSVersion.Platform == PlatformID.Win32NT;

        /// Total size of a folder tree without following links. Returns -1 when the native walk is unavailable.
        public static long FastTreeSize(string dir, Func<bool> cancel, DateTime olderThan = default(DateTime))
        {
            long cutoff = olderThan == default(DateTime) ? long.MaxValue : olderThan.ToFileTimeUtc();
            if (!IsWindows) return -1;
            if (FileOps.RecoveryPathProtected(dir)) return 0;
            long total = 0;
            var stack = new Stack<string>();
            stack.Push(dir);
            while (stack.Count > 0)
            {
                if (cancel != null && cancel()) break;
                string cur = stack.Pop();
                string q = cur.StartsWith(@"\\", StringComparison.Ordinal) ? cur : @"\\?\" + cur;
                WIN32_FIND_DATA d;
                IntPtr h = FindFirstFileExW(q.TrimEnd('\\') + @"\*", 1 /* FindExInfoBasic */, out d, 0, IntPtr.Zero, 2 /* FIND_FIRST_EX_LARGE_FETCH */);
                if (h == new IntPtr(-1)) continue;
                try
                {
                    do
                    {
                        if (d.cFileName == "." || d.cFileName == ".." || FileOps.RecoveryNameInPath(d.cFileName)) continue;
                        if ((d.dwFileAttributes & 0x10) != 0)
                        {
                            if ((d.dwFileAttributes & 0x400) == 0) stack.Push(Path.Combine(cur, d.cFileName));   // skip junctions / symlinks
                        }
                        else
                        {
                            long written = ((long)(uint)d.ftLastWriteTime.dwHighDateTime << 32) | (uint)d.ftLastWriteTime.dwLowDateTime;
                            if (written < cutoff) total += ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow;
                        }
                    } while (FindNextFileW(h, out d));
                }
                finally { FindClose(h); }
            }
            return total;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        public struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength; public uint dwMemoryLoad; public ulong ullTotalPhys; public ulong ullAvailPhys;
            public ulong ullTotalPageFile; public ulong ullAvailPageFile; public ulong ullTotalVirtual; public ulong ullAvailVirtual; public ulong ullAvailExtendedVirtual;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int action, int param, string value, int flags);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wp, string lp, uint flags, uint timeout, out IntPtr result);
        // asks Windows to reload the current wallpaper from its own settings (nothing is changed); a no-op when the wallpaper is already fine
        public static void RefreshDesktop()
        {
            try { SystemParametersInfo(0x0014, 0, (string)null, 0x02); } catch { }
            try { IntPtr r; SendMessageTimeout((IntPtr)0xFFFF, 0x001A, IntPtr.Zero, "ImmersiveColorSet", 0x2, 1500, out r); } catch { }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int action, int param, StringBuilder value, int flags);
        /// full path of the wallpaper Windows is showing right now ("" if unknown)
        public static string WallpaperPath()
        {
            try { var sb = new StringBuilder(520); if (SystemParametersInfo(0x0073, sb.Capacity, sb, 0)) return sb.ToString(); } catch { }
            return "";
        }

        public static void TrimSelf()
        {
            try { GC.Collect(); GC.WaitForPendingFinalizers(); EmptyWorkingSet(GetCurrentProcess()); } catch { }
        }
    }

    public static class UserName
    {
        // "Hi, Amzar" - friendly first name from the Windows account (display name first, then account name)
        public static string Detect()
        {
            string n = null;
            try
            {
                uint size = 256; var sb = new StringBuilder(256);
                if (Native.GetUserNameEx(3 /* NameDisplay */, sb, ref size)) n = sb.ToString();
            }
            catch { }
            if (string.IsNullOrWhiteSpace(n)) n = Environment.UserName;
            n = (n ?? "").Trim();
            int sp = n.IndexOfAny(new[] { ' ', '.', '_', '@' });
            if (sp > 0) n = n.Substring(0, sp);
            if (n.Length == 0) return "there";
            return char.ToUpper(n[0], CultureInfo.InvariantCulture) + (n.Length > 1 ? n.Substring(1) : "");
        }
    }

    // ===================================================================== CLEANER
    public enum ItemState { Waiting, Working, Done, Partial, Skipped }

    public class CleanTarget
    {
        public string Key, Icon, Tag;     // Tag: safe | rebuild | permanent | browser | optional
        public bool Default = true;
        public Func<IEnumerable<string>> Folders;         // folders whose CONTENTS are removed
        public Func<IEnumerable<FileInfo>> Files;         // individual files
        public Func<long> CustomSize;
        public Action Custom;                             // runs before folder clearing; throw = partial
        public Action Before, After;
        public Func<string> Guard;                        // returns a note key when this item must be skipped right now
        public bool NoFolderClear;
        public bool MeasureByDrive;                       // freed space = system drive free-space gain (component store)
        public bool Slow;                                 // can take several minutes
        public long Size;
        public bool IsDns { get { return Key == "dns"; } }
    }

    public class CleanResult
    {
        public string Key; public ItemState State; public long Freed; public int Locked, Scheduled; public List<string> Notes = new List<string>();
    }

    public class Cleaner
    {
        static volatile bool toolCancel;
        volatile bool cancel;
        public bool Cancel { get { return cancel; } set { cancel = value; toolCancel = value; } }
        public bool SkipRecentTemp = true;
        public bool RemoveLockedAtRestart = true;   // retained preference; unverified delayed deletion is disabled
        int locked, scheduled;
        static readonly string[] NeverClean;

        static Cleaner()
        {
            var list = new List<string>();
            foreach (var p in new[] {
                Environment.GetEnvironmentVariable("SystemDrive") + "\\", Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.System), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "/" })
                if (!string.IsNullOrEmpty(p)) list.Add(Norm(p));
            NeverClean = list.ToArray();
        }

        // the current wallpaper (and Windows' own wallpaper cache) must survive even when it lives in a temp folder
        static string wallPath = "";
        public static void RefreshProtected() { try { wallPath = Native.WallpaperPath() ?? ""; } catch { wallPath = ""; } }
        static bool IsProtectedFile(string full)
        {
            if (string.IsNullOrEmpty(full)) return false;
            if (FileOps.RecoveryNameInPath(full)) return true;
            if (wallPath.Length > 0 && string.Equals(full, wallPath, StringComparison.OrdinalIgnoreCase)) return true;
            var n = full.ToLowerInvariant();
            return n.Contains(@"\microsoft\windows\themes\") || n.EndsWith("transcodedwallpaper");
        }

        // never empty the Windows Update download cache while an update is waiting for a restart
        static string UpdatePendingGuard()
        {
            return UpdatePendingGuardAt(hklmKey =>
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(hklmKey)) return k != null;
            });
        }
        internal static string UpdatePendingGuardAt(Func<string, bool> read)
        {
            try
            {
                if (read(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired") ||
                    read(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending") ||
                    read(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Services\Pending")) return "note_wu_pending";
                return null;
            }
            // Unknown is not permission to clear an update cache.
            catch { return "note_guard_failed"; }
        }

        static string Norm(string p) { try { return Path.GetFullPath(p).TrimEnd('\\', '/').ToLowerInvariant(); } catch { return p.ToLowerInvariant(); } }

        public static string Win { get { return Environment.GetFolderPath(Environment.SpecialFolder.Windows); } }
        static string Local { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        static string ProgData { get { return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData); } }
        static string Roaming { get { return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } }
        static string LocalLow { get { return Path.Combine(Path.GetDirectoryName(Local) ?? Local, "LocalLow"); } }
        public static string WinOld { get { return Path.Combine(Path.GetPathRoot(Win) ?? "C:\\", "Windows.old"); } }

        public static List<CleanTarget> CreateTargets()
        {
            return new List<CleanTarget>
            {
                new CleanTarget { Key = "usertemp", Icon = "E8B7", Tag = "safe", Folders = () => new[] { Path.GetTempPath() } },
                new CleanTarget { Key = "wintemp", Icon = "E770", Tag = "safe", Folders = () => new[] { Path.Combine(Win, "Temp") } },
                new CleanTarget { Key = "prefetch", Icon = "E945", Tag = "rebuild", Default = false, Folders = () => new[] { Path.Combine(Win, "Prefetch") } },
                new CleanTarget { Key = "recycle", Icon = "E74D", Tag = "permanent", Default = false, NoFolderClear = true, CustomSize = RecycleBinSize,
                    Custom = () => { int r = Native.SHEmptyRecycleBin(IntPtr.Zero, null, 7); if (r != 0 && r != unchecked((int)0x8000FFFF)) throw new CleanException("err_recycle"); } },
                new CleanTarget { Key = "browser", Icon = "E774", Tag = "browser", Folders = BrowserCaches },
                new CleanTarget { Key = "thumbs", Icon = "E8B9", Tag = "safe", Files = () => SafeFiles(Path.Combine(Local, @"Microsoft\Windows\Explorer"), "thumbcache_*.db") },
                new CleanTarget { Key = "wer", Icon = "E7BA", Tag = "safe", Folders = () => new[] {
                    Path.Combine(ProgData, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(ProgData, @"Microsoft\Windows\WER\ReportQueue"),
                    Path.Combine(Local, @"Microsoft\Windows\WER"), Path.Combine(Local, "CrashDumps"), Path.Combine(Win, "Minidump") } },
                new CleanTarget { Key = "delivery", Icon = "E896", Tag = "safe", Folders = () => new[] {
                    Path.Combine(Win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") } },
                new CleanTarget { Key = "logs", Icon = "E9F9", Tag = "safe", Files = OldLogs },
                new CleanTarget { Key = "winupdate", Icon = "E777", Tag = "optional", Default = false, Guard = UpdatePendingGuard,
                    Folders = () => new[] { Path.Combine(Win, @"SoftwareDistribution\Download") },
                    Before = () => { Service("stop", "wuauserv"); Service("stop", "bits"); },
                    After = () => { Service("start", "wuauserv"); Service("start", "bits"); } },
                new CleanTarget { Key = "dns", Icon = "E701", Tag = "safe", Custom = () => { Native.DnsFlushResolverCache(); } },

                // ---------------- Deep Clean (off by default, run with the Deep Clean button) ----------------
                new CleanTarget { Key = "gpucache", Icon = "E7F4", Tag = "deep", Default = false, Folders = GpuCaches },
                new CleanTarget { Key = "appcache", Icon = "E71D", Tag = "deep", Default = false, Folders = AppCaches },
                new CleanTarget { Key = "inetcache", Icon = "E12B", Tag = "deep", Default = false, Folders = () => new[] {
                    Path.Combine(Local, @"Microsoft\Windows\INetCache\IE"), Path.Combine(Local, @"Microsoft\Windows\INetCache\Low"),
                    Path.Combine(Local, @"Microsoft\Windows\INetCache\Content.Word"), Path.Combine(Local, @"Microsoft\Windows\INetCache\Content.Outlook") } },
                new CleanTarget { Key = "dumps", Icon = "EA39", Tag = "deep", Default = false, Files = MemoryDumps },
                new CleanTarget { Key = "winsxs", Icon = "E9F5", Tag = "deep", Default = false, Slow = true, NoFolderClear = true, MeasureByDrive = true,
                    Custom = () => { { int rc = RunTool("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup", 45); if (rc != 0 && rc != -3) throw new CleanException("err_dism"); } } },
                new CleanTarget { Key = "winold", Icon = "E81C", Tag = "permanent", Default = false, Slow = true, NoFolderClear = true,
                    Folders = () => new[] { WinOld }, Custom = RemoveWindowsOld }
            };
        }

        public static bool IsDeep(CleanTarget t) { return t.Tag == "deep" || t.Key == "winold"; }

        static IEnumerable<string> Existing(IEnumerable<string> paths)
        {
            foreach (var p in paths) if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) yield return p;
        }

        // shader caches - every driver rebuilds these automatically
        static IEnumerable<string> GpuCaches()
        {
            return Existing(new[] {
                Path.Combine(Local, "D3DSCache"),
                Path.Combine(Local, @"NVIDIA\DXCache"), Path.Combine(Local, @"NVIDIA\GLCache"), Path.Combine(Local, @"NVIDIA Corporation\NV_Cache"),
                Path.Combine(LocalLow, @"NVIDIA\PerDriverVersion\DXCache"), Path.Combine(LocalLow, @"NVIDIA\PerDriverVersion\GLCache"),
                Path.Combine(Local, @"AMD\DxCache"), Path.Combine(Local, @"AMD\DxcCache"), Path.Combine(Local, @"AMD\GLCache"), Path.Combine(Local, @"AMD\VkCache"),
                Path.Combine(LocalLow, @"Intel\ShaderCache"), Path.Combine(Local, @"Intel\ShaderCache") }).ToList();
        }

        // cache folders only (never settings, logins or downloads) of common desktop apps
        static IEnumerable<string> AppCaches()
        {
            var list = new List<string>();
            var electron = new[] { Path.Combine(Roaming, "discord"), Path.Combine(Roaming, "Slack"), Path.Combine(Roaming, @"Microsoft\Teams"),
                Path.Combine(Roaming, "Code"), Path.Combine(Roaming, "WhatsApp"), Path.Combine(Roaming, "Spotify"),
                Path.Combine(Local, @"Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView\Default") };
            foreach (var root in Existing(electron))
                foreach (var sub in new[] { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "CachedData", @"Service Worker\CacheStorage" })
                    list.Add(Path.Combine(root, sub));
            list.Add(Path.Combine(Local, @"Spotify\Data"));
            list.Add(Path.Combine(Local, @"Steam\htmlcache"));
            list.Add(Path.Combine(Local, @"Microsoft\Office\16.0\OfficeFileCache"));
            return Existing(list).ToList();
        }

        static IEnumerable<FileInfo> MemoryDumps() { return MemoryDumpsAt(Win); }

        internal static IEnumerable<FileInfo> MemoryDumpsAt(string windows, int maxEntries = 100000)
        {
            var list = new List<FileInfo>();
            Action<string> offer = path =>
            {
                FileOps.CacheItem item;
                if (FileOps.TryReadDirectItem(path, out item))
                    list.Add(new FileInfo(item.Path));
            };
            // The single known dump is separate from the recursive report budget.
            offer(Path.Combine(windows, "MEMORY.DMP"));
            var pending = new Stack<string>();
            pending.Push(Path.Combine(windows, "LiveKernelReports"));
            var budget = new FolderBudget(maxEntries);
            while (pending.Count != 0 && !budget.Exhausted)
            {
                var current = pending.Pop();
                // Pin every plain ancestor while enumerating; check each leaf
                // independently without following redirected paths.
                FileOps.WithPlainDirectory(current, null, id =>
                {
                    foreach (var entry in Directory.EnumerateFileSystemEntries(current))
                    {
                        if (!budget.Take()) return false;
                        var attributes = File.GetAttributes(entry);
                        if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
                        else if (StringComparer.OrdinalIgnoreCase.Equals(Path.GetExtension(entry), ".dmp")) offer(entry);
                    }
                    return true;
                });
            }
            // Never return a partial provider snapshot for destructive action.
            // MeasureCore reports a provider exception as locked/Partial during Clean.
            if (budget.Exhausted) throw new CleanException("note_capture_budget");
            return list;
        }

        /// Runs a Windows tool hidden and waits; returns its exit code (-1 if it could not run).
        public static int RunTool(string exe, string args, int timeoutMinutes)
        {
            try
            {
                string full = Path.Combine(Win, "System32", exe);
                if (!File.Exists(full)) { var sn = Path.Combine(Win, "Sysnative", exe); if (File.Exists(sn)) full = sn; }
                var psi = new ProcessStartInfo(full, args) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden };
                using (var p = Process.Start(psi))
                {
                    var end = DateTime.UtcNow.AddMinutes(timeoutMinutes);
                    while (!p.WaitForExit(500))
                    {
                        if (toolCancel || DateTime.UtcNow > end)
                        {
                            try { Process.Start(new ProcessStartInfo("taskkill.exe", "/PID " + p.Id + " /T /F") { CreateNoWindow = true, UseShellExecute = false }).WaitForExit(5000); } catch { }
                            return toolCancel ? -3 : -2;
                        }
                    }
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        // Windows.old is owned by TrustedInstaller: take ownership, grant admins, then delete
        static void RemoveWindowsOld()
        {
            var dir = WinOld;
            if (!Directory.Exists(dir)) return;
            RunTool("takeown.exe", "/F \"" + dir + "\" /R /A /D Y", 30);
            RunTool("icacls.exe", "\"" + dir + "\" /grant *S-1-5-32-544:F /T /C /Q", 30);
            RunTool("cmd.exe", "/c rd /s /q \"" + dir + "\"", 30);
            if (Directory.Exists(dir)) throw new CleanException("err_winold");
        }

        static long FreeSpace()
        {
            try { return new DriveInfo(Path.GetPathRoot(Win)).AvailableFreeSpace; } catch { return 0; }
        }

        static void Service(string verb, string name)
        {
            try
            {
                var psi = new ProcessStartInfo("sc.exe", verb + " " + name) { CreateNoWindow = true, UseShellExecute = false };
                using (var p = Process.Start(psi)) p.WaitForExit(15000);
                if (verb == "stop") System.Threading.Thread.Sleep(1200);
            }
            catch { }
        }

        static long RecycleBinSize()
        {
            try
            {
                var info = new Native.SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(Native.SHQUERYRBINFO)) };
                if (Native.SHQueryRecycleBin(null, ref info) == 0) return info.i64Size;
            }
            catch { }
            return 0;
        }

        internal static IEnumerable<FileInfo> SafeFiles(string dir, string pattern)
        {
            var list = new List<FileInfo>();
            // Pin the plain directory chain before enumeration, then inspect
            // each matching leaf through the existing no-follow metadata gate.
            // Keep the enumerated FileInfo (and original pattern/age semantics).
            bool complete = FileOps.WithPlainDirectory(dir, null, id =>
            {
                foreach (var file in new DirectoryInfo(dir).EnumerateFiles(pattern))
                {
                    FileOps.CacheItem item;
                    if (FileOps.TryReadDirectItem(file.FullName, out item)) list.Add(file);
                }
                return true;
            });
            return complete ? (IEnumerable<FileInfo>)list : new FileInfo[0];
        }

        static IEnumerable<FileInfo> OldLogs() { return OldLogsAt(Win); }

        internal static IEnumerable<FileInfo> OldLogsAt(string windows)
        {
            // Windows setup / CBS logs older than 7 days
            var list = new List<FileInfo>();
            var cutoff = DateTime.Now.AddDays(-7);
            foreach (var d in new[] { Path.Combine(windows, @"Logs\CBS"), Path.Combine(windows, @"Logs\DISM"), Path.Combine(windows, @"Panther"), Path.Combine(windows, @"Logs\MoSetup"), Path.Combine(windows, @"Logs\NetSetup") })
                foreach (var f in SafeFiles(d, "*.log")) if (f.LastWriteTime < cutoff) list.Add(f);
            foreach (var f in SafeFiles(Path.Combine(windows, @"Logs\CBS"), "CbsPersist_*.cab")) if (f.LastWriteTime < cutoff) list.Add(f);     // compressed old CBS logs, often hundreds of MB
            foreach (var f in SafeFiles(Path.Combine(windows, @"Logs\WindowsUpdate"), "*.etl")) if (f.LastWriteTime < cutoff) list.Add(f);
            return list;
        }

        public static IEnumerable<string> BrowserCaches() { return BrowserCachesAt(Local); }

        internal static IEnumerable<string> BrowserCachesAt(string local)
        {
            var list = new List<string>();
            // Pin plain ancestors before enumeration or offering a cache leaf.
            // WithPlainDirectory checks root-first without following reparse points,
            // including a redirected profile or cache leaf.
            Action<string> offer = path => FileOps.WithPlainDirectory(path, null, id =>
            {
                list.Add(path);
                return true;
            });
            var chromium = new[] { @"Google\Chrome\User Data", @"Microsoft\Edge\User Data", @"BraveSoftware\Brave-Browser\User Data", @"Vivaldi\User Data" };
            foreach (var rel in chromium)
            {
                var root = Path.Combine(local, rel);
                FileOps.WithPlainDirectory(root, null, id =>
                {
                    try
                    {
                        foreach (var prof in Directory.GetDirectories(root))
                            foreach (var sub in new[] { "Cache", "Code Cache", "GPUCache" })
                                offer(Path.Combine(prof, sub));
                    }
                    catch { }
                    foreach (var sub in new[] { "ShaderCache", "GrShaderCache" })
                        offer(Path.Combine(root, sub));
                    return true;
                });
            }
            offer(Path.Combine(local, @"Opera Software\Opera Stable\Cache"));
            var ff = Path.Combine(local, @"Mozilla\Firefox\Profiles");
            FileOps.WithPlainDirectory(ff, null, id =>
            {
                foreach (var prof in Directory.GetDirectories(ff))
                    offer(Path.Combine(prof, "cache2"));
                return true;
            });
            return list;
        }

        public static bool BrowserRunning()
        {
            foreach (var n in new[] { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi" })
                try { if (Process.GetProcessesByName(n).Length > 0) return true; } catch { }
            return false;
        }

        // ---- measuring ----
        public long TreeSize(string path) { return TreeSize(path, default(DateTime)); }

        /// olderThan: only count files last written before this time (what a clean will really remove).
        public long TreeSize(string path, DateTime olderThan)
        {
            long total = 0;
            if (Cancel) return 0;
            try
            {
                if (!Directory.Exists(path) || FileOps.RecoveryPathProtected(path) || HasRedirectedAncestor(new DirectoryInfo(path))) return 0;
                long fast = Native.FastTreeSize(Path.GetFullPath(path), () => Cancel, olderThan);
                if (fast >= 0) return fast;
            }
            catch { }
            try
            {
                var di = new DirectoryInfo(path);
                if (!di.Exists || HasRedirectedAncestor(di)) return 0;
                foreach (var f in di.EnumerateFiles()) if (!FileOps.RecoveryNameInPath(f.FullName) && !IsLink(f) && (olderThan == default(DateTime) || f.LastWriteTime < olderThan)) total += f.Length;
                foreach (var d in di.EnumerateDirectories())
                    if ((d.Attributes & FileAttributes.ReparsePoint) == 0) total += TreeSize(d.FullName, olderThan);
            }
            catch { }
            return total;
        }

        sealed class FolderAction
        {
            internal string Path;
            internal FileOps.DuplicateFileIdentity Id;
            internal long Bytes;
            internal HashSet<string> PreservedDirectories;
            internal readonly List<FileOps.CacheItem> Files = new List<FileOps.CacheItem>();
            internal readonly Dictionary<string, FileOps.DuplicateFileIdentity> Directories =
                new Dictionary<string, FileOps.DuplicateFileIdentity>(StringComparer.OrdinalIgnoreCase);
        }
        public long Measure(CleanTarget t)
        {
            long directBytes, folderBytes;
            return MeasureCore(t, null, null, out directBytes, out folderBytes, out _);
        }
        // Walk path components rather than string prefixes (Cache and Cache2 are siblings).
        static bool CoveredByFolder(string full, HashSet<string> roots)
        {
            for (var parent = Path.GetDirectoryName(full); !string.IsNullOrEmpty(parent); parent = Path.GetDirectoryName(parent))
                if (roots.Contains(parent)) return true;
            return false;
        }
        // Capture exactly the explicit files and folder roots measured for this execution.
        long MeasureCore(CleanTarget t, List<FileOps.CacheItem> snapshot, List<FolderAction> folders,
            out long directBytes, out long folderBytes, out bool captureFailed, FolderBudget budget = null)
        {
            captureFailed = false;
            long total = 0;
            directBytes = 0;
            folderBytes = 0;
            try
            {
                if (t.CustomSize != null) total += t.CustomSize();
                // temp folders: files from the last 24 h are kept by the clean, so they are not counted as junk either
                var cutoff = SkipRecentTemp && (t.Key == "usertemp" || t.Key == "wintemp") ? DateTime.Now.AddHours(-24) : default(DateTime);
                if (t.Folders != null)
                {
                    var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var coveredFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var preserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    IEnumerable<string> paths = t.Folders();
                    if (!t.NoFolderClear)
                    {
                        // Snapshot provider roots before walking. Process ancestors first so a
                        // successfully captured ancestor covers its nested declarations once.
                        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var path in paths)
                        {
                            if (Cancel) return total;
                            if (string.IsNullOrEmpty(path)) continue;
                            var fullRoot = Path.GetFullPath(path).TrimEnd('\\', '/');
                            if (fullRoot.Length <= 3 || NeverClean.Contains(Norm(fullRoot)))
                            {
                                if (folders != null) locked++;
                                continue;
                            }
                            if (!roots.Add(fullRoot)) continue;
                            // A declared nested root and all its ancestors must survive cleanup.
                            for (var keep = fullRoot; !string.IsNullOrEmpty(keep); keep = Path.GetDirectoryName(keep))
                                preserved.Add(keep);
                        }
                        paths = roots.OrderBy(path => path.Length);
                    }
                    foreach (var p in paths)
                    {
                        if (Cancel || (budget != null && budget.Exhausted)) break;
                        if (string.IsNullOrEmpty(p)) continue;
                        var full = Path.GetFullPath(p).TrimEnd('\\', '/');
                        if (!seenFolders.Add(full)) continue;
                        if (!t.NoFolderClear && CoveredByFolder(full, coveredFolders)) continue;
                        long size = 0;
                        if (folders != null && !t.NoFolderClear)
                        {
                            if (!Directory.Exists(p)) continue;
                            if (full.Length <= 3 || NeverClean.Contains(Norm(full)) ||
                                !FileOps.WithPlainDirectory(full, null, id =>
                                {
                                    var captured = CaptureFolder(full, id, cutoff, budget);
                                    if (captured == null) return false;
                                    size = captured.Bytes;
                                    captured.PreservedDirectories = preserved;
                                    folders.Add(captured);
                                    return true;
                                }))
                            {
                                locked++;
                                continue;
                            }
                        }
                        else
                        {
                            if (!t.NoFolderClear &&
                                (!Directory.Exists(full) || HasRedirectedAncestor(new DirectoryInfo(full)))) continue;
                            size = TreeSize(p, cutoff);
                        }
                        if (!t.NoFolderClear) coveredFolders.Add(full);
                        total += size;
                        if (!t.NoFolderClear) folderBytes += size;
                    }
                }
                if (budget != null && budget.Exhausted) return total;
                if (t.Files != null)
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    // OldLogs discovery is advisory: enforce the same seven-day
                    // policy on the verified native write time, not cached FileInfo.
                    var logCutoff = t.Key == "logs" ? DateTime.Now.AddDays(-7).ToUniversalTime().ToFileTimeUtc() : 0L;
                    foreach (var f in t.Files())
                    {
                        if (Cancel) break;
                        FileOps.CacheItem verified;
                        if (f == null || !FileOps.TryReadDirectItem(f.FullName, out verified, snapshot != null, () => Cancel))
                        {
                            if (snapshot != null) locked++;
                            continue;
                        }
                        if (t.Key == "logs" && verified.Written >= logCutoff) continue;
                        if (!seen.Add(verified.Path)) continue;
                        directBytes += verified.Bytes;
                        total += verified.Bytes;
                        if (snapshot != null) snapshot.Add(verified);
                    }
                }
            }
            catch
            {
                // A provider exception may leave earlier snapshots populated.
                // Report incomplete capture so Clean refuses the entire target.
                captureFailed = true;
                if (snapshot != null) locked++;
            }
            return total;
        }

        // ---- deleting ----
        static bool IsLink(FileSystemInfo entry) { try { return (entry.Attributes & FileAttributes.ReparsePoint) != 0; } catch { return true; } }
        // An ordinary child directory may still be reached through a junction/symlink above it.
        static bool HasRedirectedAncestor(DirectoryInfo directory)
        {
            try { for (var p = directory; p != null; p = p.Parent) if (IsLink(p)) return true; }
            catch { return true; }
            return false;
        }
        // Configurable internally for deterministic small synthetic budget tests.
        internal int FolderEntryBudget = 100000;
        sealed class FolderBudget
        {
            int remaining;
            internal bool Exhausted { get; private set; }
            internal FolderBudget(int limit) { remaining = Math.Max(0, limit); }
            internal bool Take()
            {
                if (remaining <= 0) { Exhausted = true; return false; }
                remaining--;
                return true;
            }
        }
        // Capture a bounded set of eligible files and directory identities.
        // Locked, redirected, protected and recent files are not authorized.
        FolderAction CaptureFolder(string root, FileOps.DuplicateFileIdentity rootId, DateTime cutoff, FolderBudget budget)
        {
            if (FileOps.RecoveryPathProtected(root)) return null;
            var folder = new FolderAction { Path = root, Id = rootId };
            var pending = new Stack<string>();
            pending.Push(root);
            try
            {
                while (pending.Count != 0)
                {
                    if (Cancel) return null;
                    var current = pending.Pop();
                    if (!FileOps.WithPlainDirectory(current, current == root ? (FileOps.DuplicateFileIdentity?)rootId : null, id =>
                    {
                        folder.Directories.Add(current, id);
                        foreach (var entry in Directory.EnumerateFileSystemEntries(current))
                        {
                            if (Cancel || budget == null || !budget.Take()) return false;
                            if (FileOps.RecoveryNameInPath(entry)) continue;
                            var attributes = File.GetAttributes(entry);
                            if ((attributes & FileAttributes.ReparsePoint) != 0) { locked++; continue; }
                            if ((attributes & FileAttributes.Directory) != 0) { pending.Push(entry); continue; }
                            if (IsProtectedFile(entry)) continue;
                            FileOps.CacheItem metadata;
                            if (!FileOps.TryReadDirectItem(entry, out metadata, false, () => Cancel)) { locked++; continue; }
                            if (cutoff != default(DateTime) && metadata.Written > cutoff.ToUniversalTime().ToFileTimeUtc()) continue;
                            FileOps.CacheItem measured;
                            if (!FileOps.TryReadDirectItem(entry, out measured, true, () => Cancel)) { locked++; continue; }
                            if (cutoff != default(DateTime) && measured.Written > cutoff.ToUniversalTime().ToFileTimeUtc()) continue;
                            folder.Files.Add(measured);
                            folder.Bytes += measured.Bytes;
                        }
                        return !Cancel;
                    }, folder.Directories)) return null;
                }
                return folder;
            }
            catch { return null; }
        }

        // Destructive action uses only the measured snapshot. All known
        // directory ancestors are pinned and compared before each leaf action.
        long ExecuteFolder(FolderAction folder)
        {
            long removed = 0;
            foreach (var file in folder.Files)
            {
                if (Cancel) break;
                if (IsProtectedFile(file.Path)) continue;
                var parent = Path.GetDirectoryName(file.Path);
                FileOps.DuplicateFileIdentity expected;
                if (!folder.Directories.TryGetValue(parent, out expected) ||
                    !FileOps.WithPlainDirectory(parent, expected,
                        id => FileOps.DeleteDirectItem(file, () => Cancel), folder.Directories)) locked++;
                else removed += file.Bytes;
            }
            foreach (var child in folder.Directories.OrderByDescending(entry => entry.Key.Length))
            {
                if (Cancel) break;
                if (StringComparer.OrdinalIgnoreCase.Equals(child.Key, folder.Path) ||
                    (folder.PreservedDirectories != null && folder.PreservedDirectories.Contains(child.Key))) continue;
                var parent = Path.GetDirectoryName(child.Key);
                FileOps.DuplicateFileIdentity expected;
                if (!folder.Directories.TryGetValue(parent, out expected) ||
                    !FileOps.WithPlainDirectory(parent, expected,
                        id => FileOps.DeleteMeasuredEmptyDirectory(child.Key, child.Value, folder.Directories, () => Cancel),
                        folder.Directories)) locked++;
            }
            return removed;
        }

        public bool ClearFolder(string path, bool isTemp)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                string full = Path.GetFullPath(path).TrimEnd('\\', '/');
                if (full.Length <= 3 || NeverClean.Contains(Norm(full)) || Cancel) return false;
                var cutoff = isTemp && SkipRecentTemp ? DateTime.Now.AddHours(-24) : default(DateTime);
                return FileOps.WithPlainDirectory(full, null, id =>
                {
                    var folder = CaptureFolder(full, id, cutoff, new FolderBudget(FolderEntryBudget));
                    if (folder == null) { locked++; return false; }
                    ExecuteFolder(folder);
                    return true;
                });
            }
            catch { return false; }
        }

        static readonly HashSet<string> AdminOnly = new HashSet<string> { "wintemp", "prefetch", "delivery", "logs", "winupdate", "dumps", "winsxs", "winold" };
        public static bool StoreLocked(string key) { return AppInfo.IsStore && AdminOnly.Contains(key); }
        public static bool ManualOnly(CleanTarget t) { return IsDeep(t) || t.Key == "recycle" || t.Key == "prefetch" || t.Key == "winupdate"; }
        internal static string AdminRestartArguments(bool portable)
        {
            return "--elevated --winhealth" + (portable ? " --portable" : "");
        }
        public static bool RelaunchAsAdmin()
        {
            if (AppInfo.IsStore) return false;
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName)
                    { UseShellExecute = true, Verb = "runas", Arguments = AdminRestartArguments(App.Portable) };
                using (var process = System.Diagnostics.Process.Start(psi))
                    return process != null;
            }
            catch { return false; }
        }
        static bool IsAdmin()
        {
            try { using (var id = System.Security.Principal.WindowsIdentity.GetCurrent()) return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        static string GuardReason(CleanTarget t)
        {
            if (t.Guard == null) return null;
            try { return t.Guard(); }
            catch { return "note_guard_failed"; }
        }

        public CleanResult Clean(CleanTarget t)
        {
            var r = new CleanResult { Key = t.Key, State = ItemState.Done };
            // the Microsoft Store edition runs without administrator rights, so system-wide items are skipped there (the installer/portable edition cleans them)
            if (StoreLocked(t.Key)) { r.State = ItemState.Skipped; r.Notes.Add("note_admin_needed"); return r; }
            if (Cancel) { r.State = ItemState.Skipped; return r; }
            locked = 0; scheduled = 0; toolCancel = Cancel;
            RefreshProtected();
            string why = GuardReason(t);
            if (why != null) { r.State = ItemState.Skipped; r.Notes.Add(why); return r; }
            if (Cancel) { r.State = ItemState.Skipped; return r; }
            var directSnapshot = new List<FileOps.CacheItem>();
            var folderSnapshot = new List<FolderAction>();
            long directBefore, folderBefore, directRemoved = 0, folderRemoved = 0;
            var budget = new FolderBudget(FolderEntryBudget);
            bool captureFailed;
            long before = MeasureCore(t, directSnapshot, folderSnapshot, out directBefore, out folderBefore, out captureFailed, budget);
            if (Cancel) { r.State = ItemState.Skipped; return r; }
            if (budget.Exhausted || captureFailed)
            {
                // An earlier complete root is not permission to run an
                // incomplete target or its preparation/custom actions.
                r.State = ItemState.Partial;
                r.Locked = Math.Max(1, locked);
                r.Notes.Add(budget.Exhausted ? "note_capture_budget" : "note_capture_failed");
                return r;
            }
            long driveBefore = t.MeasureByDrive ? FreeSpace() : 0;
            // Capture can take time. Recheck the safety state immediately
            // before any target preparation or destructive action.
            why = GuardReason(t);
            if (why != null) { r.State = ItemState.Skipped; r.Notes.Add(why); return r; }
            if (Cancel) { r.State = ItemState.Skipped; return r; }
            bool isTemp = t.Key == "usertemp" || t.Key == "wintemp";
            bool started = false, preparationFailed = false;
            try
            {
                var steps = new[] { t.Before, t.Custom };
                for (int stepIndex = 0; stepIndex < steps.Length; stepIndex++)
                {
                    if (Cancel) break;
                    var step = steps[stepIndex];
                    if (step == null) continue;
                    started = true;
                    try { step(); }
                    catch (CleanException ce)
                    {
                        r.State = ItemState.Partial; r.Notes.Add(ce.Message);
                        if (stepIndex == 0) { preparationFailed = true; break; }
                    }
                    catch (Exception ex)
                    {
                        r.State = ItemState.Partial; r.Notes.Add(Friendly(ex));
                        if (stepIndex == 0) { preparationFailed = true; break; }
                    }
                }
                // Before is a prerequisite; independent Custom failure keeps
                // its existing partial-clean behavior.
                if (!Cancel && !preparationFailed && t.Folders != null && !t.NoFolderClear)
                {
                    started = true;
                    foreach (var folder in folderSnapshot)
                    {
                        if (Cancel) break;
                        // Revalidate the exact measured root, not a fresh provider result.
                        // A rejected root cannot contribute to the logical cleanup estimate.
                        if (!FileOps.WithPlainDirectory(folder.Path, folder.Id, id =>
                        {
                            if (Cancel) return false;
                            folderRemoved += ExecuteFolder(folder);
                            return true;
                        }, folder.Directories)) locked++;
                    }
                }
                if (!Cancel && !preparationFailed && t.Files != null)
                {
                    started = true;
                    foreach (var item in directSnapshot)
                    {
                        if (Cancel) break;
                        if (IsProtectedFile(item.Path)) continue;
                        if (FileOps.DeleteDirectItem(item, () => Cancel)) directRemoved += item.Bytes;
                        else locked++;
                    }
                }
            }
            finally
            {
                // A preparation step may have stopped services; always run its teardown.
                if (started && t.After != null)
                    try { t.After(); } catch (Exception ex) { r.State = ItemState.Partial; r.Notes.Add(Friendly(ex)); }
            }
            // Never interpret a cancelled measurement as zero remaining bytes.
            // A separate non-cancelled measuring instance does not reset this operation's cancellation flag.
            long directAfter, folderAfter;
            t.Size = new Cleaner { SkipRecentTemp = SkipRecentTemp }.MeasureCore(t, null, null, out directAfter, out folderAfter, out _);
            // Scope changes alone are not evidence of removal. Folder and
            // explicit-file bytes count only successful verified dispositions.
            r.Freed = Math.Max(0, (before - directBefore - folderBefore) - (t.Size - directAfter - folderAfter)) +
                directRemoved + folderRemoved;
            if (t.MeasureByDrive && !preparationFailed) { r.Freed = Math.Max(0, FreeSpace() - driveBefore); t.Size = 0; }
            // Preparation did not authorize any cleanup. A changed custom
            // estimate or drive free space cannot be attributed to removal.
            if (preparationFailed) r.Freed = 0;
            r.Locked = locked;
            r.Scheduled = scheduled;
            if ((locked > 0 || scheduled > 0 || Cancel) && r.State == ItemState.Done) r.State = ItemState.Partial;
            if (isTemp && SkipRecentTemp && t.Size > 0) r.Notes.Add("note_recent");
            return r;
        }

        public static string Friendly(Exception ex)
        {
            if (ex is UnauthorizedAccessException) return "err_access";
            if (ex is FileNotFoundException || ex is DirectoryNotFoundException) return "err_gone";
            var io = ex as IOException;
            if (io != null) { int code = Marshal.GetHRForException(io) & 0xFFFF; if (code == 32 || code == 33) return "err_inuse"; }
            var m = ex.Message ?? "";
            return m.Length > 110 ? m.Substring(0, 107) + "..." : m;
        }
    }

    public class CleanException : Exception { public CleanException(string key) : base(key) { } }

    // ===================================================================== ORGANIZER
    public class PlanItem
    {
        public string File { get; set; }
        public string Folder { get; set; }
        public string Destination { get; set; }
        public string Size { get; set; }
        public long Bytes { get; set; }
        public string Source;
        public string DestDir;
    }

    public class OrgOutcome { public int Moved; public List<string> Skipped = new List<string>(); public string UndoFile; }

    public static class Organizer
    {
        static readonly HashSet<string> SkipExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".crdownload", ".part", ".partial", ".tmp", ".download", ".opdownload", ".!ut", ".aria2", ".lnk", ".url", ".ini", ".sys" };

        public static Dictionary<string, string> BuildMap(IEnumerable<OrgRule> rules)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rules)
            {
                var name = CleanName(r.Name);
                if (name.Length == 0 || string.IsNullOrEmpty(r.Extensions)) continue;
                foreach (var raw in r.Extensions.Split(new[] { ',', ' ', ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var e = raw.Trim().TrimStart('*').TrimStart('.');
                    if (e.Length > 0 && !map.ContainsKey("." + e)) map["." + e] = name;
                }
            }
            return map;
        }

        public static string CleanName(string name)
        {
            if (name == null) return "";
            var bad = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (var c in name.Trim()) sb.Append(Array.IndexOf(bad, c) >= 0 ? '-' : c);
            var s = sb.ToString().Trim().TrimEnd('.');
            return s;
        }

        public static string DateFolder(DateTime dt, int format)
        {
            var inv = CultureInfo.InvariantCulture;
            switch (format)
            {
                case 1: return dt.ToString("yyyy-MM", inv);
                case 2: return dt.ToString("yyyy", inv) + Path.DirectorySeparatorChar + dt.ToString("MMMM", inv);
                default: return dt.ToString("yyyy", inv) + Path.DirectorySeparatorChar + dt.ToString("MM - MMMM", inv);
            }
        }

        public static List<PlanItem> Plan(IEnumerable<OrgFolder> folders, IEnumerable<OrgRule> rules, string othersName, int dateFormat)
        {
            var plan = new List<PlanItem>();
            var map = BuildMap(rules);
            var others = CleanName(othersName); if (others.Length == 0) others = "Others";
            var cutoff = DateTime.Now.AddMinutes(-2);
            foreach (var f in folders)
            {
                if (!f.Enabled || string.IsNullOrEmpty(f.Path) || !Directory.Exists(f.Path) || FileOps.RecoveryPathProtected(f.Path)) continue;
                FileInfo[] files;
                try { files = new DirectoryInfo(f.Path).GetFiles(); } catch { continue; }
                foreach (var file in files)
                {
                    if ((file.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || FileOps.RecoveryNameInPath(file.FullName)) continue;
                    if (SkipExt.Contains(file.Extension) || file.LastWriteTime > cutoff) continue;
                    string sub;
                    if (f.ByDate) sub = DateFolder(file.LastWriteTime, dateFormat);
                    else { if (!map.TryGetValue(file.Extension, out sub)) sub = others; }
                    if (FileOps.RecoveryPathProtected(Path.Combine(f.Path, sub))) continue;
                    plan.Add(new PlanItem
                    {
                        File = file.Name, Folder = f.Name, Destination = f.Name + Path.DirectorySeparatorChar + sub, Size = Fmt.Size(file.Length),
                        Bytes = file.Length, Source = file.FullName, DestDir = Path.Combine(f.Path, sub)
                    });
                }
            }
            return plan;
        }

        public static string UniquePath(string path)
        {
            if (!System.IO.File.Exists(path) && !Directory.Exists(path)) return path;
            string dir = Path.GetDirectoryName(path), b = Path.GetFileNameWithoutExtension(path), e = Path.GetExtension(path);
            for (int n = 1; ; n++)
            {
                var c = Path.Combine(dir, b + " (" + n + ")" + e);
                if (!System.IO.File.Exists(c) && !Directory.Exists(c)) return c;
            }
        }

        public static OrgOutcome Run(List<PlanItem> plan, Func<bool> cancel, Action<int, int, PlanItem> progress)
        {
            var res = new OrgOutcome();
            if (plan.Count == 0) return res;
            Directory.CreateDirectory(AppInfo.UndoDir);
            string journal = Path.Combine(AppInfo.UndoDir, "undo_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fffffff") + "_" + Guid.NewGuid().ToString("N") + ".tsv");
            int i = 0;
            using (var stream = new FileStream(journal, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                foreach (var p in plan)
                {
                    if (cancel != null && cancel()) break;
                    i++;
                    string dest;
                    try
                    {
                        if (FileOps.RecoveryPathProtected(p.Source) || FileOps.RecoveryPathProtected(p.DestDir) ||
                            FileOps.RecoveryPathProtected(Path.Combine(p.DestDir, p.File))) throw new UnauthorizedAccessException();
                        if (!System.IO.File.Exists(p.Source)) throw new FileNotFoundException();
                        Directory.CreateDirectory(p.DestDir);
                        dest = UniquePath(Path.Combine(p.DestDir, p.File));
                    }
                    catch (Exception ex) { res.Skipped.Add(p.File + "|" + Cleaner.Friendly(ex)); continue; }
                    long checkpoint = stream.Position;
                    try
                    {
                        writer.WriteLine(p.Source + "\t" + dest);
                        writer.Flush();
                        stream.Flush(true); // Never move a file before its recovery entry is on disk.
                    }
                    catch (Exception ex) { Log.Error("Organizer journal", ex); res.Skipped.Add(p.File + "|err_undo_record"); break; }
                    try { System.IO.File.Move(p.Source, dest); res.Moved++; }
                    catch (Exception ex)
                    {
                        res.Skipped.Add(p.File + "|" + Cleaner.Friendly(ex));
                        try { stream.SetLength(checkpoint); stream.Position = checkpoint; stream.Flush(true); }
                        catch (Exception journalError) { Log.Error("Organizer journal truncate", journalError); break; }
                    }
                    if (progress != null) progress(i, plan.Count, p);
                }
            }
            if (res.Moved > 0) res.UndoFile = journal;
            else { try { System.IO.File.Delete(journal); } catch (Exception ex) { Log.Error("Organizer empty journal", ex); } }
            return res;
        }

        public static string LastUndoFile()
        {
            try
            {
                if (!Directory.Exists(AppInfo.UndoDir)) return null;
                return Directory.GetFiles(AppInfo.UndoDir, "undo_*.tsv").OrderByDescending(x => x).FirstOrDefault();
            }
            catch { return null; }
        }

        public static int UndoCount(string file)
        {
            try { return System.IO.File.ReadAllLines(file).Count(l => l.Contains("\t")); } catch { return 0; }
        }

        public static OrgOutcome Undo(string file, Action<int, int> progress)
        {
            var res = new OrgOutcome { UndoFile = file };
            if (FileOps.RecoveryPathProtected(file)) { res.Skipped.Add("Recovery|err_access"); return res; }
            var lines = System.IO.File.ReadAllLines(file).Where(l => !string.IsNullOrWhiteSpace(l)).Reverse().ToList();
            var pending = new List<string>();
            var touched = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int i = 0;
            foreach (var l in lines)
            {
                i++;
                var parts = l.Split('\t');
                string from = parts[0];
                try
                {
                    if (parts.Length != 2 || !Path.IsPathRooted(from) || !Path.IsPathRooted(parts[1])) throw new CleanException("err_undo_record");
                    string to = parts[1];
                    if (FileOps.RecoveryPathProtected(from) || FileOps.RecoveryPathProtected(to)) throw new CleanException("err_access");
                    bool originalExists = System.IO.File.Exists(from);
                    bool destinationExists = System.IO.File.Exists(to);
                    // The move may not have run, or an earlier retry may already have restored it.
                    if (originalExists && !destinationExists) continue;
                    if (!destinationExists) throw new CleanException("err_gone");
                    if (originalExists || Directory.Exists(from)) throw new CleanException("err_exists");
                    System.IO.File.Move(to, from);
                    res.Moved++;
                    touched[Path.GetDirectoryName(to)] = Path.GetDirectoryName(from);
                }
                catch (Exception ex)
                {
                    pending.Add(l);
                    var ce = ex as CleanException;
                    string label; try { label = Path.GetFileName(from); } catch { label = "Recovery"; }
                    res.Skipped.Add(label + "|" + (ce == null ? Cleaner.Friendly(ex) : ce.Message));
                }
                finally { if (progress != null) progress(i, lines.Count); }
            }
            foreach (var kv in touched)
            {
                string root = kv.Value.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, cur = kv.Key;
                while (cur != null && cur.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var d = new DirectoryInfo(cur);
                        if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0 || d.GetFileSystemInfos().Length != 0) break;
                        d.Delete();
                    }
                    catch { break; }
                    cur = Path.GetDirectoryName(cur);
                }
            }
            try
            {
                if (pending.Count > 0)
                {
                    pending.Reverse();
                    DurableText.Write(file, string.Join(Environment.NewLine, pending) + Environment.NewLine);
                }
                else
                {
                    System.IO.File.Move(file, file + ".done");
                    res.UndoFile = null;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Organizer undo journal", ex);
                res.Skipped.Add("Recovery|err_undo_record");
            }
            return res;
        }

    }

    // ===================================================================== MEMORY
    public class ProcRow
    {
        public string App { get; set; }
        public string RAM { get; set; }
        public double RamMB { get; set; }
        public int Procs { get; set; }
        public string Description { get; set; }
        public string Status { get; set; }
        public bool Protected;
    }

    public static class Memory
    {
        public static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "idle", "system", "secure system", "registry", "memory compression", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
            "lsaiso", "svchost", "dwm", "explorer", "fontdrvhost", "sihost", "ctfmon", "taskhostw", "runtimebroker", "searchhost",
            "searchindexer", "searchapp", "startmenuexperiencehost", "shellexperiencehost", "textinputhost", "securityhealthservice",
            "securityhealthsystray", "msmpeng", "nissrv", "mpdefendercoreservice", "spoolsv", "audiodg", "conhost", "dllhost", "wudfhost",
            "smartscreen", "lsm", "wmiprvse", "applicationframehost", "vmmem", "vmmemwsl", "msedgewebview2", "kemas"
        };

        // Windows Explorer and the other desktop-shell processes: never trimmed and never ended by KEMAS, whatever the list above says
        static readonly HashSet<string> Shell = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "explorer", "dwm", "sihost", "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp", "textinputhost", "ctfmon", "taskhostw", "applicationframehost", "runtimebroker", "winlogon", "csrss", "fontdrvhost" };
        public static bool IsShell(string name) { return !string.IsNullOrEmpty(name) && Shell.Contains(name.Replace(".exe", "")); }

        // only ordinary user apps are ever trimmed: not shell processes, and nothing that lives in the Windows folder (or whose path cannot be read)
        static bool SafeToTrim(Process p)
        {
            try
            {
                if (IsShell(SafeName(p)) || Protected.Contains(SafeName(p))) return false;
                string path = p.MainModule.FileName;
                string win = Cleaner.Win.TrimEnd('\\') + "\\";
                return !string.IsNullOrEmpty(path) && !path.StartsWith(win, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static void Info(out double total, out double free, out int pct)
        {
            var m = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX)) };
            if (Native.GlobalMemoryStatusEx(ref m)) { total = m.ullTotalPhys; free = m.ullAvailPhys; pct = (int)m.dwMemoryLoad; }
            else { total = 1; free = 1; pct = 0; }
        }

        public static List<ProcRow> Groups()
        {
            var rows = new List<ProcRow>();
            Process[] all;
            try { all = Process.GetProcesses(); } catch { return rows; }
            int me = Process.GetCurrentProcess().Id;
            var firstOf = new Dictionary<ProcRow, Process>();
            foreach (var g in all.Where(p => p.Id > 4).GroupBy(p => SafeName(p), StringComparer.OrdinalIgnoreCase))
            {
                long sum = 0;
                foreach (var p in g) { try { sum += p.WorkingSet64; } catch { } }
                bool prot = Protected.Contains(g.Key) || g.Any(p => p.Id == me);
                var row = new ProcRow { App = g.Key, Procs = g.Count(), RamMB = Math.Round(sum / 1048576.0, 1), RAM = Fmt.Size(sum), Description = "", Protected = prot,
                    Status = prot ? "protected" : "canclose" };
                rows.Add(row);
                firstOf[row] = g.First();
            }
            var top = rows.OrderByDescending(r => r.RamMB).Take(60).ToList();
            // reading the file description opens each module, so only do it for the rows that are shown
            foreach (var r in top) { try { r.Description = firstOf[r].MainModule.FileVersionInfo.FileDescription ?? ""; } catch { } }
            foreach (var p in all) { try { p.Dispose(); } catch { } }
            return top;
        }

        static string SafeName(Process p) { try { return p.ProcessName; } catch { return "?"; } }

        public static long Trim(Action<double> progress)
        {
            double t, before, after; int pct;
            Info(out t, out before, out pct);
            var procs = Process.GetProcesses();
            int mySession = 0; try { mySession = Process.GetCurrentProcess().SessionId; } catch { }
            for (int i = 0; i < procs.Length; i++)
            {
                // Gentle trim: only ordinary apps the user can see (a window, in this desktop session, using real memory).
                // Never the desktop shell, window manager, services, drivers or anything without a window - trimming those can blank the wallpaper.
                try
                {
                    var p = procs[i];
                    if (SafeToTrim(p) && p.SessionId == mySession && p.SessionId != 0 && p.MainWindowHandle != IntPtr.Zero && p.WorkingSet64 > 80L * 1048576)
                        Native.EmptyWorkingSet(p.Handle);
                }
                catch { }
                try { procs[i].Dispose(); } catch { }
                if (progress != null && i % 8 == 0) progress((double)i / procs.Length);
            }
            System.Threading.Thread.Sleep(600);
            Native.RefreshDesktop();
            Info(out t, out after, out pct);
            return (long)Math.Max(0, after - before);
        }

        public static int Kill(string name)
        {
            int killed = 0, me = Process.GetCurrentProcess().Id;
            if (IsShell(name) || Protected.Contains(name)) return 0;
            foreach (var p in Process.GetProcessesByName(name))
            {
                try { if (p.Id != me) { p.Kill(); killed++; } } catch { }
                finally { p.Dispose(); }
            }
            return killed;
        }
    }

    // ===================================================================== PROGRAMS
    public class AppRow
    {
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public string Size { get; set; }
        public double SizeMB { get; set; }
        public string Installed { get; set; }
        public string InstallSort { get; set; }
        public string Uninstall;
    }

    public static class Programs
    {
        public static List<AppRow> List()
        {
            var rows = new Dictionary<string, AppRow>(StringComparer.OrdinalIgnoreCase);
            var roots = new[] {
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64), Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32),
                Tuple.Create(RegistryHive.CurrentUser, RegistryView.Default) };
            foreach (var r in roots)
            {
                try
                {
                    using (var bk = RegistryKey.OpenBaseKey(r.Item1, r.Item2))
                    using (var k = bk.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (k == null) continue;
                        foreach (var sub in k.GetSubKeyNames())
                        {
                            try
                            {
                                using (var s = k.OpenSubKey(sub))
                                {
                                    var name = s.GetValue("DisplayName") as string;
                                    var un = s.GetValue("UninstallString") as string;
                                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(un)) continue;
                                    if (Convert.ToInt32(s.GetValue("SystemComponent", 0)) == 1 || s.GetValue("ParentKeyName") != null) continue;
                                    if (rows.ContainsKey(name)) continue;
                                    double kb = 0; try { kb = Convert.ToDouble(s.GetValue("EstimatedSize", 0)); } catch { }
                                    string date = s.GetValue("InstallDate") as string ?? "", nice = "";
                                    DateTime dt;
                                    if (date.Length == 8 && DateTime.TryParseExact(date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                                        nice = dt.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
                                    else date = "";
                                    rows[name] = new AppRow { Name = name, Publisher = s.GetValue("Publisher") as string ?? "", Version = s.GetValue("DisplayVersion") as string ?? "",
                                        SizeMB = Math.Round(kb / 1024, 1), Size = kb > 0 ? Fmt.Size(kb * 1024) : "-", Installed = nice, InstallSort = date, Uninstall = un };
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
            return rows.Values.OrderByDescending(a => a.SizeMB).ToList();
        }

        public static void StartUninstall(AppRow a)
        {
            var cmd = System.Text.RegularExpressions.Regex.Replace(a.Uninstall, @"(?i)msiexec(\.exe)?\s+/I", "MsiExec.exe /X");
            var psi = new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { CreateNoWindow = true, UseShellExecute = false };
            Process.Start(psi);
        }
    }

    // ===================================================================== STARTUP APPS
    public class StartupItem
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public string Location { get; set; }
        public bool Enabled { get; set; }
        public RegistryHive Hive;
        public RegistryView View;
        public bool StoreAdminLocked { get { return AppInfo.IsStore && Hive == RegistryHive.LocalMachine; } }
        public string ApprovedKey;     // StartupApproved\Run | Run32 | StartupFolder
        public string ValueName;
        public int Tag;
        public string ImpactText { get; set; }
        public Brush ImpactBrush { get; set; }
        public Brush ImpactBg { get; set; }
    }

    public static class Startup
    {
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        public static List<StartupItem> List()
        {
            var list = new List<StartupItem>();
            AddRun(list, RegistryHive.CurrentUser, RegistryView.Default, "Run", "User");
            AddRun(list, RegistryHive.LocalMachine, RegistryView.Registry64, "Run", "All users");
            AddRun(list, RegistryHive.LocalMachine, RegistryView.Registry32, "Run32", "All users (32-bit)");
            AddFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, "Startup folder");
            AddFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, "Startup folder (all users)");
            return list.Where(i => !i.Name.Equals("KEMAS", StringComparison.OrdinalIgnoreCase)).OrderBy(i => i.Name).ToList();
        }

        static void AddRun(List<StartupItem> list, RegistryHive hive, RegistryView view, string approvedKey, string where)
        {
            try
            {
                using (var bk = RegistryKey.OpenBaseKey(hive, view))
                using (var k = bk.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (k == null) return;
                    foreach (var v in k.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(v)) continue;
                        list.Add(new StartupItem { Name = v, Command = Convert.ToString(k.GetValue(v)), Location = where, Hive = hive, View = view,
                            ApprovedKey = approvedKey, ValueName = v, Enabled = IsEnabled(hive, approvedKey, v) });
                    }
                }
            }
            catch { }
        }

        static void AddFolder(List<StartupItem> list, string dir, RegistryHive hive, string where)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                foreach (var f in Directory.GetFiles(dir))
                {
                    if (Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    var n = Path.GetFileName(f);
                    list.Add(new StartupItem { Name = Path.GetFileNameWithoutExtension(f), Command = f, Location = where, Hive = hive, View = RegistryView.Default,
                        ApprovedKey = "StartupFolder", ValueName = n, Enabled = IsEnabled(hive, "StartupFolder", n) });
                }
            }
            catch { }
        }

        static bool IsEnabled(RegistryHive hive, string approvedKey, string name)
        {
            try
            {
                using (var bk = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                using (var k = bk.OpenSubKey(Approved + approvedKey))
                {
                    var b = k == null ? null : k.GetValue(name) as byte[];
                    if (b == null || b.Length == 0) return true;
                    return (b[0] & 1) == 0;   // 02 / 06 = enabled, 03 / 07 = disabled (same as Task Manager)
                }
            }
            catch { return true; }
        }

        public static void SetEnabled(StartupItem item, bool enabled)
        {
            if (item.StoreAdminLocked) throw new InvalidOperationException("Machine-wide startup items require the installer edition.");
            using (var bk = RegistryKey.OpenBaseKey(item.Hive, RegistryView.Default))
            using (var k = bk.CreateSubKey(Approved + item.ApprovedKey))
            {
                var b = new byte[12];
                b[0] = (byte)(enabled ? 0x02 : 0x03);
                if (!enabled) BitConverter.GetBytes(DateTime.Now.ToFileTimeUtc()).CopyTo(b, 4);
                k.SetValue(item.ValueName, b, RegistryValueKind.Binary);
            }
            item.Enabled = enabled;
        }
    }

    // ===================================================================== STORAGE MAP (4.0)
    public class StorageBlock { public string Key; public long Bytes; public string Path; }
    public class BigFile { public string Name; public string Path; public long Bytes; }
    public class StorageReport { public List<StorageBlock> Blocks = new List<StorageBlock>(); public List<BigFile> Biggest = new List<BigFile>(); public long Used, Free, Total; public string Drive; }

    public static class StorageMap
    {
        /// Walks a folder tree (skipping reparse points and unreadable folders) and keeps the biggest files.
        static long Walk(string root, List<BigFile> top, Func<bool> cancel)
        {
            long sum = 0;
            var stack = new Stack<string>(); stack.Push(root);
            while (stack.Count > 0)
            {
                if (cancel != null && cancel()) break;
                var d = stack.Pop();
                try
                {
                    var di = new DirectoryInfo(d);
                    foreach (var f in di.EnumerateFiles())
                    {
                        try
                        {
                            if ((f.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            long len = f.Length; sum += len;
                            if (top != null && len > 50L * 1024 * 1024)
                            {
                                top.Add(new BigFile { Name = f.Name, Path = f.FullName, Bytes = len });
                                if (top.Count > 40) { top.Sort((a, b) => b.Bytes.CompareTo(a.Bytes)); top.RemoveRange(20, top.Count - 20); }
                            }
                        }
                        catch { }
                    }
                    foreach (var sub in di.EnumerateDirectories())
                        try { if ((sub.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(sub.FullName); } catch { }
                }
                catch { }
            }
            return sum;
        }

        static string Shell(string guid, Environment.SpecialFolder fallback)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                {
                    var v = k == null ? null : k.GetValue(guid) as string;
                    if (!string.IsNullOrEmpty(v)) return Environment.ExpandEnvironmentVariables(v);
                }
            }
            catch { }
            return Environment.GetFolderPath(fallback);
        }

        public static StorageReport Scan(Func<bool> cancel)
        {
            var rep = new StorageReport();
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            rep.Drive = drive.Name.TrimEnd('\\'); rep.Total = drive.TotalSize; rep.Free = drive.AvailableFreeSpace; rep.Used = rep.Total - rep.Free;
            string root = Path.GetPathRoot(Environment.SystemDirectory);
            var folders = new List<Tuple<string, string>> {
                Tuple.Create("videos", Shell("My Video", Environment.SpecialFolder.MyVideos)),
                Tuple.Create("pictures", Shell("My Pictures", Environment.SpecialFolder.MyPictures)),
                Tuple.Create("music", Shell("My Music", Environment.SpecialFolder.MyMusic)),
                Tuple.Create("documents", Shell("Personal", Environment.SpecialFolder.MyDocuments)),
                Tuple.Create("downloads", KnownFolders.Downloads),
                Tuple.Create("desktop", Shell("Desktop", Environment.SpecialFolder.DesktopDirectory)) };
            var top = new List<BigFile>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in folders)
            {
                if (string.IsNullOrEmpty(f.Item2) || !Directory.Exists(f.Item2) || !seen.Add(f.Item2)) continue;
                if (!f.Item2.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;     // only folders on the system drive count toward its map
                rep.Blocks.Add(new StorageBlock { Key = f.Item1, Path = f.Item2, Bytes = Walk(f.Item2, top, cancel) });
            }
            double apps = 0; try { apps = Programs.List().Sum(a => a.SizeMB) * 1024 * 1024; } catch { }
            rep.Blocks.Add(new StorageBlock { Key = "apps", Bytes = (long)apps });
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            rep.Blocks.Add(new StorageBlock { Key = "windows", Path = win, Bytes = Walk(win, null, cancel) });
            long known = rep.Blocks.Sum(b => b.Bytes);
            rep.Blocks.Add(new StorageBlock { Key = "other", Bytes = Math.Max(0, rep.Used - known) });
            rep.Blocks.RemoveAll(b => b.Bytes <= 0);
            rep.Blocks.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            top.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            rep.Biggest = top.Take(8).ToList();
            return rep;
        }
    }

    // daily used-space snapshots for the Storage history line (storage.json, last 60 days)
    [DataContract] public class StorageDay { [DataMember] public string Day = ""; [DataMember] public double UsedGB; }
    [DataContract] public class StorageHistFile { [DataMember] public List<StorageDay> Days = new List<StorageDay>(); }
    public static class StorageHistory
    {
        static string FilePath { get { return Path.Combine(AppInfo.DataDir, "storage.json"); } }
        public static List<StorageDay> Record(long usedBytes)
        {
            var f = new StorageHistFile();
            try { if (File.Exists(FilePath)) f = Json.Read<StorageHistFile>(File.ReadAllText(FilePath)) ?? new StorageHistFile(); } catch { }
            if (f.Days == null) f.Days = new List<StorageDay>();
            string today = DateTime.Today.ToString("yyyy-MM-dd");
            f.Days.RemoveAll(d => d.Day == today);
            f.Days.Add(new StorageDay { Day = today, UsedGB = Math.Round(usedBytes / 1073741824.0, 2) });
            f.Days.Sort((a, b) => string.CompareOrdinal(a.Day, b.Day));
            if (f.Days.Count > 60) f.Days.RemoveRange(0, f.Days.Count - 60);
            try { Directory.CreateDirectory(AppInfo.DataDir); File.WriteAllText(FilePath, Json.Write(f)); } catch { }
            return f.Days;
        }
    }

    // estimated startup impact from the size of the program that starts (Windows does not expose real boot timing to apps)
    public static class StartupImpact
    {
        public static int Level(StartupItem it)
        {
            try
            {
                string cmd = (it.Command ?? "").Trim(), exe;
                if (cmd.StartsWith("\"")) { int e = cmd.IndexOf('"', 1); exe = e > 0 ? cmd.Substring(1, e - 1) : cmd.Trim('"'); }
                else { int e = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); exe = e > 0 ? cmd.Substring(0, e + 4) : cmd; }
                exe = Environment.ExpandEnvironmentVariables(exe);
                if (!File.Exists(exe)) return 1;
                var dir = Path.GetDirectoryName(exe);
                long sz = new FileInfo(exe).Length;
                try { sz += new DirectoryInfo(dir).EnumerateFiles("*.dll").Sum(f => f.Length); } catch { }
                return sz > 150L * 1024 * 1024 ? 3 : sz > 30L * 1024 * 1024 ? 2 : 1;
            }
            catch { return 1; }
        }
    }

    public static class Cpu
    {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        static long pIdle, pKern, pUser;
        /// Whole-system CPU % since the previous call (-1 on the first call or on failure).
        public static int Sample()
        {
            try
            {
                long i, k, u; if (!GetSystemTimes(out i, out k, out u)) return -1;
                long di = i - pIdle, dk = k - pKern, du = u - pUser; bool first = pKern == 0;
                pIdle = i; pKern = k; pUser = u;
                long tot = dk + du; if (first || tot <= 0) return -1;
                return (int)Math.Round(Math.Max(0, Math.Min(100, (tot - di) * 100.0 / tot)));
            }
            catch { return -1; }
        }
    }
}
