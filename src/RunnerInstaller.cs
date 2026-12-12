// SaveDeck - downloads and installs a newer runner without touching saves.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SaveDeck
{
    public sealed class RunnerInstallResult
    {
        public bool Ok;
        public bool RolledBack;
        public string OldVersion = "";
        public string NewVersion = "";
        public string PackageName = "";
        public string BackupPath = "";
        public long DownloadedBytes;
        /// <summary>Title id found under the installed runner's data folder before the swap ("" if none).</summary>
        public string OldTitleId = "";
        /// <summary>Title id found under the update package's data folder ("" if none).
        /// When it differs from the old one, the runner had a major "key" change and the
        /// caller migrates profile title folders (pure renames) to the new name.</summary>
        public string NewTitleId = "";
    }

    public sealed class RunnerInstallException : Exception
    {
        public readonly bool RolledBack;

        public RunnerInstallException(string message, Exception inner, bool rolledBack)
            : base(message, inner)
        {
            RolledBack = rolledBack;
        }
    }

    /// <summary>
    /// Downloads a release ZIP, checks its version and SHA-256, and swaps only the runner's
    /// program files. Profiles, the data junction, cache, mods and user config stay untouched.
    /// </summary>
    public static class RunnerInstaller
    {
        private const int BufferSize = 64 * 1024;

        public static RunnerInstallResult Install(string runnerDir, RunnerInfo info,
            RunnerUpdate update, Action<string> report)
        {
            if (string.IsNullOrEmpty(runnerDir) || !Directory.Exists(runnerDir))
                throw new RunnerInstallException("The Runner folder was not found.", null, false);
            if (info == null || update == null)
                throw new RunnerInstallException("There is no update to install.", null, false);
            if (update.InstallAsset == null || update.InstallAsset.Url.Length == 0)
                throw new RunnerInstallException("No matching Windows update package was found.", null, false);

            RunnerAsset asset = update.InstallAsset;
            if (asset.Sha256.Length == 0)
                throw new RunnerInstallException(
                    "The update server did not provide a SHA-256 checksum for " + asset.Name +
                    ", so the download cannot be verified. Refusing to install it.", null, false);
            string work = Path.Combine(Path.GetTempPath(), "SaveDeck",
                "runner-update-" + Guid.NewGuid().ToString("N"));
            string zip = Path.Combine(work, asset.Name);
            string staging = Path.Combine(runnerDir, ".cnf-staging-" + Guid.NewGuid().ToString("N"));
            string extract = Path.Combine(staging, "extract");

            try
            {
                Directory.CreateDirectory(work);
                report("Downloading " + asset.Name + " (" + asset.DisplaySize + ")...");
                long downloaded = Download(asset.Url, zip, asset.Size, report);

                if (asset.Sha256.Length > 0)
                {
                    report("Verifying the download...");
                    string actual = FileUtil.Sha256(zip);
                    if (actual.Length == 0 || !actual.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The downloaded ZIP failed its SHA-256 check.");
                }

                report("Extracting the update package...");
                ExtractZip(zip, extract, report);
                string packageRoot = FindPackageRoot(extract);
                RunnerInfo packaged = RunnerUpdates.Detect(packageRoot);
                if (packaged.Version.Length == 0 ||
                    RunnerUpdates.CompareVersions(packaged.Version, update.LatestVersion) != 0)
                    throw new InvalidDataException("The package contains " +
                        (packaged.Version.Length == 0 ? "an unknown version" : "v" + packaged.Version) +
                        ", expected v" + update.LatestVersion + ".");

                RunnerInstallResult result = InstallFromPackage(runnerDir, packageRoot,
                    update.LatestVersion, info.Version, report, null);
                result.PackageName = asset.Name;
                result.DownloadedBytes = downloaded;
                return result;
            }
            catch (RunnerInstallException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new RunnerInstallException(
                    "Runner update failed before any files were changed: " + ex.Message, ex, false);
            }
            finally
            {
                TryDeleteDir(work);
                TryDeleteDir(staging);
            }
        }

        /// <summary>
        /// Installs an already-extracted package. Public so the sandbox self-test can exercise
        /// the swap and rollback without downloading anything.
        /// </summary>
        public static RunnerInstallResult InstallFromPackage(string runnerDir, string packageRoot,
            string expectedVersion, string oldVersion, Action<string> report, string backupBase)
        {
            if (report == null) report = delegate { };
            if (string.IsNullOrEmpty(runnerDir) || !Directory.Exists(runnerDir))
                throw new RunnerInstallException("The Runner folder was not found.", null, false);
            if (string.IsNullOrEmpty(packageRoot) || !Directory.Exists(packageRoot))
                throw new RunnerInstallException("The update package was not found.", null, false);
            if (!File.Exists(Path.Combine(packageRoot, "bin", "larp.exe")))
                throw new RunnerInstallException("The update package has no runner executable.", null, false);
            if (ProcessUtil.GameIsRunning())
                throw new RunnerInstallException(
                    "Close the game before updating the runner.", null, false);
            // A previous attempt interrupted mid-update can leave its own temp
            // folders behind; recover from them instead of blocking every retry
            // (the staging area is pure scratch, and a consistent runner makes
            // the old-bin/old-files leftovers redundant — an inconsistent one
            // is restored from them before proceeding).
            RecoverInterruptedTemps(runnerDir, report, packageRoot);

            string packagedVersion = RunnerUpdates.Detect(packageRoot).Version;
            if (expectedVersion.Length > 0 &&
                (packagedVersion.Length == 0 ||
                 RunnerUpdates.CompareVersions(packagedVersion, expectedVersion) != 0))
                throw new RunnerInstallException("The package reports " +
                    (packagedVersion.Length == 0 ? "no version" : "v" + packagedVersion) +
                    ", expected v" + expectedVersion + ".", null, false);

            string oldTitleId = DetectDataTitleId(runnerDir);
            string newTitleId = DetectDataTitleId(packageRoot);
            string expectedExeSha = RunnerUpdates.ReadExeSha(packageRoot);
            string token = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                           Guid.NewGuid().ToString("N").Substring(0, 6);
            string runnerBin = Path.Combine(runnerDir, "bin");
            string oldBin = Path.Combine(runnerDir, ".cnf-old-bin-" + token);
            string oldFiles = Path.Combine(runnerDir, ".cnf-old-files-" + token);
            bool oldBinMoved = false;
            bool newBinInstalled = false;
            List<string> savedRoot = new List<string>();
            List<string> addedRoot = new List<string>();

            Directory.CreateDirectory(oldFiles);
            try
            {
                report("Backing up the current runner...");
                if (Directory.Exists(runnerBin))
                {
                    Directory.Move(runnerBin, oldBin);
                    oldBinMoved = true;
                }

                report("Installing new runner files...");
                Directory.Move(Path.Combine(packageRoot, "bin"), runnerBin);
                newBinInstalled = true;

                foreach (string file in Directory.GetFiles(packageRoot))
                {
                    string name = Path.GetFileName(file);
                    if (SkipRootFile(name)) continue;
                    string dest = Path.Combine(runnerDir, name);
                    if (File.Exists(dest))
                    {
                        File.Move(dest, Path.Combine(oldFiles, name));
                        savedRoot.Add(name);
                    }
                    else
                    {
                        addedRoot.Add(dest);
                    }
                    File.Copy(file, dest, true);
                }

                report("Verifying the new runner...");
                RunnerInfo after = RunnerUpdates.Detect(runnerDir);
                if (after.Version.Length == 0 ||
                    (expectedVersion.Length > 0 &&
                     RunnerUpdates.CompareVersions(after.Version, expectedVersion) != 0))
                    throw new InvalidDataException("The installed runner reports " +
                        (after.Version.Length == 0 ? "no version" : "v" + after.Version) +
                        ", expected v" + expectedVersion + ".");
                if (expectedExeSha.Length > 0)
                {
                    string actual = FileUtil.Sha256(Path.Combine(runnerBin, "larp.exe"));
                    if (actual.Length == 0 || !actual.Equals(expectedExeSha, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The runner executable failed its SHA-256 check.");
                }

                RunnerInstallResult result = new RunnerInstallResult();
                result.Ok = true;
                result.OldVersion = oldVersion;
                result.NewVersion = after.Version;
                result.BackupPath = SaveBackup(runnerDir, oldBin, oldFiles, oldVersion, token,
                    backupBase, report);
                result.OldTitleId = oldTitleId;
                result.NewTitleId = newTitleId;
                return result;
            }
            catch (Exception ex)
            {
                report("Rolling back the runner...");
                bool rollbackOk = true;
                try
                {
                    if (newBinInstalled && Directory.Exists(runnerBin))
                        FileUtil.DeleteTreeSafe(runnerBin);
                    if (oldBinMoved && Directory.Exists(oldBin))
                        Directory.Move(oldBin, runnerBin);
                    foreach (string name in savedRoot)
                    {
                        string saved = Path.Combine(oldFiles, name);
                        string dest = Path.Combine(runnerDir, name);
                        if (File.Exists(saved))
                        {
                            if (File.Exists(dest)) File.Delete(dest);
                            File.Move(saved, dest);
                        }
                    }
                    foreach (string path in addedRoot)
                    {
                        try { if (File.Exists(path)) File.Delete(path); }
                        catch { }
                    }
                }
                catch { rollbackOk = false; }
                if (ex is RunnerInstallException) throw;
                throw new RunnerInstallException(
                    rollbackOk
                        ? "Runner update failed and the previous files were restored: " + ex.Message
                        : "Runner update failed AND rollback was incomplete: " + ex.Message +
                          "\n\nYour previous runner files are preserved in:\n" + oldBin +
                          "\n" + oldFiles + "\nMove the old bin folder back to \"bin\" manually.",
                    ex, rollbackOk);
            }
            finally
            {
                TryDeleteDir(oldFiles);
            }
        }

        /// <summary>First title-id folder directly under a root's data folder, or "".
        /// Read-only: used to notice a runner major upgrade's title ("key") change.</summary>
        private static string DetectDataTitleId(string rootDir)
        {
            try
            {
                string data = Path.Combine(rootDir, "data");
                if (!Directory.Exists(data)) return "";
                foreach (string sub in Directory.GetDirectories(data))
                {
                    string n = Path.GetFileName(sub);
                    if (Manager.IsTitleId(n)) return n.ToUpperInvariant();
                }
            }
            catch { }
            return "";
        }

        /// <summary>True when bin/larp.exe exists and matches the version file
        /// (BUILD.txt version present, and the executable SHA-256 matches when
        /// the version file advertises one).</summary>
        private static bool RunnerConsistent(string runnerDir)
        {
            try
            {
                string exe = Path.Combine(runnerDir, "bin", "larp.exe");
                if (!File.Exists(exe)) return false;
                if (RunnerUpdates.Detect(runnerDir).Version.Length == 0) return false;
                string sha = RunnerUpdates.ReadExeSha(runnerDir);
                if (sha.Length > 0)
                {
                    string actual = FileUtil.Sha256(exe);
                    if (actual.Length == 0 ||
                        !actual.Equals(sha, StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                return true;
            }
            catch { return false; }
        }

        private static List<string> TempDirs(string runnerDir, string prefix)
        {
            List<string> result = new List<string>();
            try
            {
                foreach (string dir in Directory.GetDirectories(runnerDir))
                    if (Path.GetFileName(dir).StartsWith(prefix,
                        StringComparison.OrdinalIgnoreCase))
                        result.Add(dir);
            }
            catch { }
            return result;
        }

        /// <summary>
        /// Recovers from temp folders an interrupted previous install left behind.
        /// Staging areas are scratch and always removed — except the staging area
        /// holding the package being installed right now (keepDir): Install puts
        /// its extraction folder inside the runner folder, so an earlier cleanup
        /// that deleted every .cnf-staging-* folder destroyed the live package.
        /// When the runner itself is consistent (verified executable), old-bin/
        /// old-files leftovers are stale and removed; when it is not, the pre-swap
        /// bin and root files are first restored from them. Throws only when the
        /// runner stays inconsistent.
        /// </summary>
        private static void RecoverInterruptedTemps(string runnerDir, Action<string> report,
            string keepDir)
        {
            List<string> staging = TempDirs(runnerDir, ".cnf-staging-");
            List<string> oldBins = TempDirs(runnerDir, ".cnf-old-bin-");
            List<string> oldFiles = TempDirs(runnerDir, ".cnf-old-files-");
            if (staging.Count == 0 && oldBins.Count == 0 && oldFiles.Count == 0) return;

            report("Cleaning up after an interrupted previous update...");
            string keepFull = "";
            try
            {
                if (!string.IsNullOrEmpty(keepDir))
                    keepFull = Path.GetFullPath(keepDir).TrimEnd('\\') + "\\";
            }
            catch { }
            foreach (string dir in staging)
            {
                try
                {
                    string dirFull = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
                    if (keepFull.Length > 0 &&
                        keepFull.StartsWith(dirFull, StringComparison.OrdinalIgnoreCase))
                        continue; // the active install's own staging area
                }
                catch { }
                TryDeleteDir(dir);
            }

            if (RunnerConsistent(runnerDir))
            {
                foreach (string dir in oldBins) TryDeleteDir(dir);
                foreach (string dir in oldFiles) TryDeleteDir(dir);
                return;
            }

            string runnerBin = Path.Combine(runnerDir, "bin");
            string restoreBin = "";
            foreach (string dir in oldBins)
            {
                string candidate = Path.Combine(dir, "bin");
                if (File.Exists(Path.Combine(candidate, "larp.exe")))
                {
                    restoreBin = candidate;
                    break;
                }
            }
            if (restoreBin.Length > 0)
            {
                try
                {
                    if (Directory.Exists(runnerBin)) FileUtil.DeleteTreeSafe(runnerBin);
                    Directory.Move(restoreBin, runnerBin);
                }
                catch { }
            }
            foreach (string dir in oldBins) TryDeleteDir(dir);
            foreach (string dir in oldFiles)
            {
                try
                {
                    foreach (string file in Directory.GetFiles(dir))
                        File.Copy(file, Path.Combine(runnerDir, Path.GetFileName(file)), true);
                }
                catch { }
                TryDeleteDir(dir);
            }

            if (!RunnerConsistent(runnerDir))
            {
                string left = FindInstallTemps(runnerDir);
                throw new RunnerInstallException(
                    "A previous interrupted update left the runner folder inconsistent" +
                    (left.Length > 0 ? " (temporary folders remain: " + left + ")" : "") +
                    ".\n\nYour saves and profiles were not touched. Please check the bin " +
                    "folder and BUILD.txt in the runner folder yourself, then try again.",
                    null, false);
            }
            report("Previous runner restored from the interrupted update; continuing.");
        }

        /// <summary>Names of interrupted-update temp folders (.cnf-old-*/.cnf-staging-*) in a runner folder.</summary>
        public static string FindInstallTemps(string runnerDir)
        {
            if (string.IsNullOrEmpty(runnerDir) || !Directory.Exists(runnerDir)) return "";
            List<string> found = new List<string>();
            try
            {
                foreach (string d in Directory.GetDirectories(runnerDir))
                {
                    string n = Path.GetFileName(d);
                    if (n.StartsWith(".cnf-old-", StringComparison.OrdinalIgnoreCase) ||
                        n.StartsWith(".cnf-staging-", StringComparison.OrdinalIgnoreCase))
                        found.Add(n);
                }
            }
            catch { }
            return string.Join(", ", found.ToArray());
        }

        private static long Download(string url, string destination, long expectedSize,
            Action<string> report)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; }
            catch { }

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "SaveDeck/" + AppPaths.AppVersion;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;
            req.AllowAutoRedirect = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream input = resp.GetResponseStream())
            using (FileStream output = new FileStream(destination, FileMode.Create,
                FileAccess.Write, FileShare.None))
            {
                long total = resp.ContentLength > 0 ? resp.ContentLength : expectedSize;
                byte[] buffer = new byte[BufferSize];
                long done = 0;
                int lastPercent = -100;
                DateTime lastReport = DateTime.MinValue;
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    done += read;
                    int percent = total > 0 ? (int)(done * 100L / total) : -1;
                    if (percent != lastPercent ||
                        (DateTime.UtcNow - lastReport).TotalMilliseconds > 600)
                    {
                        lastPercent = percent;
                        lastReport = DateTime.UtcNow;
                        if (total > 0)
                            report("Downloading... " + percent + "% (" + FileUtil.FormatBytes(done) +
                                " of " + FileUtil.FormatBytes(total) + ")");
                        else
                            report("Downloading... " + FileUtil.FormatBytes(done));
                    }
                }
                report("Downloaded " + FileUtil.FormatBytes(done) + ".");
                return done;
            }
        }

        private static void ExtractZip(string zipPath, string destination, Action<string> report)
        {
            Directory.CreateDirectory(destination);
            string root = Path.GetFullPath(destination).TrimEnd('\\') + "\\";

            using (FileStream stream = File.OpenRead(zipPath))
            using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                int total = zip.Entries.Count;
                int index = 0;
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    index++;
                    if (string.IsNullOrEmpty(entry.FullName)) continue;
                    string name = entry.FullName.Replace('/', '\\');
                    string dest = Path.GetFullPath(Path.Combine(root, name));
                    if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(
                            "The update package contains an unsafe path: " + entry.FullName);

                    if (entry.Name.Length == 0)
                    {
                        Directory.CreateDirectory(dest);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using (Stream input = entry.Open())
                    using (FileStream output = new FileStream(dest, FileMode.Create,
                        FileAccess.Write, FileShare.None))
                    {
                        byte[] buffer = new byte[BufferSize];
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                            output.Write(buffer, 0, read);
                    }
                    if (index % 25 == 0 || index == total)
                        report("Extracting... " + index + " / " + total + " files");
                }
            }
        }

        private static string FindPackageRoot(string extractDir)
        {
            if (File.Exists(Path.Combine(extractDir, "bin", "larp.exe"))) return extractDir;

            string[] first = Directory.GetDirectories(extractDir);
            foreach (string dir in first)
                if (File.Exists(Path.Combine(dir, "bin", "larp.exe"))) return dir;
            foreach (string dir in first)
            {
                foreach (string sub in Directory.GetDirectories(dir))
                    if (File.Exists(Path.Combine(sub, "bin", "larp.exe"))) return sub;
            }
            throw new InvalidDataException("The update package does not contain the runner executable.");
        }

        private static bool SkipRootFile(string name)
        {
            string n = name.ToLowerInvariant();
            if (n == "options.ini" || n == "game-dir.txt" || n == "controls.ini" ||
                n == "settings.ini" || n == "crashes.log" || n == "telemetrycache.dat")
                return true;
            if (n.StartsWith("install-update", StringComparison.Ordinal)) return true;
            if (n.EndsWith(".log", StringComparison.Ordinal) ||
                n.EndsWith(".dmp", StringComparison.Ordinal)) return true;
            return false;
        }

        private static string SaveBackup(string runnerDir, string oldBin, string oldFiles,
            string oldVersion, string token, string backupBase, Action<string> report)
        {
            string baseDir = string.IsNullOrEmpty(backupBase)
                ? Path.Combine(AppPaths.ConfigDir, "runner-backups")
                : backupBase;
            string target = Path.Combine(baseDir,
                "v" + (oldVersion.Length == 0 ? "unknown" : oldVersion) + "-" + token);
            try
            {
                report("Saving the previous runner as a backup...");
                Directory.CreateDirectory(target);
                if (Directory.Exists(oldBin))
                    Directory.Move(oldBin, Path.Combine(target, "bin"));
                CopyFiles(oldFiles, Path.Combine(target, "files"));
                PruneBackups(baseDir, target);
                return target;
            }
            catch
            {
                // A backup on another drive cannot be moved. Keep it inside the runner folder.
                string fallback = Path.Combine(runnerDir, ".cnf-runner-backup-" + token);
                try
                {
                    if (!Directory.Exists(Path.Combine(target, "bin")) &&
                        !Directory.Exists(Path.Combine(fallback, "bin")))
                    {
                        TryDeleteDir(target);
                        Directory.CreateDirectory(fallback);
                        if (Directory.Exists(oldBin))
                            Directory.Move(oldBin, Path.Combine(fallback, "bin"));
                    }
                    else if (Directory.Exists(Path.Combine(target, "bin")) &&
                             !Directory.Exists(Path.Combine(fallback, "bin")))
                    {
                        Directory.CreateDirectory(fallback);
                        Directory.Move(Path.Combine(target, "bin"), Path.Combine(fallback, "bin"));
                        TryDeleteDir(target);
                    }
                    CopyFiles(oldFiles, Path.Combine(fallback, "files"));
                    PruneBackupsInRunner(runnerDir, fallback);
                    return fallback;
                }
                catch
                {
                    // Never fail a working install just because the backup copy failed.
                    return "";
                }
            }
        }

        private static void CopyFiles(string sourceDir, string destDir)
        {
            if (!Directory.Exists(sourceDir)) return;
            string[] files = Directory.GetFiles(sourceDir);
            if (files.Length == 0) return;
            Directory.CreateDirectory(destDir);
            foreach (string file in files)
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
        }

        private static void PruneBackups(string baseDir, string keep)
        {
            try
            {
                if (!Directory.Exists(baseDir)) return;
                string keepFull = Path.GetFullPath(keep).TrimEnd('\\');
                foreach (string dir in Directory.GetDirectories(baseDir))
                {
                    if (string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), keepFull,
                        StringComparison.OrdinalIgnoreCase)) continue;
                    // Only prune folders this installer created; leave anything else alone.
                    if (!Regex.IsMatch(Path.GetFileName(dir),
                        @"^v[0-9][0-9A-Za-z.\-]*-\d{8}-\d{6}-[0-9A-Fa-f]+$")) continue;
                    TryDeleteDir(dir);
                }
            }
            catch { }
        }

        private static void PruneBackupsInRunner(string runnerDir, string keep)
        {
            try
            {
                string keepFull = string.IsNullOrEmpty(keep)
                    ? "" : Path.GetFullPath(keep).TrimEnd('\\');
                foreach (string dir in Directory.GetDirectories(runnerDir, ".cnf-runner-backup-*"))
                {
                    if (keepFull.Length > 0 &&
                        string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), keepFull,
                            StringComparison.OrdinalIgnoreCase)) continue;
                    TryDeleteDir(dir);
                }
            }
            catch { }
        }

        private static void TryDeleteDir(string dir)
        {
            try
            {
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    FileUtil.DeleteTreeSafe(dir);
            }
            catch { }
        }
    }
}
