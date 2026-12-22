// SaveDeck - core helpers.
// Built for .NET Framework 4.8 with the in-box C# 5 compiler.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SaveDeck
{
    public static class AppPaths
    {
        /// <summary>App release version (also stamped into the exe assembly info).</summary>
        public const string AppVersion = "1.0.20";

        public static string LocalAppData
        {
            get
            {
                string p = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(p)) return p;
                string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return string.IsNullOrEmpty(up) ? p : Path.Combine(up, "AppData", "Local");
            }
        }

        public static string ConfigDir
        {
            get { return Path.Combine(LocalAppData, "CNF-SaveManager"); }
        }

        public static string ConfigFile
        {
            get { return Path.Combine(ConfigDir, "settings.ini"); }
        }
    }

    public sealed class AppConfig
    {
        public string RunnerDir = "";
        public string TitleId = "7952987A";
        public string DisplayMode = "windowed";
        public bool SeriesX = true;
        public bool FpsOverlay = false;
        /// <summary>Hide the world-map cursor (and map mouse click/drag/zoom). On = fix active.</summary>
        public bool HideMapCursor = true;
        /// <summary>Force Xbox button prompts so keyboard key-caps are never previewed.</summary>
        public bool ControllerPrompts = false;
        /// <summary>DLSS Frame Generation multiplier: off, 2x, 3x, 4x.</summary>
        public string FrameGen = "off";
        /// <summary>Frame-rate cap: default (options.ini), 30, 40, 60, 120, 144.</summary>
        public string FrameRateCap = "default";
        public string ActiveProfile = "";
        /// <summary>Automatic isolated backups after play, before switches and before deletes.</summary>
        public bool BackupsEnabled = true;
        /// <summary>Legacy keep-count setting. Backups are rolling now (one "latest" snapshot
        /// per profile, always updated in place), so this no longer controls retention.</summary>
        public int BackupKeep = 1;
        /// <summary>Optional backup folder. Empty uses Documents\SaveDeck Save Backups.</summary>
        public string BackupDir = "";
        /// <summary>Optional Google Drive mirror of backups (off until signed in).</summary>
        public bool CloudEnabled = false;
        public string CloudClientId = "";
        public string CloudClientSecret = "";
        public string CloudRefreshToken = "";
        public string CloudFolderId = "";
        public string CloudEmail = "";
        /// <summary>Local Google Drive for Desktop folder mirror path (no OAuth needed).</summary>
        public string CloudDrivePath = "";
        /// <summary>External-drive mirror folder (e.g. E:\SaveDeck Backups). Empty = not set up.</summary>
        public string ExternalMirrorPath = "";

        public static AppConfig Load(string path)
        {
            AppConfig c = new AppConfig();
            try
            {
                if (!File.Exists(path)) return c;
                bool sawHide = false;
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "runnerdir") c.RunnerDir = v;
                    else if (k == "titleid") c.TitleId = v;
                    else if (k == "displaymode") c.DisplayMode = v;
                    else if (k == "seriesx") c.SeriesX = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                    else if (k == "fpsoverlay") c.FpsOverlay = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                    else if (k == "hidemapcursor") { c.HideMapCursor = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)); sawHide = true; }
                    // Legacy "mapmouse" meant "show the map cursor"; read it inverted so
                    // existing settings keep their exact in-game behaviour.
                    else if (k == "mapmouse" && !sawHide) c.HideMapCursor = !(v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                    else if (k == "controllerprompts") c.ControllerPrompts = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                    else if (k == "framegen") c.FrameGen = v;
                    else if (k == "frameratecap") c.FrameRateCap = v;
                    else if (k == "activeprofile") c.ActiveProfile = v;
                    else if (k == "backups") c.BackupsEnabled = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                    else if (k == "backupkeep")
                    {
                        int keep;
                        if (int.TryParse(v, out keep) && keep > 0) c.BackupKeep = keep;
                    }
                    else if (k == "backupdir") c.BackupDir = v;
                    else if (k == "cloud") c.CloudEnabled = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                    else if (k == "cloudclientid") c.CloudClientId = v;
                    else if (k == "cloudclientsecret") c.CloudClientSecret = UnprotectCloudValue(v);
                    else if (k == "cloudrefresh") c.CloudRefreshToken = UnprotectCloudValue(v);
                    else if (k == "cloudfolder") c.CloudFolderId = v;
                    else if (k == "cloudemail") c.CloudEmail = v;
                    else if (k == "clouddrivepath") c.CloudDrivePath = v;
                    else if (k == "externalmirrorpath") c.ExternalMirrorPath = v;
                }
            }
            catch { }
            return c;
        }

        // Cloud credentials are encrypted at rest with DPAPI (current user) and stored
        // as "dpapi:<base64>". Plain legacy values still load unchanged.
        private static readonly byte[] CloudEntropy = Encoding.UTF8.GetBytes("SaveDeckCloudV1");

        internal static string ProtectCloudValue(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            try
            {
                byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(value), CloudEntropy, DataProtectionScope.CurrentUser);
                return "dpapi:" + Convert.ToBase64String(data);
            }
            catch { return value; }
        }

        internal static string UnprotectCloudValue(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            if (!value.StartsWith("dpapi:", StringComparison.Ordinal)) return value;
            try
            {
                byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(value.Substring(6)), CloudEntropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch { return ""; }
        }

        public void Save(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# SaveDeck settings");
                sb.AppendLine("runnerdir=" + RunnerDir);
                sb.AppendLine("titleid=" + TitleId);
                sb.AppendLine("displaymode=" + DisplayMode);
                sb.AppendLine("seriesx=" + (SeriesX ? "1" : "0"));
                sb.AppendLine("fpsoverlay=" + (FpsOverlay ? "1" : "0"));
                sb.AppendLine("hidemapcursor=" + (HideMapCursor ? "1" : "0"));
                sb.AppendLine("controllerprompts=" + (ControllerPrompts ? "1" : "0"));
                sb.AppendLine("framegen=" + (FrameGen ?? "off"));
                sb.AppendLine("frameratecap=" + (FrameRateCap ?? "default"));
                sb.AppendLine("activeprofile=" + ActiveProfile);
                sb.AppendLine("backups=" + (BackupsEnabled ? "1" : "0"));
                sb.AppendLine("backupkeep=" + BackupKeep);
                sb.AppendLine("backupdir=" + (BackupDir ?? ""));
                sb.AppendLine("cloud=" + (CloudEnabled ? "1" : "0"));
                sb.AppendLine("cloudclientid=" + (CloudClientId ?? ""));
                sb.AppendLine("cloudclientsecret=" + ProtectCloudValue(CloudClientSecret));
                sb.AppendLine("cloudrefresh=" + ProtectCloudValue(CloudRefreshToken));
                sb.AppendLine("cloudfolder=" + (CloudFolderId ?? ""));
                sb.AppendLine("cloudemail=" + (CloudEmail ?? ""));
                sb.AppendLine("clouddrivepath=" + (CloudDrivePath ?? ""));
                sb.AppendLine("externalmirrorpath=" + (ExternalMirrorPath ?? ""));
                // Atomic save: a crash mid-write must never truncate the settings file.
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            catch { }
        }
    }

    public static class Runners
    {
        public const string PortWatchUrl = "https://portwatch-vi.xyz/";

        public static string[] Candidates()
        {
            string l = AppPaths.LocalAppData;
            return new string[]
            {
                Path.Combine(l, "CNF-Larp"),
                Path.Combine(l, "CNF-Larp-Community"),
                Path.Combine(l, "CNF-Larp-AMD"),
                Path.Combine(l, "Larp"),
                Path.Combine(l, "vodka"),
                Path.Combine(l, "VODKA"),
                Path.Combine(l, "Vodka")
            };
        }

        public static string LarpExe(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return "";
            string p = Path.Combine(dir, "bin", "larp.exe");
            if (File.Exists(p)) return p;
            p = Path.Combine(dir, "vodka.exe");
            if (File.Exists(p)) return p;
            p = Path.Combine(dir, "bin", "vodka.exe");
            if (File.Exists(p)) return p;
            return "";
        }

        public static bool IsRunner(string dir)
        {
            return LarpExe(dir).Length > 0;
        }

        public static bool IsVodka(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            if (File.Exists(Path.Combine(dir, "bin", "larp.exe"))) return false;
            return File.Exists(Path.Combine(dir, "vodka.exe")) || File.Exists(Path.Combine(dir, "bin", "vodka.exe"));
        }

        public static string DetectVodka(string preferred)
        {
            if (IsVodka(preferred)) return preferred;
            string l = AppPaths.LocalAppData;
            string[] list = new string[]
            {
                preferred ?? "",
                Path.Combine(l, "vodka"),
                Path.Combine(l, "VODKA"),
                Path.Combine(l, "Vodka")
            };
            foreach (string c in list) if (!string.IsNullOrEmpty(c) && IsVodka(c)) return c;
            foreach (string c in list) if (!string.IsNullOrEmpty(c) && Directory.Exists(c)) return c;
            return Path.Combine(l, "vodka");
        }

        public static string Detect(string preferred)
        {
            if (IsRunner(preferred)) return preferred;
            // Keep an explicitly configured install even when it is incomplete or its folder was
            // deleted by mistake (for example after restoring a save set). Silently switching to
            // another candidate such as CNF-Larp-Community would send profile restores to the
            // wrong folder and persist that wrong path in the settings.
            if (LooksConfigured(preferred)) return preferred;
            string[] list = Candidates();
            foreach (string c in list) if (IsRunner(c)) return c;
            foreach (string c in list) if (Directory.Exists(c)) return c;
            return list[0];
        }

        private static bool LooksConfigured(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                string trimmed = dir.TrimEnd('\\');
                if (trimmed.Length < 2 || !Path.IsPathRooted(trimmed)) return false;
                string parent = Path.GetDirectoryName(trimmed);
                return !string.IsNullOrEmpty(parent) && Directory.Exists(parent);
            }
            catch { return false; }
        }
    }

    /// <summary>Create, read and remove directory junctions without elevation.</summary>
    public static class Junction
    {
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        private const uint FSCTL_GET_REPARSE_POINT = 0x000900A8;
        private const int IO_REPARSE_TAG_MOUNT_POINT = unchecked((int)0xA0000003);
        private const int IO_REPARSE_TAG_SYMLINK = unchecked((int)0xA000000C);
        private const int MAX_BUFFER = 16 * 1024;

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(
            string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
            uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            SafeFileHandle hDevice, uint dwIoControlCode,
            IntPtr lpInBuffer, int nInBufferSize,
            IntPtr lpOutBuffer, int nOutBufferSize,
            out int lpBytesReturned, IntPtr lpOverlapped);

        public static bool IsJunction(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch { return false; }
        }

        public static string GetTarget(string path)
        {
            if (!IsJunction(path)) return null;
            SafeFileHandle h = CreateFile(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
            if (h.IsInvalid) return null;
            IntPtr buf = IntPtr.Zero;
            try
            {
                buf = Marshal.AllocHGlobal(MAX_BUFFER);
                int returned;
                if (!DeviceIoControl(h, FSCTL_GET_REPARSE_POINT, IntPtr.Zero, 0, buf, MAX_BUFFER, out returned, IntPtr.Zero))
                    return null;
                int tag = Marshal.ReadInt32(buf);
                if (tag != IO_REPARSE_TAG_MOUNT_POINT && tag != IO_REPARSE_TAG_SYMLINK) return null;
                int subOff = (int)(ushort)Marshal.ReadInt16(buf, 8);
                int subLen = (int)(ushort)Marshal.ReadInt16(buf, 10);
                int printOff = (int)(ushort)Marshal.ReadInt16(buf, 12);
                int printLen = (int)(ushort)Marshal.ReadInt16(buf, 14);
                string name = null;
                if (printLen > 1)
                    name = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 16 + printOff), printLen / 2);
                if (string.IsNullOrEmpty(name) && subLen > 1)
                {
                    name = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 16 + subOff), subLen / 2);
                    if (name != null && name.StartsWith(@"\??\")) name = name.Substring(4);
                }
                return name;
            }
            catch { return null; }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                h.Dispose();
            }
        }

        public static void Create(string link, string target)
        {
            // mklink runs under cmd.exe, which expands %VAR% even inside quotes and would
            // create a junction to the expanded folder instead of the intended one.
            if ((link != null && (link.IndexOf('%') >= 0 || link.IndexOf('"') >= 0)) ||
                (target != null && (target.IndexOf('%') >= 0 || target.IndexOf('"') >= 0)))
                throw new IOException("A profile path containing '%' or a quote cannot be linked safely:\n" +
                    link + "\n-> " + target);
            string parent = Path.GetDirectoryName(link);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            if (Directory.Exists(link) || File.Exists(link))
                throw new IOException("Cannot create the link because the path already exists:\n" + link);
            if (!Directory.Exists(target))
                throw new DirectoryNotFoundException("The profile folder does not exist:\n" + target);

            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                string so = p.StandardOutput.ReadToEnd();
                string se = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0)
                    throw new IOException("Could not create the junction.\n" + (se + " " + so).Trim());
            }
        }

        /// <summary>Removes only the junction, never the folder it points at.</summary>
        public static void Remove(string link)
        {
            if (!Directory.Exists(link)) return;
            if (!IsJunction(link))
                throw new IOException("Refusing to delete a real folder:\n" + link);
            Directory.Delete(link, false);
        }
    }

    public static class FileUtil
    {
        /// <summary>
        /// Copies a folder tree. Junction/symlink folders are followed, with a visited set
        /// so a self-referencing link can never loop.
        /// </summary>
        public static long CopyTree(string source, string dest, Action<string> progress, string label)
        {
            if (!Directory.Exists(source)) return 0;
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return CopyDir(source, dest, visited, progress, label);
        }

        private static long CopyDir(string src, string dst, HashSet<string> visited, Action<string> progress, string label)
        {
            if (IsBrokenLink(src)) return 0;
            string canon;
            try { canon = Path.GetFullPath(src).TrimEnd('\\'); }
            catch { return 0; }
            Directory.CreateDirectory(dst);
            if (!visited.Add(canon)) return 0;
            if (progress != null) progress(label);

            long total = 0;
            foreach (string file in Directory.GetFiles(src))
            {
                string to = Path.Combine(dst, Path.GetFileName(file));
                File.Copy(file, to, true);
                try { total += new FileInfo(to).Length; } catch { }
            }

            foreach (string child in Directory.GetDirectories(src))
            {
                string real = child;
                if (Junction.IsJunction(child))
                {
                    real = Junction.GetTarget(child);
                    if (string.IsNullOrEmpty(real)) continue;
                    if (!Path.IsPathRooted(real))
                        real = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(child), real));
                    if (!Directory.Exists(real)) continue;
                }
                total += CopyDir(real, Path.Combine(dst, Path.GetFileName(child)), visited, progress,
                    label + "\\" + Path.GetFileName(child));
            }
            return total;
        }

        public static long DirectorySize(string dir)
        {
            if (!Directory.Exists(dir)) return 0;
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return SizeDir(dir, visited);
        }

        private static long SizeDir(string src, HashSet<string> visited)
        {
            if (IsBrokenLink(src)) return 0;
            string canon;
            try { canon = Path.GetFullPath(src).TrimEnd('\\'); }
            catch { return 0; }
            if (!visited.Add(canon)) return 0;

            long total = 0;
            try
            {
                foreach (string file in Directory.GetFiles(src))
                {
                    try { total += new FileInfo(file).Length; } catch { }
                }
                foreach (string child in Directory.GetDirectories(src))
                {
                    string real = child;
                    if (Junction.IsJunction(child))
                    {
                        real = Junction.GetTarget(child);
                        if (string.IsNullOrEmpty(real)) continue;
                        if (!Path.IsPathRooted(real))
                            real = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(child), real));
                        if (!Directory.Exists(real)) continue;
                    }
                    total += SizeDir(real, visited);
                }
            }
            catch { }
            return total;
        }

        /// <summary>
        /// Deletes a folder tree without ever following a junction/symlink.
        /// A junction is removed as a link; the folder it points at is left untouched.
        /// </summary>
        public static void DeleteTreeSafe(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (!Directory.Exists(path) && !File.Exists(path)) return;
            DeleteEntry(path);
        }

        private static void DeleteEntry(string path)
        {
            FileAttributes attrs;
            try { attrs = File.GetAttributes(path); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }

            bool isDir = (attrs & FileAttributes.Directory) != 0;
            bool isLink = (attrs & FileAttributes.ReparsePoint) != 0;

            if (isLink)
            {
                // Remove the link itself only. Directory.Delete(link, false) is what
                // Junction.Remove uses, and the self-test proves the target survives.
                if (isDir) Directory.Delete(path, false);
                else File.Delete(path);
                return;
            }

            if (!isDir)
            {
                if ((attrs & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
                File.Delete(path);
                return;
            }

            string[] children;
            try { children = Directory.GetFileSystemEntries(path); }
            catch (UnauthorizedAccessException)
            {
                attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
                children = Directory.GetFileSystemEntries(path);
            }

            foreach (string child in children) DeleteEntry(child);

            attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            Directory.Delete(path, false);
        }

        /// <summary>
        /// True when the folder exists and contains at least one file anywhere below it.
        /// Junctions are followed, loop-safe, and the walk stops at the first file, so this
        /// is cheap even for large save folders.
        /// </summary>
        public static bool ContainsFile(string dir)
        {
            if (!Directory.Exists(dir)) return false;
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return ContainsFileDir(dir, visited);
        }

        private static bool ContainsFileDir(string src, HashSet<string> visited)
        {
            string canon;
            try { canon = Path.GetFullPath(src).TrimEnd('\\'); }
            catch { return false; }
            if (!visited.Add(canon)) return false;

            try
            {
                if (Directory.GetFiles(src).Length > 0) return true;
                foreach (string child in Directory.GetDirectories(src))
                {
                    string real = child;
                    if (Junction.IsJunction(child))
                    {
                        real = Junction.GetTarget(child);
                        if (string.IsNullOrEmpty(real)) continue;
                        if (!Path.IsPathRooted(real))
                            real = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(child), real));
                        if (!Directory.Exists(real)) continue;
                    }
                    if (ContainsFileDir(real, visited)) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Finds the most recently written file anywhere under a folder (junctions followed,
        /// loop-safe). Returns false when the folder holds no files. Used to show the newest
        /// real save on disk, so a session that failed to write a save is obvious.
        /// </summary>
        public static bool TryNewestFile(string dir, out string path, out DateTime time)
        {
            return TryNewestFile(dir, null, out path, out time);
        }

        /// <summary>Same as above, but only files accepted by the predicate are considered.</summary>
        public static bool TryNewestFile(string dir, Func<string, bool> include,
            out string path, out DateTime time)
        {
            path = null;
            time = DateTime.MinValue;
            if (!Directory.Exists(dir)) return false;
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool found = false;
            NewestFileDir(dir, visited, include, ref path, ref time, ref found);
            return found;
        }

        private static void NewestFileDir(string src, HashSet<string> visited,
            Func<string, bool> include, ref string path, ref DateTime time, ref bool found)
        {
            if (IsBrokenLink(src)) return;
            string canon;
            try { canon = Path.GetFullPath(src).TrimEnd('\\'); }
            catch { return; }
            if (!visited.Add(canon)) return;

            try
            {
                foreach (string file in Directory.GetFiles(src))
                {
                    try
                    {
                        if (include != null && !include(file)) continue;
                        DateTime t = File.GetLastWriteTime(file);
                        if (!found || t > time) { time = t; path = file; found = true; }
                    }
                    catch { }
                }
                foreach (string child in Directory.GetDirectories(src))
                {
                    string real = child;
                    if (Junction.IsJunction(child))
                    {
                        real = Junction.GetTarget(child);
                        if (string.IsNullOrEmpty(real)) continue;
                        if (!Path.IsPathRooted(real))
                            real = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(child), real));
                        if (!Directory.Exists(real)) continue;
                    }
                    NewestFileDir(real, visited, include, ref path, ref time, ref found);
                }
            }
            catch { }
        }

        /// <summary>Result of a single-pass multi-predicate newest-file scan (see ScanNewestFiles).</summary>
        public sealed class NewestFiles
        {
            public string[] Paths;
            public DateTime[] Times;
            public bool[] Found;
        }

        /// <summary>
        /// Finds the newest file per predicate in ONE folder walk. Slot 0 always means
        /// "any file" (its include entry is ignored); other slots use their predicate
        /// (null also means any). Listing profiles previously walked the saves tree
        /// three times per profile (any / story / player); this walks it once.
        /// </summary>
        public static NewestFiles ScanNewestFiles(string dir, Func<string, bool>[] includes)
        {
            int slots = includes == null || includes.Length == 0 ? 1 : includes.Length;
            NewestFiles result = new NewestFiles();
            result.Paths = new string[slots];
            result.Times = new DateTime[slots];
            result.Found = new bool[slots];
            if (!Directory.Exists(dir)) return result;
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            NewestMultiDir(dir, visited, includes, slots, result);
            return result;
        }

        private static void NewestMultiDir(string src, HashSet<string> visited,
            Func<string, bool>[] includes, int slots, NewestFiles result)
        {
            if (IsBrokenLink(src)) return;
            string canon;
            try { canon = Path.GetFullPath(src).TrimEnd('\\'); }
            catch { return; }
            if (!visited.Add(canon)) return;

            try
            {
                foreach (string file in Directory.GetFiles(src))
                {
                    try
                    {
                        DateTime t = File.GetLastWriteTime(file);
                        for (int i = 0; i < slots; i++)
                        {
                            Func<string, bool> include = includes == null || i >= includes.Length ? null : includes[i];
                            if (i > 0 && include != null && !include(file)) continue;
                            if (!result.Found[i] || t > result.Times[i])
                            {
                                result.Times[i] = t;
                                result.Paths[i] = file;
                                result.Found[i] = true;
                            }
                        }
                    }
                    catch { }
                }
                foreach (string child in Directory.GetDirectories(src))
                {
                    string real = child;
                    if (Junction.IsJunction(child))
                    {
                        real = Junction.GetTarget(child);
                        if (string.IsNullOrEmpty(real)) continue;
                        if (!Path.IsPathRooted(real))
                            real = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(child), real));
                        if (!Directory.Exists(real)) continue;
                    }
                    NewestMultiDir(real, visited, includes, slots, result);
                }
            }
            catch { }
        }

        /// <summary>
        /// A junction/symlink whose target is missing. Windows reports Directory.Exists
        /// as true for these, so only the reparse target can tell them apart.
        /// </summary>
        public static bool IsBrokenLink(string path)
        {
            try
            {
                string target = Junction.GetTarget(path);
                if (string.IsNullOrEmpty(target)) return false;
                if (!Path.IsPathRooted(target))
                    target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path), target));
                return !Directory.Exists(target) && !File.Exists(target);
            }
            catch { return false; }
        }

        /// <summary>
        /// Follows a junction/symlink chain to the real folder path. Junctions in parent
        /// folders are expanded too, so two aliases of the same store compare equal.
        /// A plain folder is returned as its own full path. Returns null for a broken
        /// link, a loop, or a path that does not exist.
        /// </summary>
        public static string ResolveFinal(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                string current = Path.GetFullPath(path);
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < 64; i++)
                {
                    string key = current.TrimEnd('\\');
                    if (!seen.Add(key)) return null;
                    string next = ExpandOneLink(current);
                    if (next == null) return null;
                    if (string.Equals(next, current, StringComparison.OrdinalIgnoreCase))
                        return key;
                    current = next;
                }
            }
            catch { return null; }
            return null;
        }

        /// <summary>
        /// Expands the first junction/symlink found anywhere in the path. Returns the
        /// unchanged path when there is none, or null when a component is missing.
        /// </summary>
        private static string ExpandOneLink(string path)
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return full;

            string[] parts = full.Substring(root.Length).Split(
                new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            string acc = root;
            for (int i = 0; i < parts.Length; i++)
            {
                string candidate = Path.Combine(acc, parts[i]);
                FileAttributes attrs;
                try { attrs = File.GetAttributes(candidate); }
                catch { return null; }

                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    string target = Junction.GetTarget(candidate);
                    if (string.IsNullOrEmpty(target)) return null;
                    if (!Path.IsPathRooted(target))
                        target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(candidate), target));

                    string suffix = "";
                    for (int j = i + 1; j < parts.Length; j++)
                        suffix = Path.Combine(suffix, parts[j]);
                    return Path.GetFullPath(suffix.Length == 0 ? target : Path.Combine(target, suffix));
                }
                acc = candidate;
            }
            return full;
        }

        /// <summary>The final target of a link, or null when the path is not a link.</summary>
        public static string LinkTarget(string path)
        {
            try
            {
                if (!Junction.IsJunction(path)) return null;
                string real = ResolveFinal(path);
                if (!string.IsNullOrEmpty(real)) return real;
                return Junction.GetTarget(path);
            }
            catch { return null; }
        }

        /// <summary>Counts reparse points below a folder. Tests use this to prove a copy is private.</summary>
        public static int CountReparsePoints(string dir)
        {
            if (!Directory.Exists(dir)) return 0;
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return CountReparseDir(dir, visited);
        }

        private static int CountReparseDir(string src, HashSet<string> visited)
        {
            string canon;
            try { canon = Path.GetFullPath(src).TrimEnd('\\'); }
            catch { return 0; }
            if (!visited.Add(canon)) return 0;

            int count = 0;
            try
            {
                foreach (string child in Directory.GetDirectories(src))
                {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) { count++; continue; }
                    count += CountReparseDir(child, visited);
                }
                foreach (string file in Directory.GetFiles(src))
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) count++;
                }
            }
            catch { }
            return count;
        }

        /// <summary>Last few path segments, for readable status text.</summary>
        public static string CompactPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try
            {
                string full = path.TrimEnd('\\');
                string[] parts = full.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length <= 3) return full;
                return parts[parts.Length - 3] + "\\" + parts[parts.Length - 2] + "\\" + parts[parts.Length - 1];
            }
            catch { return path; }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) return "...";
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024L * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
            return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00") + " GB";
        }

        /// <summary>Uppercase SHA-256 of a file, or "" when the file cannot be read.</summary>
        public static string Sha256(string path)
        {
            try
            {
                using (FileStream stream = File.OpenRead(path))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(stream);
                    StringBuilder sb = new StringBuilder(hash.Length * 2);
                    foreach (byte b in hash) sb.Append(b.ToString("X2"));
                    return sb.ToString();
                }
            }
            catch { return ""; }
        }
    }

    public static class ProcessUtil
    {
        /// <summary>One process enumeration for the UI live timer (game + other tool).</summary>
        public static void RunningState(out bool gameRunning, out bool otherToolRunning)
        {
            gameRunning = false;
            otherToolRunning = false;
            int self;
            using (Process me = Process.GetCurrentProcess()) self = me.Id;
            Process[] all = Process.GetProcesses();
            try
            {
                foreach (Process p in all)
                {
                    try
                    {
                        string n = p.ProcessName;
                        if (p.Id != self &&
                            (n.IndexOf("CNF Profiles", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             n.IndexOf("CNF%20Profiles", StringComparison.OrdinalIgnoreCase) >= 0))
                            otherToolRunning = true;
                        if (string.Equals(n, "larp", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(n, "game_scarlett_master", StringComparison.OrdinalIgnoreCase))
                            gameRunning = true;
                    }
                    catch { }
                }
            }
            finally
            {
                foreach (Process p in all) { try { p.Dispose(); } catch { } }
            }
        }

        public static bool GameIsRunning()
        {
            // By-name lookup only touches matching processes instead of enumerating
            // (and disposing) every process on the system on each UI poll/click.
            return AnyProcessNamed("larp") || AnyProcessNamed("game_scarlett_master");
        }

        private static bool AnyProcessNamed(string processName)
        {
            Process[] matches = Process.GetProcessesByName(processName);
            try { return matches.Length > 0; }
            finally
            {
                foreach (Process p in matches) { try { p.Dispose(); } catch { } }
            }
        }

        public static bool OtherProfileToolRunning()
        {
            int self;
            using (Process me = Process.GetCurrentProcess()) self = me.Id;
            Process[] all = Process.GetProcesses();
            try
            {
                foreach (Process p in all)
                {
                    try
                    {
                        if (p.Id == self) continue;
                        string n = p.ProcessName;
                        if (n.IndexOf("CNF Profiles", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            n.IndexOf("CNF%20Profiles", StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                    }
                    catch { }
                }
                return false;
            }
            finally
            {
                foreach (Process p in all) { try { p.Dispose(); } catch { } }
            }
        }
    }
}
