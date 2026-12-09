// SaveDeck - isolated save backups.
// Backups are written outside the runner folder (Documents\SaveDeck Save Backups by default),
// so they never sit inside profiles, the data junction, cache or runner files.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SaveDeck
{
    public sealed class BackupInfo
    {
        public string Profile = "";
        public string Dir = "";
        public DateTime Created = DateTime.MinValue;
        public long Bytes;
        public int Files;
        public string Kind = "";
        public string TitleId = "";
        /// <summary>Fingerprint of the source saves when the snapshot was taken.</summary>
        public string Stamp = "";
        public bool Complete;
        /// <summary>The snapshot also preserved the profile's settings.ini (whole-profile treatment).</summary>
        public bool HasSettings;
        /// <summary>True when this snapshot exists only in the cloud, not in the local managed root.</summary>
        public bool CloudOnly;
        /// <summary>Local Google Drive-folder mirror path of the snapshot (folder mode only).</summary>
        public string CloudDir = "";
        /// <summary>Drive folder id of the snapshot (OAuth mode only).</summary>
        public string CloudId = "";
        /// <summary>Snapshot folder name (timestamp), used to match local and cloud copies of one snapshot.</summary>
        public string CloudName = "";

        public string CreatedText
        {
            get { return Created == DateTime.MinValue ? "" : Created.ToString("yyyy-MM-dd  HH:mm:ss"); }
        }

        public string SizeText
        {
            get { return FileUtil.FormatBytes(Bytes); }
        }

        public string Summary
        {
            get
            {
                return CreatedText + "  -  " + SizeText +
                       "  -  " + Files + (Files == 1 ? " file" : " files");
            }
        }
    }

    public sealed class RestoreResult
    {
        public long Bytes;
        public int Files;
        public string BackupPath = "";
        /// <summary>True when the target had no settings.ini and the preserved snapshot copy was applied.</summary>
        public bool SettingsRestored;
    }

    public sealed class BackupAttempt
    {
        /// <summary>The snapshot that was written, or null when nothing was needed.</summary>
        public BackupInfo Backup;
        /// <summary>The saves matched the newest snapshot, so no copy was made.</summary>
        public bool Skipped;
        /// <summary>Automatic backups are turned off in the app settings.</summary>
        public bool Disabled;
        /// <summary>The profile has no usable saves to copy.</summary>
        public bool NoSave;
    }

    public static class SaveBackups
    {
        public const string FolderName = "SaveDeck Save Backups";
        /// <summary>Pre-rename default folder; existing snapshots there are still honoured.</summary>
        public const string LegacyFolderName = "CNF Save Backups";
        public const string SnapshotsName = "snapshots";
        public const string MetaName = "backup.ini";
        public const int DefaultKeep = 10;

        /// <summary>Documents\SaveDeck Save Backups, or LocalAppData when Documents is unavailable.</summary>
        public static string DefaultRoot()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(docs)) docs = AppPaths.LocalAppData;
            return Path.Combine(docs, FolderName);
        }

        /// <summary>True when the backup folder cannot be inside the runner or the legacy profile store.</summary>
        public static bool IsIsolated(string root, string runnerDir)
        {
            if (string.IsNullOrEmpty(root)) return false;
            string full;
            try { full = Path.GetFullPath(root).TrimEnd('\\'); } catch { return false; }
            if (full.Length == 0) return false;

            if (!string.IsNullOrEmpty(runnerDir) && IsSameOrUnder(full, runnerDir)) return false;

            string other = Path.Combine(AppPaths.LocalAppData, "CNF-Profiles");
            if (IsSameOrUnder(full, other)) return false;

            // A backup root reached through a junction alias of a protected folder passes
            // the string check but physically lands inside it: also compare resolved paths.
            string resolved = null;
            try { resolved = FileUtil.ResolveFinal(full); } catch { }
            if (!string.IsNullOrEmpty(resolved))
            {
                if (!string.IsNullOrEmpty(runnerDir) && IsSameOrUnder(resolved, runnerDir)) return false;
                if (IsSameOrUnder(resolved, other)) return false;
                string resolvedRunner = null;
                try { resolvedRunner = FileUtil.ResolveFinal(runnerDir); } catch { }
                if (!string.IsNullOrEmpty(resolvedRunner) &&
                    (IsSameOrUnder(full, resolvedRunner) || IsSameOrUnder(resolved, resolvedRunner)))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Returns the configured folder when it is safely isolated, otherwise a folder under the
        /// app's own settings directory. The runner folder is never used for backups.
        /// </summary>
        public static string ResolveRoot(string configured, string runnerDir)
        {
            string root = (configured ?? "").Trim().Trim('"');
            if (root.Length == 0)
            {
                root = DefaultRoot();
                // Migration: users upgrading from the pre-rename default folder keep using
                // it until the new folder holds snapshots of its own.
                try
                {
                    string parent = Path.GetDirectoryName(root);
                    foreach (string legacyName in new string[] { "LarpCity Save Backups", LegacyFolderName })
                    {
                        string legacy = Path.Combine(parent, legacyName);
                        if (!Directory.Exists(SnapshotsRoot(root)) && Directory.Exists(SnapshotsRoot(legacy)))
                        {
                            root = legacy;
                            break;
                        }
                    }
                }
                catch { }
            }
            if (IsIsolated(root, runnerDir)) return root;
            return Path.Combine(AppPaths.ConfigDir, "save-backups");
        }

        public static string SnapshotsRoot(string root)
        {
            return Path.Combine(root, SnapshotsName);
        }

        public static string ProfileRoot(string root, string profile)
        {
            return Path.Combine(SnapshotsRoot(root), SafeName(profile));
        }

        public static string SafeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Profile";
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder();
            foreach (char c in name)
                if (Array.IndexOf(invalid, c) < 0) sb.Append(c);
            string s = sb.ToString().Trim().TrimEnd('.');
            if (s.Length == 0) s = "Profile";
            if (s.Length > 64) s = s.Substring(0, 64).TrimEnd('.');
            return s;
        }

        /// <summary>
        /// A cheap fingerprint of the real save files (count, bytes, newest write time).
        /// Junctions are followed so linked profiles fingerprint the data the game sees.
        /// </summary>
        public static string Fingerprint(string titleDir)
        {
            if (string.IsNullOrEmpty(titleDir) || !Directory.Exists(titleDir)) return "";
            long bytes = 0;
            long newest = 0;
            int files = 0;
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            FingerprintDir(Path.Combine(titleDir, "saves"), visited, ref files, ref bytes, ref newest);
            FingerprintDir(Path.Combine(titleDir, "storage"), visited, ref files, ref bytes, ref newest);
            // Whole-profile fingerprint: a settings-only change must also trigger a snapshot,
            // otherwise a "before delete/switch" snapshot can miss the latest settings.ini.
            try
            {
                string ini = Path.Combine(titleDir, "settings.ini");
                if (File.Exists(ini))
                {
                    FileInfo fi = new FileInfo(ini);
                    files++;
                    bytes += fi.Length;
                    long t = fi.LastWriteTimeUtc.Ticks;
                    if (t > newest) newest = t;
                }
            }
            catch { }
            return files.ToString(CultureInfo.InvariantCulture) + ":" +
                   bytes.ToString(CultureInfo.InvariantCulture) + ":" +
                   newest.ToString(CultureInfo.InvariantCulture);
        }

        private static void FingerprintDir(string src, HashSet<string> visited,
            ref int files, ref long bytes, ref long newest)
        {
            if (FileUtil.IsBrokenLink(src)) return;
            string canon;
            try { canon = Path.GetFullPath(src).TrimEnd('\\'); } catch { return; }
            if (!visited.Add(canon)) return;

            try
            {
                foreach (string file in Directory.GetFiles(src))
                {
                    try
                    {
                        FileInfo fi = new FileInfo(file);
                        bytes += fi.Length;
                        files++;
                        long t = fi.LastWriteTimeUtc.Ticks;
                        if (t > newest) newest = t;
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
                    FingerprintDir(real, visited, ref files, ref bytes, ref newest);
                }
            }
            catch { }
        }

        public static int CountFiles(string dir)
        {
            if (!Directory.Exists(dir)) return 0;
            try { return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length; }
            catch { return 0; }
        }

        /// <summary>
        /// Copies saves + storage into snapshots\&lt;profile&gt;\&lt;timestamp&gt;. The copy is built in a
        /// .partial folder and only renamed once its metadata is written, so a half-written
        /// snapshot is never listed or restored.
        /// </summary>
        public static BackupInfo Create(string root, string profile, string titleDir,
            string titleId, string kind, Action<string> progress)
        {
            if (string.IsNullOrEmpty(profile))
                throw new InvalidOperationException("The profile name is missing.");
            if (string.IsNullOrEmpty(titleDir) || !Directory.Exists(titleDir))
                throw new DirectoryNotFoundException("The profile's save folder was not found:\n" + titleDir);

            string saves = Path.Combine(titleDir, "saves");
            string storage = Path.Combine(titleDir, "storage");
            bool hasSaves = Directory.Exists(saves) && !FileUtil.IsBrokenLink(saves);
            bool hasStorage = Directory.Exists(storage) && !FileUtil.IsBrokenLink(storage);

            if (!hasSaves && !hasStorage)
                throw new InvalidOperationException("The profile has no saves or storage folder to back up.");
            if (hasSaves && !FileUtil.ContainsFile(saves))
                throw new InvalidOperationException("The profile's saves folder is empty, so there is nothing to back up.");

            string stamp = Fingerprint(titleDir);
            string profileRoot = ProfileRoot(root, profile);
            Directory.CreateDirectory(profileRoot);
            PruneStalePartials(profileRoot);

            DateTime created = DateTime.Now;
            string name = created.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string final = Path.Combine(profileRoot, name);
            string partial = final + ".partial";
            int suffix = 2;
            while (Directory.Exists(final) || Directory.Exists(partial) || File.Exists(final))
            {
                name = created.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + suffix;
                final = Path.Combine(profileRoot, name);
                partial = final + ".partial";
                suffix++;
            }

            FileUtil.DeleteTreeSafe(partial);
            long bytes = 0;
            try
            {
                Directory.CreateDirectory(partial);
                if (hasSaves) bytes += FileUtil.CopyTree(saves, Path.Combine(partial, "saves"), progress, "saves");
                if (hasStorage) bytes += FileUtil.CopyTree(storage, Path.Combine(partial, "storage"), progress, "storage");

                if (hasSaves && FileUtil.ContainsFile(saves) && !FileUtil.ContainsFile(Path.Combine(partial, "saves")))
                    throw new IOException("The backup of the saves folder is empty. The snapshot was discarded.");

                // Whole-profile treatment: also preserve the profile's settings.ini in the
                // snapshot. Restore only applies it when the target profile has no settings
                // of its own (for example a recreated deleted profile); the shared live
                // settings of an existing profile are never overwritten by a restore.
                string srcSettings = Path.Combine(titleDir, "settings.ini");
                bool hasSettings = false;
                if (File.Exists(srcSettings))
                {
                    try
                    {
                        File.Copy(srcSettings, Path.Combine(partial, "settings.ini"), true);
                        hasSettings = true;
                        try { bytes += new FileInfo(srcSettings).Length; } catch { }
                    }
                    catch { hasSettings = false; }
                }

                BackupInfo info = new BackupInfo();
                info.Profile = profile;
                info.Dir = final;
                info.Created = created;
                info.Bytes = bytes;
                info.Files = CountFiles(partial);
                info.Kind = kind ?? "";
                info.TitleId = titleId ?? "";
                info.Stamp = stamp;
                info.HasSettings = hasSettings;
                info.Complete = true;

                WriteMeta(partial, info);
                Directory.Move(partial, final);
                return info;
            }
            catch
            {
                try { FileUtil.DeleteTreeSafe(partial); } catch { }
                throw;
            }
        }

        /// <summary>Removes abandoned .partial snapshot folders older than a day.</summary>
        private static void PruneStalePartials(string profileRoot)
        {
            try
            {
                DateTime cutoff = DateTime.Now.AddDays(-1);
                foreach (string d in Directory.GetDirectories(profileRoot))
                {
                    if (!Path.GetFileName(d).EndsWith(".partial", StringComparison.OrdinalIgnoreCase)) continue;
                    try { if (Directory.GetLastWriteTime(d) < cutoff) FileUtil.DeleteTreeSafe(d); }
                    catch { }
                }
            }
            catch { }
        }

        private static void WriteMeta(string dir, BackupInfo info)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; SaveDeck isolated save backup. Do not move this file.");
            sb.AppendLine("[backup]");
            sb.AppendLine("profile=" + info.Profile);
            sb.AppendLine("titleid=" + info.TitleId);
            sb.AppendLine("kind=" + info.Kind);
            sb.AppendLine("created=" + info.Created.ToString("o", CultureInfo.InvariantCulture));
            sb.AppendLine("bytes=" + info.Bytes.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("files=" + info.Files.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("stamp=" + info.Stamp);
            sb.AppendLine("settings=" + (info.HasSettings ? "1" : "0"));
            File.WriteAllText(Path.Combine(dir, MetaName), sb.ToString(), Encoding.UTF8);
        }

        public static BackupInfo Read(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
            string ini = Path.Combine(dir, MetaName);
            if (!File.Exists(ini)) return null;

            try { return ParseMeta(File.ReadAllText(ini), dir); }
            catch { return null; }
        }

        /// <summary>
        /// Parses backup.ini text into a BackupInfo. Shared by local snapshots and cloud
        /// listings (where the folder may not exist locally at all). For a real local
        /// folder the saves/storage presence check still applies.
        /// </summary>
        public static BackupInfo ParseMeta(string text, string dir)
        {
            if (string.IsNullOrEmpty(text)) return null;

            BackupInfo info = new BackupInfo();
            info.Dir = dir ?? "";
            try
            {
                foreach (string raw in text.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") ||
                        line.StartsWith("[")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string value = line.Substring(eq + 1).Trim();
                    if (key == "profile") info.Profile = value;
                    else if (key == "titleid") info.TitleId = value;
                    else if (key == "kind") info.Kind = value;
                    else if (key == "stamp") info.Stamp = value;
                    else if (key == "settings") info.HasSettings = (value == "1");
                    else if (key == "bytes")
                    {
                        long bytes;
                        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out bytes))
                            info.Bytes = bytes;
                    }
                    else if (key == "files")
                    {
                        int files;
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out files))
                            info.Files = files;
                    }
                    else if (key == "created")
                    {
                        DateTime created;
                        if (DateTime.TryParse(value, CultureInfo.InvariantCulture,
                                DateTimeStyles.RoundtripKind, out created))
                            info.Created = created;
                    }
                }
            }
            catch { return null; }

            if (info.Created == DateTime.MinValue) return null;
            if (string.IsNullOrEmpty(info.Profile) && !string.IsNullOrEmpty(dir))
            {
                string profileDir = Path.GetDirectoryName(dir);
                if (!string.IsNullOrEmpty(profileDir)) info.Profile = Path.GetFileName(profileDir);
            }
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) &&
                !Directory.Exists(Path.Combine(dir, "saves")) &&
                !Directory.Exists(Path.Combine(dir, "storage"))) return null;
            info.Complete = true;
            return info;
        }

        public static List<BackupInfo> List(string root, string profile)
        {
            List<BackupInfo> list = new List<BackupInfo>();
            string profileRoot = ProfileRoot(root, profile);
            if (!Directory.Exists(profileRoot)) return list;
            string[] dirs;
            try { dirs = Directory.GetDirectories(profileRoot); }
            catch { return list; }

            foreach (string dir in dirs)
            {
                string name = Path.GetFileName(dir);
                if (name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase)) continue;
                BackupInfo info = Read(dir);
                if (info == null) continue;
                if (string.IsNullOrEmpty(info.Profile)) info.Profile = profile;
                list.Add(info);
            }
            list.Sort(delegate(BackupInfo a, BackupInfo b)
            {
                int byCreated = b.Created.CompareTo(a.Created);
                if (byCreated != 0) return byCreated;
                // Folder names are timestamps: a stable tiebreak even if the clock jumped.
                return string.Compare(b.Dir ?? "", a.Dir ?? "", StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        public static BackupInfo Latest(string root, string profile)
        {
            List<BackupInfo> list = List(root, profile);
            return list.Count == 0 ? null : list[0];
        }

        /// <summary>
        /// Profile names that still have at least one managed snapshot. A profile may have been
        /// deleted from the runner; its snapshots stay here and can be used to recreate it.
        /// </summary>
        public static List<string> Profiles(string root)
        {
            List<string> names = new List<string>();
            string snapshots = SnapshotsRoot(root);
            if (!Directory.Exists(snapshots)) return names;
            string[] dirs;
            try { dirs = Directory.GetDirectories(snapshots); }
            catch { return names; }

            foreach (string dir in dirs)
            {
                string name = Path.GetFileName(dir);
                if (name.StartsWith(".")) continue;
                if (List(root, name).Count > 0) names.Add(name);
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        /// <summary>Deletes the oldest snapshots for one profile, keeping the newest "keep".</summary>
        public static int ApplyRetention(string root, string profile, int keep)
        {
            if (keep < 1) keep = 1;
            List<BackupInfo> list = List(root, profile);
            int removed = 0;
            for (int i = keep; i < list.Count; i++)
            {
                BackupInfo info = list[i];
                if (!IsManagedSnapshot(root, info.Dir)) continue;
                try { FileUtil.DeleteTreeSafe(info.Dir); removed++; }
                catch { }
            }
            return removed;
        }

        /// <summary>
        /// Removes a profile's snapshot folder once it holds no managed snapshots anymore
        /// (only empty shell or stale .partial folders may remain), so a profile whose
        /// backups were all deleted leaves no entry behind in the backup browser.
        /// </summary>
        public static void PruneEmptyProfileFolder(string root, string profile)
        {
            try
            {
                string dir = ProfileRoot(root, profile);
                if (!Directory.Exists(dir)) return;
                if (List(root, profile).Count > 0) return;
                foreach (string entry in Directory.GetFileSystemEntries(dir))
                {
                    if (File.Exists(entry)) return;
                    if (!Path.GetFileName(entry).EndsWith(".partial", StringComparison.OrdinalIgnoreCase))
                        return;
                }
                FileUtil.DeleteTreeSafe(dir);
            }
            catch { }
        }

        /// <summary>True only for snapshots\&lt;profile&gt;\&lt;snapshot&gt; with our metadata.</summary>
        public static bool IsManagedSnapshot(string root, string dir)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(dir)) return false;
            try
            {
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                string profileDir = Path.GetDirectoryName(full);
                if (string.IsNullOrEmpty(profileDir)) return false;
                string snapshots = Path.GetDirectoryName(profileDir);
                if (string.IsNullOrEmpty(snapshots)) return false;

                string expected = Path.GetFullPath(SnapshotsRoot(root)).TrimEnd('\\');
                if (!string.Equals(Path.GetFullPath(snapshots).TrimEnd('\\'), expected,
                        StringComparison.OrdinalIgnoreCase)) return false;
                return File.Exists(Path.Combine(full, MetaName));
            }
            catch { return false; }
        }

        /// <summary>
        /// Replaces the folder types present in a snapshot (saves and/or storage). New folders
        /// are built beside the old ones and swapped in; on any failure the previous folders
        /// are moved back. Linked profiles are refused, so a restore can never write into
        /// another tool's store.</summary>
        public static RestoreResult Restore(BackupInfo info, string targetTitleDir, Action<string> progress)
        {
            if (info == null || string.IsNullOrEmpty(info.Dir) || !Directory.Exists(info.Dir))
                throw new DirectoryNotFoundException("The backup folder was not found.");
            string snapSaves = Path.Combine(info.Dir, "saves");
            string snapStorage = Path.Combine(info.Dir, "storage");
            bool hasSaves = Directory.Exists(snapSaves);
            bool hasStorage = Directory.Exists(snapStorage);
            if (!hasSaves && !hasStorage)
                throw new InvalidDataException("This backup has no saves or storage folder.");
            if (hasSaves && !FileUtil.ContainsFile(snapSaves))
                throw new InvalidDataException("This backup's saves folder is empty.");

            if (string.IsNullOrEmpty(targetTitleDir))
                throw new InvalidOperationException("The target profile folder is missing.");
            Directory.CreateDirectory(targetTitleDir);
            string saves = Path.Combine(targetTitleDir, "saves");
            string storage = Path.Combine(targetTitleDir, "storage");

            if (Junction.IsJunction(targetTitleDir) || Junction.IsJunction(saves) || Junction.IsJunction(storage))
                throw new InvalidOperationException(
                    "This profile's save folder is a link, so restoring into it would change the " +
                    "linked folder. Delete the profile and import the folder again (an import " +
                    "always makes a private copy), then restore.");

            bool origSaves = Directory.Exists(saves);
            bool origStorage = Directory.Exists(storage);
            // Whole-profile treatment: a preserved settings.ini is applied only when the
            // target profile has none of its own (recreated profile). An existing profile's
            // shared settings are never overwritten by a restore.
            string snapSettings = Path.Combine(info.Dir, "settings.ini");
            string targetSettings = Path.Combine(targetTitleDir, "settings.ini");
            bool origSettings = File.Exists(targetSettings);
            string savesNew = saves + ".__restore";
            string storageNew = storage + ".__restore";
            string savesOld = saves + ".__old";
            string storageOld = storage + ".__old";

            // Crash-window guard: a previous restore killed mid-swap leaves the only copy of
            // the previous saves in a .__old folder. Never delete that here — abort loudly
            // so the user can move it back instead of destroying the rollback copy.
            if (Directory.Exists(savesOld) || Directory.Exists(storageOld))
                throw new InvalidOperationException(
                    "A previous restore did not finish. Your previous saves are preserved in:\n" +
                    (Directory.Exists(savesOld) ? savesOld + "\n" : "") +
                    (Directory.Exists(storageOld) ? storageOld + "\n" : "") +
                    "\nRename the .__old folder back to \"saves\"/\"storage\" (or delete it yourself " +
                    "once you no longer need it), then try the restore again.");

            FileUtil.DeleteTreeSafe(savesNew);
            FileUtil.DeleteTreeSafe(storageNew);
            FileUtil.DeleteTreeSafe(savesOld);
            FileUtil.DeleteTreeSafe(storageOld);

            long bytes = 0;
            try
            {
                if (hasSaves)
                {
                    if (progress != null) progress("Preparing the saves copy...");
                    bytes += FileUtil.CopyTree(snapSaves, savesNew, progress, "saves");
                }
                if (hasStorage)
                {
                    if (progress != null) progress("Preparing the storage copy...");
                    bytes += FileUtil.CopyTree(snapStorage, storageNew, progress, "storage");
                }
                if (hasSaves && !FileUtil.ContainsFile(savesNew))
                    throw new IOException("The prepared saves copy is empty. Nothing was replaced.");

                if (hasSaves && origSaves) Directory.Move(saves, savesOld);
                if (hasStorage && origStorage) Directory.Move(storage, storageOld);

                if (hasSaves) Directory.Move(savesNew, saves);
                if (hasStorage) Directory.Move(storageNew, storage);

                try { if (hasSaves && origSaves) FileUtil.DeleteTreeSafe(savesOld); } catch { }
                try { if (hasStorage && origStorage) FileUtil.DeleteTreeSafe(storageOld); } catch { }

                bool settingsRestored = false;
                if (!origSettings && File.Exists(snapSettings))
                {
                    try
                    {
                        File.Copy(snapSettings, targetSettings, false);
                        settingsRestored = true;
                    }
                    catch { }
                }

                RestoreResult result = new RestoreResult();
                result.Bytes = bytes;
                result.Files = CountFiles(saves) + CountFiles(storage);
                result.BackupPath = info.Dir;
                result.SettingsRestored = settingsRestored;
                return result;
            }
            catch
            {
                try
                {
                    if (hasSaves)
                    {
                        if (origSaves)
                        {
                            if (Directory.Exists(savesOld))
                            {
                                if (Directory.Exists(saves)) FileUtil.DeleteTreeSafe(saves);
                                Directory.Move(savesOld, saves);
                            }
                        }
                        else if (Directory.Exists(saves))
                        {
                            FileUtil.DeleteTreeSafe(saves);
                        }
                    }

                    if (hasStorage)
                    {
                        if (origStorage)
                        {
                            if (Directory.Exists(storageOld))
                            {
                                if (Directory.Exists(storage)) FileUtil.DeleteTreeSafe(storage);
                                Directory.Move(storageOld, storage);
                            }
                        }
                        else if (Directory.Exists(storage))
                        {
                            FileUtil.DeleteTreeSafe(storage);
                        }
                    }
                }
                catch { }
                try { FileUtil.DeleteTreeSafe(savesNew); } catch { }
                try { FileUtil.DeleteTreeSafe(storageNew); } catch { }
                throw;
            }
        }

        private static bool IsSameOrUnder(string path, string root)
        {
            string p, r;
            try
            {
                p = Path.GetFullPath(path).TrimEnd('\\');
                r = Path.GetFullPath(root).TrimEnd('\\');
            }
            catch { return false; }
            if (r.Length == 0) return false;
            if (string.Equals(p, r, StringComparison.OrdinalIgnoreCase)) return true;
            return (p + "\\").StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
        }
    }
}
