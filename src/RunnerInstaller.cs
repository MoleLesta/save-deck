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

    public sealed class ComponentRepairResult
    {
        public bool Ok;
        public string Source = "";
        public int FilesCopied;
        public List<string> Components = new List<string>();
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
                    update.LatestVersion, info.Version, report, null,
                    string.Equals(asset.Kind, "UPDATE", StringComparison.OrdinalIgnoreCase));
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

        public static RunnerInstallResult InstallFromPackage(string runnerDir, string packageRoot,
            string expectedVersion, string oldVersion, Action<string> report, string backupBase)
        {
            return InstallFromPackage(runnerDir, packageRoot, expectedVersion, oldVersion,
                report, backupBase, false);
        }

        /// <summary>
        /// Installs an already-extracted package. Public so the sandbox self-test can exercise
        /// the swap and rollback without downloading anything. With overlayBin (UPDATE
        /// packages, which deliberately omit component folders like bin\dlss), every
        /// existing bin file the package does not carry is preserved — matching the
        /// zip's extract-over-an-existing-folder instructions — while the whole-bin
        /// backup/rollback semantics stay intact.
        /// </summary>
        public static RunnerInstallResult InstallFromPackage(string runnerDir, string packageRoot,
            string expectedVersion, string oldVersion, Action<string> report, string backupBase,
            bool overlayBin)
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
                if (overlayBin && oldBinMoved)
                    PreserveMissingBinFiles(oldBin, runnerBin, report);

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
                // Belt and braces: a runner that was already missing components
                // before this update (so the overlay had nothing to preserve)
                // is healed from an older runner backup right away, while those
                // backups still exist (SaveBackup prunes them below). Optional
                // components must never fail an otherwise verified install; the
                // Launch-tab repair button remains as the fallback.
                try
                {
                    if (MissingRunnerComponents(runnerDir).Count > 0)
                    {
                        ComponentRepairResult heal =
                            RepairMissingComponentsFromBackup(runnerDir, report, backupBase);
                        if (heal != null && heal.Ok && heal.FilesCopied > 0)
                            report("Restored " + heal.FilesCopied +
                                " missing runner files from a previous runner backup.");
                    }
                }
                catch { }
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

        /// <summary>UPDATE-package overlay: copies back every previous bin file that
        /// the package does not carry (the bin\dlss / bin\fsr / bin\D3D12 component
        /// folders upstream UPDATE zips omit), leaving package versions of shared
        /// files untouched. The previous bin folder still holds the originals, so
        /// backup and rollback keep their whole-folder semantics.</summary>
        private static void PreserveMissingBinFiles(string oldBinDir, string runnerBin,
            Action<string> report)
        {
            try
            {
                // oldBinDir IS the moved-aside previous bin folder (Directory.Move
                // of runnerBin onto it), so its files sit directly inside it.
                // Tolerate the nested bin\ shape too, for folders left by other
                // tools/fixtures that wrapped the bin in a subfolder.
                string oldBin = OldBinFolder(oldBinDir);
                if (!Directory.Exists(oldBin) || !Directory.Exists(runnerBin)) return;
                string oldRoot = Path.GetFullPath(oldBin).TrimEnd('\\') + "\\";
                string newRoot = Path.GetFullPath(runnerBin).TrimEnd('\\') + "\\";
                HashSet<string> present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in Directory.GetFiles(runnerBin, "*", SearchOption.AllDirectories))
                    present.Add(Path.GetFullPath(file).Substring(newRoot.Length));
                int copied = 0;
                foreach (string file in Directory.GetFiles(oldBin, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetFullPath(file).Substring(oldRoot.Length);
                    if (present.Contains(rel)) continue;
                    string dest = Path.Combine(runnerBin, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(file, dest, true);
                    copied++;
                }
                if (copied > 0)
                    report("Kept " + copied + " existing runner files the UPDATE package does not carry.");
            }
            catch (Exception ex)
            {
                throw new InvalidDataException(
                    "Preserving existing runner files from the previous bin failed: " + ex.Message);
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

        /// <summary>The actual previous-bin folder inside a .cnf-old-bin-* leftover
        /// (or the moved-aside bin passed to the overlay): usually the folder
        /// itself, since the installer moves runner\bin onto it directly; the
        /// nested bin\ shape is also accepted.</summary>
        private static string OldBinFolder(string oldBinDir)
        {
            string nested = Path.Combine(oldBinDir, "bin");
            if (File.Exists(Path.Combine(nested, "larp.exe")) &&
                !File.Exists(Path.Combine(oldBinDir, "larp.exe")))
                return nested;
            return oldBinDir;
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
                string candidate = OldBinFolder(dir);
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

        /// <summary>Optional runner component folders a FULL package carries but an
        /// UPDATE package deliberately omits, with the files that must be in them.</summary>
        private static string[][] ComponentSpecs()
        {
            return new string[][]
            {
                new string[] { "bin\\dlss", "nvngx_dlss.dll", "nvngx_dlssg.dll" },
                new string[] { "bin\\fsr",
                    "amd_fidelityfx_framegeneration_dx12.dll",
                    "amd_fidelityfx_loader_dx12.dll",
                    "amd_fidelityfx_upscaler_dx12.dll" },
                new string[] { "bin\\D3D12", "D3D12Core.dll" }
            };
        }

        /// <summary>VC++ runtime DLLs that live directly in bin\ (not in a component
        /// folder). They are restored opportunistically when a backup/package has
        /// them, but are not treated as required components: different builds may
        /// rely on the system runtime instead, so their absence alone must never
        /// make the repair button appear forever.</summary>
        private static string[] BinRuntimeFiles()
        {
            return new string[] { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" };
        }

        private static int CopyBinRuntimeFiles(string sourceBinDir, string runnerBinDir)
        {
            int copied = 0;
            foreach (string name in BinRuntimeFiles())
            {
                string src = Path.Combine(sourceBinDir, name);
                string dest = Path.Combine(runnerBinDir, name);
                if (File.Exists(src) && !File.Exists(dest))
                {
                    Directory.CreateDirectory(runnerBinDir);
                    File.Copy(src, dest, true);
                    copied++;
                }
            }
            return copied;
        }

        /// <summary>Component folders (relative paths) whose required files are absent.</summary>
        public static List<string> MissingRunnerComponents(string runnerDir)
        {
            List<string> missing = new List<string>();
            bool exists = !string.IsNullOrEmpty(runnerDir) && Directory.Exists(runnerDir);
            foreach (string[] spec in ComponentSpecs())
            {
                bool bad = !exists;
                if (exists)
                {
                    for (int i = 1; i < spec.Length; i++)
                        if (!File.Exists(Path.Combine(runnerDir, spec[0], spec[i])))
                        {
                            bad = true;
                            break;
                        }
                }
                if (bad) missing.Add(spec[0]);
            }
            return missing;
        }

        /// <summary>
        /// Restores missing optional components (DLSS/FSR/D3D12 runtime files) without
        /// manual copying: first from the newest previous-runner backup that has them
        /// (instant, offline), otherwise by downloading the installed version's FULL
        /// package, verifying its SHA-256, and extracting only the missing component
        /// files. Existing files are never overwritten, and the temp download is
        /// always removed.
        /// </summary>
        public static ComponentRepairResult RepairMissingComponents(string runnerDir,
            RunnerInfo info, Action<string> report, string backupBase)
        {
            return RepairMissingComponentsCore(runnerDir, info, report, backupBase, true);
        }

        /// <summary>Backup-only variant for silent startup healing: restores missing
        /// components from the newest previous-runner backup when one has them,
        /// but never downloads anything. Returns Ok=false (without throwing for
        /// the no-backup case) when no backup can supply the files, so the caller
        /// can quietly leave the one-click button in place.</summary>
        public static ComponentRepairResult RepairMissingComponentsFromBackup(string runnerDir,
            Action<string> report, string backupBase)
        {
            return RepairMissingComponentsCore(runnerDir, null, report, backupBase, false);
        }

        private static ComponentRepairResult RepairMissingComponentsCore(string runnerDir,
            RunnerInfo info, Action<string> report, string backupBase, bool allowDownload)
        {
            if (report == null) report = delegate { };
            if (string.IsNullOrEmpty(runnerDir) || !Directory.Exists(runnerDir))
                throw new RunnerInstallException("The Runner folder was not found.", null, false);
            if (ProcessUtil.GameIsRunning())
                throw new RunnerInstallException(
                    "Close the game before installing missing runner files.", null, false);

            ComponentRepairResult result = new ComponentRepairResult();
            List<string> missing = MissingRunnerComponents(runnerDir);
            result.Components = missing;
            if (missing.Count == 0)
            {
                result.Ok = true;
                result.Source = "nothing missing";
                return result;
            }

            string backupRoot = FindBackupComponentSource(runnerDir, backupBase, missing);
            if (backupRoot.Length > 0)
            {
                report("Restoring missing runner files from the previous runner backup...");
                int copied = 0;
                foreach (string comp in missing)
                    copied += CopyComponentTree(Path.Combine(backupRoot, comp),
                        Path.Combine(runnerDir, comp));
                copied += CopyBinRuntimeFiles(Path.Combine(backupRoot, "bin"),
                    Path.Combine(runnerDir, "bin"));
                result.Source = "previous runner backup";
                result.FilesCopied = copied;
            }
            else
            {
                if (!allowDownload)
                {
                    result.Ok = false;
                    result.Source = "";
                    return result;
                }
                if (info == null || info.Version.Length == 0 || info.RepoSlug.Length == 0)
                    throw new RunnerInstallException(
                        "The installed runner version is unknown, so the matching FULL " +
                        "package cannot be downloaded automatically.", null, false);
                string adapterName;
                string flavor = RunnerUpdates.DetectHardwareFlavor(out adapterName);
                if (flavor.Length == 0)
                    flavor = info.Flavor.Length > 0 ? info.Flavor : "windows";

                report("Downloading the FULL package for runner v" + info.Version + "...");
                string json = RunnerUpdates.GetText(
                    "https://api.github.com/repos/" + info.RepoSlug +
                    "/releases/tags/v" + info.Version);
                RunnerUpdate release = RunnerUpdates.ParseRelease(info, json, flavor, "");
                RunnerAsset full = release.FullAsset;
                if (full == null || full.Url.Length == 0)
                    throw new RunnerInstallException(
                        "No FULL package for " + RunnerUpdates.FlavorLabelFor(flavor) +
                        " was found in runner v" + info.Version + ".", null, false);
                if (full.Sha256.Length == 0 && release.ShaFileUrl.Length > 0)
                {
                    try
                    {
                        string sums = RunnerUpdates.GetText(release.ShaFileUrl);
                        if (sums != null)
                            full.Sha256 = RunnerUpdates.AssetShaFromText(sums, full.Name);
                    }
                    catch { }
                }
                if (full.Sha256.Length == 0)
                    throw new RunnerInstallException(
                        "The update server did not provide a SHA-256 checksum for " +
                        full.Name + ", so the download cannot be verified. " +
                        "Refusing to install it.", null, false);

                string work = Path.Combine(Path.GetTempPath(), "SaveDeck",
                    "component-repair-" + Guid.NewGuid().ToString("N"));
                string zip = Path.Combine(work, full.Name);
                int copied;
                try
                {
                    Directory.CreateDirectory(work);
                    Download(full.Url, zip, full.Size, report);
                    report("Verifying the download...");
                    string actual = FileUtil.Sha256(zip);
                    if (actual.Length == 0 ||
                        !actual.Equals(full.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The downloaded ZIP failed its SHA-256 check.");
                    report("Installing missing runner files from the FULL package...");
                    copied = ExtractMissingComponents(zip, runnerDir, missing);
                    copied += ExtractBinRuntimeFiles(zip, runnerDir);
                }
                catch (RunnerInstallException) { throw; }
                catch (Exception ex)
                {
                    throw new RunnerInstallException(
                        "Installing the missing runner files failed: " + ex.Message, ex, false);
                }
                finally
                {
                    TryDeleteDir(work);
                }
                result.Source = "FULL package v" + info.Version;
                result.FilesCopied = copied;
            }

            List<string> still = MissingRunnerComponents(runnerDir);
            if (still.Count > 0)
                throw new RunnerInstallException(
                    "Some runner files are still missing after the repair: " +
                    string.Join(", ", still.ToArray()) + ".", null, false);
            result.Ok = true;
            return result;
        }

        private static string FindBackupComponentSource(string runnerDir, string backupBase,
            List<string> missing)
        {
            List<string> candidates = new List<string>();
            string baseDir = !string.IsNullOrEmpty(backupBase)
                ? backupBase
                : Path.Combine(AppPaths.ConfigDir, "runner-backups");
            try
            {
                if (Directory.Exists(baseDir))
                    foreach (string dir in Directory.GetDirectories(baseDir))
                        candidates.Add(dir);
            }
            catch { }
            try
            {
                foreach (string dir in Directory.GetDirectories(runnerDir, ".cnf-runner-backup-*"))
                    candidates.Add(dir);
            }
            catch { }
            candidates.Sort(delegate(string a, string b)
            {
                DateTime ta = DateTime.MinValue, tb = DateTime.MinValue;
                try { ta = Directory.GetLastWriteTime(a); } catch { }
                try { tb = Directory.GetLastWriteTime(b); } catch { }
                return tb.CompareTo(ta);
            });
            foreach (string candidate in candidates)
            {
                bool all = true;
                foreach (string comp in missing)
                {
                    foreach (string[] spec in ComponentSpecs())
                    {
                        if (!string.Equals(spec[0], comp, StringComparison.OrdinalIgnoreCase))
                            continue;
                        for (int i = 1; i < spec.Length; i++)
                            if (!File.Exists(Path.Combine(candidate, comp, spec[i])))
                                all = false;
                    }
                }
                if (all) return candidate;
            }
            return "";
        }

        private static int CopyComponentTree(string srcDir, string dstDir)
        {
            int copied = 0;
            if (!Directory.Exists(srcDir)) return 0;
            string srcRoot = Path.GetFullPath(srcDir).TrimEnd('\\') + "\\";
            foreach (string file in Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetFullPath(file).Substring(srcRoot.Length);
                string dest = Path.Combine(dstDir, rel);
                if (File.Exists(dest)) continue; // never overwrite what is already there
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(file, dest, true);
                copied++;
            }
            return copied;
        }

        /// <summary>Extracts only the given component folders (paths like "bin\dlss")
        /// from a package ZIP into the runner folder, skipping files that already
        /// exist and refusing entries that would escape their component folder.
        /// Returns the number of files copied.</summary>
        public static int ExtractMissingComponents(string zipPath, string runnerDir,
            List<string> components)
        {
            int copied = 0;
            using (FileStream stream = File.OpenRead(zipPath))
            using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (entry.Name.Length == 0) continue;
                    string rel = entry.FullName.Replace('/', '\\');
                    foreach (string comp in components)
                    {
                        string targetRel = null;
                        int at = rel.IndexOf("\\" + comp + "\\", StringComparison.OrdinalIgnoreCase);
                        if (at >= 0) targetRel = rel.Substring(at + 1);
                        else if (rel.StartsWith(comp + "\\", StringComparison.OrdinalIgnoreCase))
                            targetRel = rel;
                        if (targetRel == null) continue;

                        bool bad = false;
                        foreach (string segment in targetRel.Split('\\'))
                            if (segment == "..") { bad = true; break; }
                        if (bad) continue;

                        string dest = Path.GetFullPath(Path.Combine(runnerDir, targetRel));
                        string compRoot = Path.GetFullPath(Path.Combine(runnerDir, comp))
                            .TrimEnd('\\') + "\\";
                        if (!dest.StartsWith(compRoot, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (File.Exists(dest)) continue;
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
                        copied++;
                        break;
                    }
                }
            }
            return copied;
        }

        /// <summary>Extracts the bin-root VC++ runtime DLLs from a package ZIP when
        /// present and missing in the runner. Opportunistic only (see
        /// BinRuntimeFiles): absence in the package is not an error.</summary>
        public static int ExtractBinRuntimeFiles(string zipPath, string runnerDir)
        {
            int copied = 0;
            string runnerBin = Path.GetFullPath(Path.Combine(runnerDir, "bin"))
                .TrimEnd('\\') + "\\";
            using (FileStream stream = File.OpenRead(zipPath))
            using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (entry.Name.Length == 0) continue;
                    string rel = entry.FullName.Replace('/', '\\');
                    foreach (string name in BinRuntimeFiles())
                    {
                        bool match =
                            rel.Equals("bin\\" + name, StringComparison.OrdinalIgnoreCase) ||
                            rel.EndsWith("\\bin\\" + name, StringComparison.OrdinalIgnoreCase);
                        if (!match) continue;
                        string dest = Path.Combine(runnerBin, name);
                        if (File.Exists(dest)) continue;
                        Directory.CreateDirectory(runnerBin);
                        using (Stream input = entry.Open())
                        using (FileStream output = new FileStream(dest, FileMode.Create,
                            FileAccess.Write, FileShare.None))
                        {
                            byte[] buffer = new byte[BufferSize];
                            int read;
                            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                                output.Write(buffer, 0, read);
                        }
                        copied++;
                        break;
                    }
                }
            }
            return copied;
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
