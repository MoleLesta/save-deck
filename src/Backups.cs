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
        /// <summary>Snapshot format version from backup.ini (1 = legacy, no manifest).</summary>
        public int FormatVersion = 1;
        /// <summary>SaveDeck version that wrote this snapshot, when recorded.</summary>
        public string AppVersion = "";
        /// <summary>True when this snapshot exists only in the cloud, not in the local managed root.</summary>
        public bool CloudOnly;
        /// <summary>Local Google Drive-folder mirror path of the snapshot (folder mode only).</summary>
        public string CloudDir = "";
        /// <summary>Drive folder id of the snapshot (OAuth mode only).</summary>
        public string CloudId = "";
        /// <summary>Snapshot folder name ("latest", "before-restore", or a legacy timestamp),
        /// used to match local and cloud copies of one snapshot.</summary>
        public string CloudName = "";

        /// <summary>Folder name of this snapshot, from its local dir, cloud dir, or cloud name.</summary>
        public string FolderName
        {
            get
            {
                if (!string.IsNullOrEmpty(Dir)) return Path.GetFileName(Dir.TrimEnd('\\'));
                if (!string.IsNullOrEmpty(CloudDir)) return Path.GetFileName(CloudDir.TrimEnd('\\'));
                return CloudName ?? "";
            }
        }

        public bool IsLatest
        {
            get { return string.Equals(FolderName, SaveBackups.LatestName, StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsBeforeRestore
        {
            get { return string.Equals(FolderName, SaveBackups.BeforeRestoreName, StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsPrevious
        {
            get { return string.Equals(FolderName, SaveBackups.PreviousName, StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>A suspicious automatic-backup candidate held aside locally. It is never
        /// synced and never restored through the normal path; it exists only so the user can
        /// inspect or deliberately promote it.</summary>
        public bool IsQuarantine
        {
            get { return string.Equals(FolderName, SaveBackups.QuarantineName, StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>Human title for the rolling snapshots; legacy timestamped ones keep their date.</summary>
        public string DisplayTitle
        {
            get
            {
                if (IsLatest) return "Latest backup - updated " + CreatedText;
                if (IsPrevious) return "Previous backup - updated " + CreatedText;
                if (IsQuarantine) return "⚠ Quarantined backup (blocked) - " + CreatedText;
                if (IsBeforeRestore) return "Safety copy (before restore) - " + CreatedText;
                return CreatedText;
            }
        }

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
        /// <summary>True when the snapshot was taken under a different title id (runner key
        /// upgrade) and was restored into the current title folder. The snapshot layout
        /// (saves/storage relative folders) is title-relative, so content stays intact.</summary>
        public bool TitleMigrated;
        /// <summary>The title id the snapshot was originally taken under, when migrated.</summary>
        public string FromTitleId = "";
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
        /// <summary>The automatic backup was blocked because the current saves look damaged
        /// compared with the last good backup. Nothing was overwritten or synced.</summary>
        public bool Blocked;
        /// <summary>Why the backup was blocked (human-readable).</summary>
        public string BlockReason = "";
        /// <summary>The quarantined copy of the suspicious candidate (local only, never synced).</summary>
        public BackupInfo Quarantined;
    }

    public static class SaveBackups
    {
        public const string FolderName = "SaveDeck Save Backups";
        /// <summary>Pre-rename default folder; existing snapshots there are still honoured.</summary>
        public const string LegacyFolderName = "CNF Save Backups";
        public const string SnapshotsName = "snapshots";
        public const string MetaName = "backup.ini";
        /// <summary>Per-file SHA-256 manifest written inside every format-2 snapshot.</summary>
        public const string ManifestName = "manifest.sha256";
        /// <summary>Current snapshot format: versioned metadata + SHA-256 manifest over a
        /// COMPLETE copy of the profile title folder (every entry except the volatile
        /// "temp" cache). Format 1 (legacy, saves/storage/settings only) and format 2
        /// (partial-entry capture) remain readable and restorable; an unchanged older
        /// snapshot is refreshed to the current format by the next backup, so stored
        /// snapshots continuously upgrade instead of staying in an older, thinner shape.</summary>
        public const int CurrentFormat = 3;

        /// <summary>Top-level title-folder entries that are volatile cache, never part of a
        /// snapshot. "temp" holds regenerable data (e.g. telemetrycache.dat): backing it
        /// up would chase a constantly-changing file and restore would resurrect stale
        /// cache. Everything else in the title folder is captured exactly.</summary>
        public static bool IsVolatileEntry(string name)
        {
            return string.Equals(name, "temp", StringComparison.OrdinalIgnoreCase);
        }
        /// <summary>The one rolling snapshot per profile, updated in place by every backup.
        /// Having a single snapshot keeps storage (local and cloud) from piling up.</summary>
        public const string LatestName = "latest";
        /// <summary>The previous generation: when a validated new snapshot replaces "latest",
        /// the displaced latest rotates here instead of being deleted, one click away in the
        /// Backups tab. Only automatic/manual promotion of a CHANGED snapshot rotates.</summary>
        public const string PreviousName = "previous";
        /// <summary>Suspicious automatic-backup candidates are held here (local only, never
        /// synced, never a restore source) until the user restores the good backup, promotes
        /// the candidate manually, or discards it.</summary>
        public const string QuarantineName = "quarantine";
        /// <summary>The single rolling safety copy taken before a restore replaces current saves.</summary>
        public const string BeforeRestoreName = "before-restore";
        /// <summary>Legacy timestamped snapshots are no longer kept; retained for callers that
        /// still read it. The rolling model keeps one "latest" per profile.</summary>
        public const int DefaultKeep = 1;

        public static bool IsRollingName(string folder)
        {
            return string.Equals(folder, LatestName, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(folder, PreviousName, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(folder, BeforeRestoreName, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(folder, QuarantineName, StringComparison.OrdinalIgnoreCase);
        }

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
                // Migration: move a pre-rename default folder ("CNF Save Backups" /
                // "LarpCity Save Backups") to the current name instead of honouring the
                // old name forever, so the backup location always matches the app
                // identity. Only when the new folder holds no snapshots yet; when both
                // hold snapshots the new folder wins and nothing is merged or deleted.
                try
                {
                    string parent = Path.GetDirectoryName(root);
                    foreach (string legacyName in new string[] { LegacyFolderName, "LarpCity Save Backups" })
                    {
                        string legacy = Path.Combine(parent, legacyName);
                        if (MigrateLegacyRoot(root, legacy)) break;
                    }
                }
                catch { }
            }
            if (IsIsolated(root, runnerDir)) return root;
            return Path.Combine(AppPaths.ConfigDir, "save-backups");
        }

        /// <summary>True when a backup root already holds at least one snapshot folder.</summary>
        public static bool HasSnapshots(string root)
        {
            try
            {
                string dir = SnapshotsRoot(root);
                return Directory.Exists(dir) && Directory.GetDirectories(dir).Length > 0;
            }
            catch { return false; }
        }

        /// <summary>
        /// Physically renames a legacy backup root onto the current default root (same
        /// parent folder, so this is a same-volume rename). Runs only when the legacy
        /// root holds snapshots and the new root holds none; an existing empty new root
        /// is removed first. Never merges two roots that both hold snapshots and never
        /// deletes a non-empty folder. Returns true when the migration ran.
        /// </summary>
        public static bool MigrateLegacyRoot(string newRoot, string legacyRoot)
        {
            try
            {
                if (string.IsNullOrEmpty(newRoot) || string.IsNullOrEmpty(legacyRoot)) return false;
                if (string.Equals(Path.GetFullPath(newRoot).TrimEnd('\\'),
                        Path.GetFullPath(legacyRoot).TrimEnd('\\'),
                        StringComparison.OrdinalIgnoreCase)) return false;
                if (!HasSnapshots(legacyRoot) || HasSnapshots(newRoot)) return false;

                if (Directory.Exists(newRoot))
                {
                    // Only an empty shell may be replaced; anything else stays untouched.
                    if (Directory.GetFileSystemEntries(newRoot).Length > 0)
                    {
                        string snaps = SnapshotsRoot(newRoot);
                        bool onlyEmptySnaps = Directory.Exists(snaps) &&
                            Directory.GetFileSystemEntries(newRoot).Length == 1 &&
                            Directory.GetFileSystemEntries(snaps).Length == 0;
                        if (!onlyEmptySnaps) return false;
                    }
                    FileUtil.DeleteTreeSafe(newRoot);
                }
                Directory.Move(legacyRoot, newRoot);
                return Directory.Exists(SnapshotsRoot(newRoot));
            }
            catch { return false; }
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
            // Whole title-folder fingerprint: saves + storage + settings.ini AND every
            // other captured entry, so a change anywhere in the snapshot's scope
            // triggers a refresh (a settings-only change must not be missed either).
            // The volatile temp cache is excluded, matching what snapshots capture.
            try
            {
                foreach (string entry in Directory.GetFileSystemEntries(titleDir))
                {
                    string entryName = Path.GetFileName(entry);
                    if (IsVolatileEntry(entryName)) continue;
                    if (Directory.Exists(entry))
                    {
                        FingerprintDir(entry, visited, ref files, ref bytes, ref newest);
                    }
                    else if (File.Exists(entry))
                    {
                        try
                        {
                            FileInfo fi = new FileInfo(entry);
                            files++;
                            bytes += fi.Length;
                            long t = fi.LastWriteTimeUtc.Ticks;
                            if (t > newest) newest = t;
                        }
                        catch { }
                    }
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
        /// Updates the profile's single rolling "latest" snapshot in place. There is exactly
        /// one main snapshot per profile; every backup refreshes it instead of adding another
        /// timestamped folder, so local/cloud/external storage never piles up.
        /// </summary>
        public static BackupInfo Create(string root, string profile, string titleDir,
            string titleId, string kind, Action<string> progress)
        {
            return CreateNamed(root, profile, titleDir, titleId, kind, progress, LatestName);
        }

        /// <summary>
        /// Copies saves + storage into snapshots\&lt;profile&gt;\&lt;snapshotName&gt;. The copy is built
        /// in a .partial folder and only swapped in once its metadata is written, so a
        /// half-written snapshot is never listed or restored, and a failed update leaves the
        /// previous rolling copy intact.
        /// </summary>
        public static BackupInfo CreateNamed(string root, string profile, string titleDir,
            string titleId, string kind, Action<string> progress, string snapshotName)
        {
            if (string.IsNullOrEmpty(snapshotName)) snapshotName = LatestName;
            foreach (char c in snapshotName)
                if (!char.IsLetterOrDigit(c) && c != '-' && c != '_')
                    throw new InvalidOperationException("Invalid snapshot name: " + snapshotName);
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
            RecoverRolling(profileRoot, snapshotName);
            if (string.Equals(snapshotName, LatestName, StringComparison.OrdinalIgnoreCase))
                RecoverRolling(profileRoot, PreviousName);

            DateTime created = DateTime.Now;
            string final = Path.Combine(profileRoot, snapshotName);
            string partial = final + ".partial";
            string previous = final + ".__old";

            FileUtil.DeleteTreeSafe(partial);
            FileUtil.DeleteTreeSafe(previous);
            long bytes = 0;
            try
            {
                Directory.CreateDirectory(partial);
                // Complete title-folder capture: every top-level entry (saves, storage,
                // settings.ini and anything else the current runner build keeps there)
                // is copied exactly, except the volatile temp cache. A snapshot therefore
                // never depends on a pre-existing profile folder for the missing half of
                // its structure, and stays complete when a future runner adds entries.
                foreach (string entry in Directory.GetFileSystemEntries(titleDir))
                {
                    string entryName = Path.GetFileName(entry);
                    if (IsVolatileEntry(entryName)) continue;
                    if (Directory.Exists(entry))
                    {
                        if (FileUtil.IsBrokenLink(entry)) continue;
                        bytes += FileUtil.CopyTree(entry, Path.Combine(partial, entryName), progress, entryName);
                    }
                    else if (File.Exists(entry))
                    {
                        string dest = Path.Combine(partial, entryName);
                        File.Copy(entry, dest, true);
                        try { bytes += new FileInfo(entry).Length; } catch { }
                    }
                }

                if (hasSaves && FileUtil.ContainsFile(saves) && !FileUtil.ContainsFile(Path.Combine(partial, "saves")))
                    throw new IOException("The backup of the saves folder is empty. The snapshot was discarded.");

                // Completeness proof: the copy's file inventory must match the source
                // exactly (same relative paths, same sizes; volatile temp excluded on
                // both sides). A half-copied snapshot is discarded here, never swapped in.
                VerifyCompleteCopy(titleDir, partial);

                // The preserved settings.ini rides along as a regular captured file.
                // Restore only applies it when the target profile has no settings of
                // its own (for example a recreated deleted profile); the shared live
                // settings of an existing profile are never overwritten by a restore.
                bool hasSettings = File.Exists(Path.Combine(partial, "settings.ini"));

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
                info.FormatVersion = CurrentFormat;
                info.AppVersion = AppPaths.AppVersion;

                WriteMeta(partial, info);
                // Integrity manifest over the copies as written (not the sources):
                // a snapshot corrupted in storage, by a partial cloud sync or by a
                // future tool is detected at restore time, before anything is touched.
                WriteManifest(partial);

                // Swap the completed copy in over the previous rolling snapshot. The old
                // copy is held at .__old until the new one is in place, so a crash or a
                // failed move can always put the previous snapshot back.
                bool hadFinal = Directory.Exists(final);
                bool isLatestSlot = string.Equals(snapshotName, LatestName,
                    StringComparison.OrdinalIgnoreCase);
                // Previous-generation rotation: a validated candidate whose content actually
                // changed displaces the old "latest" into "previous" instead of deleting it,
                // so the last good generation is always one restore away. A same-content
                // refresh (format upgrade) rotates nothing and keeps the existing previous.
                BackupInfo oldFinal = hadFinal ? Read(final) : null;
                bool rotate = isLatestSlot && hadFinal && oldFinal != null &&
                    oldFinal.Stamp.Length > 0 &&
                    !string.Equals(oldFinal.Stamp, stamp, StringComparison.Ordinal);
                string previousFinal = Path.Combine(profileRoot, PreviousName);
                string previousDisplaced = previousFinal + ".__old";
                bool hadPreviousSlot = rotate && Directory.Exists(previousFinal);
                if (hadPreviousSlot)
                {
                    FileUtil.DeleteTreeSafe(previousDisplaced);
                    Directory.Move(previousFinal, previousDisplaced);
                }
                if (hadFinal) Directory.Move(final, previous);
                try
                {
                    Directory.Move(partial, final);
                }
                catch
                {
                    try
                    {
                        if (hadFinal && Directory.Exists(previous) && !Directory.Exists(final))
                            Directory.Move(previous, final);
                        if (hadPreviousSlot && Directory.Exists(previousDisplaced) &&
                            !Directory.Exists(previousFinal))
                            Directory.Move(previousDisplaced, previousFinal);
                    }
                    catch { }
                    throw;
                }
                if (rotate)
                {
                    bool rotated = false;
                    try { Directory.Move(previous, previousFinal); rotated = true; }
                    catch { }
                    if (!rotated)
                    {
                        // The new latest is safely in place; fall back to the pre-rotation
                        // behavior for the displaced copy and restore the old previous.
                        try { FileUtil.DeleteTreeSafe(previous); } catch { }
                        if (hadPreviousSlot && Directory.Exists(previousDisplaced) &&
                            !Directory.Exists(previousFinal))
                        {
                            try { Directory.Move(previousDisplaced, previousFinal); } catch { }
                        }
                    }
                    else if (Directory.Exists(previousDisplaced))
                    {
                        try { FileUtil.DeleteTreeSafe(previousDisplaced); } catch { }
                    }
                }
                else if (hadFinal)
                {
                    try { FileUtil.DeleteTreeSafe(previous); } catch { }
                }

                if (isLatestSlot)
                {
                    PruneLegacySnapshots(root, profile); // migration: collapse old timestamped snapshots
                    ClearDeleted(root, profile); // a fresh rolling backup exists again
                    ClearQuarantine(root, profile); // a promoted latest resolves any block
                }
                return info;
            }
            catch
            {
                try { FileUtil.DeleteTreeSafe(partial); } catch { }
                throw;
            }
        }

        /// <summary>
        /// Repairs a crash mid-swap of a rolling snapshot: if the swap died after the old
        /// copy was set aside but before the new one moved in, the set-aside copy is the
        /// last good snapshot and goes back. If both exist, the new copy already won and
        /// the set-aside copy is stale.
        /// </summary>
        private static void RecoverRolling(string profileRoot, string snapshotName)
        {
            try
            {
                string final = Path.Combine(profileRoot, snapshotName);
                string previous = final + ".__old";
                if (!Directory.Exists(previous)) return;
                if (!Directory.Exists(final)) Directory.Move(previous, final);
                else FileUtil.DeleteTreeSafe(previous);
            }
            catch { }
        }

        /// <summary>
        /// Deletes every non-rolling (legacy timestamped) snapshot of a profile. Used for
        /// the one-time migration to the rolling model and by retention afterwards (a
        /// legacy folder can only reappear through an old cloud import).
        /// </summary>
        private static int PruneLegacySnapshots(string root, string profile)
        {
            int removed = 0;
            foreach (BackupInfo info in List(root, profile))
            {
                if (IsRollingName(info.FolderName)) continue;
                if (!IsManagedSnapshot(root, info.Dir)) continue;
                try { FileUtil.DeleteTreeSafe(info.Dir); removed++; }
                catch { }
            }
            return removed;
        }

        /// <summary>
        /// One-time migration of a pre-rolling profile folder to the clean model: if there
        /// is no "latest" yet, the newest legacy timestamped snapshot is promoted to
        /// "latest" (its backup.ini stamp is preserved, so an unchanged save still skips
        /// the next backup); every other legacy snapshot is deleted. Idempotent and cheap
        /// once migrated. Never deletes the "before-restore" safety copy.
        /// </summary>
        public static void MigrateToRolling(string root, string profile)
        {
            try
            {
                string profileRoot = ProfileRoot(root, profile);
                if (!Directory.Exists(profileRoot)) return;
                RecoverRolling(profileRoot, LatestName);
                RecoverRolling(profileRoot, PreviousName);

                List<BackupInfo> list = List(root, profile);
                if (list.Count == 0) return;

                bool hasLatest = false;
                BackupInfo newestLegacy = null;
                foreach (BackupInfo info in list)
                {
                    if (info.IsLatest) hasLatest = true;
                    else if (!info.IsBeforeRestore && !info.IsPrevious && !info.IsQuarantine &&
                             newestLegacy == null) newestLegacy = info;
                }

                // Deleted content must never be promoted back into existence: if the
                // newest legacy snapshot is exactly what the user deleted, every
                // legacy copy of that incarnation goes instead of becoming "latest".
                if (!hasLatest && newestLegacy != null &&
                    IsDeletedSuppressed(root, profile, newestLegacy.Stamp))
                {
                    foreach (BackupInfo info in list)
                    {
                        if (IsRollingName(info.FolderName)) continue;
                        if (!Directory.Exists(info.Dir)) continue;
                        if (!IsManagedSnapshot(root, info.Dir)) continue;
                        try { FileUtil.DeleteTreeSafe(info.Dir); } catch { }
                    }
                    return;
                }

                if (!hasLatest && newestLegacy != null)
                {
                    string dest = Path.Combine(profileRoot, LatestName);
                    if ((Directory.Exists(dest) && Read(dest) == null) || File.Exists(dest))
                        FileUtil.DeleteTreeSafe(dest);
                    if (!Directory.Exists(dest))
                        Directory.Move(newestLegacy.Dir, dest);
                }

                foreach (BackupInfo info in list)
                {
                    if (IsRollingName(info.FolderName)) continue;
                    if (newestLegacy != null &&
                        string.Equals(info.FolderName, newestLegacy.FolderName,
                            StringComparison.OrdinalIgnoreCase)) continue;
                    if (!Directory.Exists(info.Dir)) continue;
                    if (!IsManagedSnapshot(root, info.Dir)) continue;
                    try { FileUtil.DeleteTreeSafe(info.Dir); } catch { }
                }
            }
            catch { }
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

        /// <summary>Relative-path -> size inventory of every regular file under a root.
        /// Top-level volatile entries are skipped when <paramref name="skipVolatileTop"/>
        /// is set (source side); the snapshot's own backup.ini/manifest are skipped at
        /// the root (copy side). Junction loops are cut with a visited set.</summary>
        private static Dictionary<string, long> Inventory(string rootDir, bool skipVolatileTop)
        {
            Dictionary<string, long> map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(rootDir) || !Directory.Exists(rootDir)) return map;
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectInventory(rootDir, rootDir, map, visited, skipVolatileTop);
            return map;
        }

        private static void CollectInventory(string rootDir, string current,
            Dictionary<string, long> map, HashSet<string> visited, bool skipVolatileTop)
        {
            string canon;
            try { canon = Path.GetFullPath(current).TrimEnd('\\'); } catch { return; }
            if (!visited.Add(canon)) return;
            bool isRoot = string.Equals(canon, Path.GetFullPath(rootDir).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);

            try
            {
                foreach (string file in Directory.GetFiles(current))
                {
                    string rel = file.Substring(rootDir.Length).TrimStart('\\');
                    if (isRoot && (string.Equals(rel, MetaName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(rel, ManifestName, StringComparison.OrdinalIgnoreCase))) continue;
                    try { map[rel] = new FileInfo(file).Length; } catch { }
                }
            }
            catch { }

            try
            {
                foreach (string child in Directory.GetDirectories(current))
                {
                    string childName = Path.GetFileName(child);
                    if (isRoot && skipVolatileTop && IsVolatileEntry(childName)) continue;
                    if (FileUtil.IsBrokenLink(child)) continue;
                    CollectInventory(rootDir, child, map, visited, skipVolatileTop);
                }
            }
            catch { }
        }

        /// <summary>
        /// Proves a freshly built partial snapshot is an exact copy of the profile title
        /// folder (volatile temp excluded): identical relative paths and sizes. Throws
        /// on the first discrepancy so a partial copy can never become a snapshot —
        /// the previous rolling backup stays in place untouched.
        /// </summary>
        private static void VerifyCompleteCopy(string titleDir, string partialDir)
        {
            Dictionary<string, long> expected = Inventory(titleDir, true);
            Dictionary<string, long> actual = Inventory(partialDir, false);
            foreach (KeyValuePair<string, long> e in expected)
            {
                long size;
                if (!actual.TryGetValue(e.Key, out size))
                    throw new IOException("The backup copy is missing a file from the profile folder (" +
                        e.Key + "). The snapshot was discarded and the previous backup kept.");
                if (size != e.Value)
                    throw new IOException("The backup copy of a profile file has the wrong size (" +
                        e.Key + "). The snapshot was discarded and the previous backup kept.");
            }
            foreach (string rel in actual.Keys)
            {
                if (!expected.ContainsKey(rel))
                    throw new IOException("The backup copy contains a file that is not in the profile folder (" +
                        rel + "). The snapshot was discarded and the previous backup kept.");
            }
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
            sb.AppendLine("format=" + (info.FormatVersion > 0 ? info.FormatVersion : CurrentFormat));
            sb.AppendLine("app=" + (info.AppVersion ?? ""));
            File.WriteAllText(Path.Combine(dir, MetaName), sb.ToString(), Encoding.UTF8);
        }

        // ---- Integrity manifest (format 2) ----
        // One "SHA256  <relative path>" line per file under saves/, storage/ and the
        // preserved settings.ini. Restore verifies the whole snapshot against it
        // before touching the profile, so a snapshot damaged by bit-rot, a partial
        // cloud/external copy or an interrupted sync can never half-restore over
        // good saves. Legacy format-1 snapshots have no manifest and verify as-is;
        // the structural checks in Restore still apply to them.

        /// <summary>Every data file in a snapshot: all captured entries, i.e. everything
        /// except the snapshot's own backup.ini metadata and manifest. Legacy snapshots
        /// contain the same set minus any newer title entries, so their (absent)
        /// manifests and any format-2 manifests keep verifying exactly.</summary>
        private static List<string> SnapshotDataFiles(string dir)
        {
            List<string> files = new List<string>();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return files;
            foreach (string rel in Inventory(dir, false).Keys)
                files.Add(Path.Combine(dir, rel));
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        private static string ManifestRel(string dir, string file)
        {
            string root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            string full = Path.GetFullPath(file);
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
            return full.Substring(root.Length).Replace('\\', '/');
        }

        private static void WriteManifest(string dir)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (string file in SnapshotDataFiles(dir))
                {
                    string rel = ManifestRel(dir, file);
                    if (rel == null) continue;
                    string hash = FileUtil.Sha256(file);
                    if (hash.Length == 0) continue;
                    sb.AppendLine(hash + "  " + rel);
                }
                File.WriteAllText(Path.Combine(dir, ManifestName), sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>
        /// Verifies a snapshot folder against its SHA-256 manifest. Returns true for
        /// legacy snapshots without a manifest. On failure <paramref name="error"/>
        /// describes the first problem (missing, corrupted or unexpected file).
        /// </summary>
        public static bool VerifyIntegrity(string dir, out string error)
        {
            error = "";
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    error = "the backup folder is missing";
                    return false;
                }
                string manifest = Path.Combine(dir, ManifestName);
                if (!File.Exists(manifest)) return true; // legacy format 1

                Dictionary<string, string> expected =
                    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in File.ReadAllLines(manifest))
                {
                    string line = (raw ?? "").Trim().TrimStart('\uFEFF');
                    if (line.Length == 0) continue;
                    int sep = line.IndexOf("  ", StringComparison.Ordinal);
                    if (sep <= 0) continue;
                    expected[line.Substring(sep + 2).Trim().Replace('\\', '/')] =
                        line.Substring(0, sep).Trim();
                }
                if (expected.Count == 0)
                {
                    error = "its integrity manifest is empty";
                    return false;
                }

                HashSet<string> actual = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in SnapshotDataFiles(dir))
                {
                    string rel = ManifestRel(dir, file);
                    if (rel != null) actual.Add(rel);
                }

                foreach (KeyValuePair<string, string> entry in expected)
                {
                    if (!actual.Contains(entry.Key))
                    {
                        error = "a file is missing from the backup (" + entry.Key + ")";
                        return false;
                    }
                    string disk = Path.Combine(dir, entry.Key.Replace('/', '\\'));
                    string hash = FileUtil.Sha256(disk);
                    if (hash.Length == 0 || !string.Equals(hash, entry.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        error = "a file in the backup is corrupted (" + entry.Key + ")";
                        return false;
                    }
                }
                foreach (string rel in actual)
                {
                    if (!expected.ContainsKey(rel))
                    {
                        error = "the backup contains a file that is not in its manifest (" + rel + ")";
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "the backup could not be checked (" + ex.Message + ")";
                return false;
            }
        }

        public static bool VerifyIntegrity(string dir)
        {
            string error;
            return VerifyIntegrity(dir, out error);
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
                    else if (key == "format")
                    {
                        int fmt;
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out fmt) &&
                            fmt > 0) info.FormatVersion = fmt;
                    }
                    else if (key == "app") info.AppVersion = value;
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
                if (name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".__old", StringComparison.OrdinalIgnoreCase)) continue;
                BackupInfo info = Read(dir);
                if (info == null) continue;
                if (string.IsNullOrEmpty(info.Profile)) info.Profile = profile;
                list.Add(info);
            }
            list.Sort(delegate(BackupInfo a, BackupInfo b)
            {
                int rankA = RollingRank(a.FolderName);
                int rankB = RollingRank(b.FolderName);
                if (rankA != rankB) return rankA.CompareTo(rankB);
                int byCreated = b.Created.CompareTo(a.Created);
                if (byCreated != 0) return byCreated;
                // Folder names are timestamps: a stable tiebreak even if the clock jumped.
                return string.Compare(b.Dir ?? "", a.Dir ?? "", StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private static int RollingRank(string folder)
        {
            if (string.Equals(folder, LatestName, StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(folder, PreviousName, StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(folder, BeforeRestoreName, StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(folder, QuarantineName, StringComparison.OrdinalIgnoreCase)) return 3;
            return 4;
        }

        /// <summary>The snapshot in one exact rolling slot ("previous", "quarantine", ...), or null.</summary>
        public static BackupInfo Slot(string root, string profile, string snapshotName)
        {
            foreach (BackupInfo info in List(root, profile))
            {
                if (string.Equals(info.FolderName, snapshotName, StringComparison.OrdinalIgnoreCase))
                    return info;
            }
            return null;
        }

        /// <summary>Discards the quarantined candidate, if any. Local only; nothing is synced.</summary>
        public static void ClearQuarantine(string root, string profile)
        {
            try
            {
                if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(profile)) return;
                string dir = Path.Combine(ProfileRoot(root, profile), QuarantineName);
                if (Directory.Exists(dir)) FileUtil.DeleteTreeSafe(dir);
            }
            catch { }
        }

        /// <summary>
        /// Damage check for automatic backups: compares the saves/ inventory of the live
        /// profile folder against a known-good snapshot. Returns "" when the change looks
        /// like normal play, or a human-readable reason when save files from the good
        /// snapshot have disappeared, saved data has collapsed, or a file was zeroed.
        /// Thresholds are deliberately coarse (a quarter of the files/bytes) so normal
        /// gameplay rewrites never trip it; blocking is non-destructive — the candidate is
        /// quarantined and the user decides.
        /// </summary>
        public static string SuspiciousSaveChange(string baselineDir, string titleDir)
        {
            try
            {
                if (string.IsNullOrEmpty(baselineDir) || !Directory.Exists(baselineDir) ||
                    string.IsNullOrEmpty(titleDir) || !Directory.Exists(titleDir)) return "";

                Dictionary<string, long> baseline = Inventory(baselineDir, false);
                Dictionary<string, long> current = Inventory(titleDir, true);
                // Compare saves paths without their version segments: this game's saves
                // live under saves\<container>\vNN\... and every normal save bumps NN
                // (v11 -> v12, v313 -> v327) and drops the old folder, which raw path
                // comparison would misread as mass file loss. The container + file name
                // identify the save; the version number is churn, not identity.
                Dictionary<string, long> oldSaves = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, long> newSaves = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, long> entry in baseline)
                    if (IsSavesPath(entry.Key)) oldSaves[VersionFreePath(entry.Key)] = entry.Value;
                foreach (KeyValuePair<string, long> entry in current)
                    if (IsSavesPath(entry.Key)) newSaves[VersionFreePath(entry.Key)] = entry.Value;

                int oldCount = 0, missing = 0, zeroed = 0;
                long oldBytes = 0, newBytes = 0;
                foreach (KeyValuePair<string, long> entry in oldSaves)
                {
                    oldCount++;
                    oldBytes += entry.Value;
                    long now;
                    if (!newSaves.TryGetValue(entry.Key, out now)) missing++;
                    else if (entry.Value > 0 && now == 0) zeroed++;
                }
                if (oldCount == 0) return "";
                foreach (KeyValuePair<string, long> entry in newSaves)
                    newBytes += entry.Value;

                List<string> parts = new List<string>();
                if (missing * 4 >= oldCount)
                    parts.Add(missing + " of " + oldCount + " save files from the last good backup are missing");
                // The byte-shrink rule needs a large enough baseline to judge: on a tiny
                // save set a legitimate rewrite easily shrinks by a quarter, while the
                // missing-file and zeroed rules above still catch real damage there.
                if (oldBytes >= 8192 && newBytes * 4 < oldBytes * 3)
                    parts.Add("saved data shrank from " + FileUtil.FormatBytes(oldBytes) +
                              " to " + FileUtil.FormatBytes(newBytes));
                if (zeroed > 0)
                    parts.Add(zeroed + (zeroed == 1 ? " save file is" : " save files are") +
                              " now empty (0 bytes)");
                return string.Join("; ", parts.ToArray());
            }
            catch { return ""; }
        }

        private static bool IsSavesPath(string rel)
        {
            return rel != null && rel.StartsWith("saves\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The relative path with every "v&lt;digits&gt;" segment removed (see the
        /// version-churn note in SuspiciousSaveChange).</summary>
        private static string VersionFreePath(string rel)
        {
            string[] parts = rel.Split('\\');
            List<string> kept = new List<string>();
            foreach (string part in parts)
            {
                if (part.Length > 1 && (part[0] == 'v' || part[0] == 'V'))
                {
                    bool digits = true;
                    for (int i = 1; i < part.Length; i++)
                        if (part[i] < '0' || part[i] > '9') { digits = false; break; }
                    if (digits) continue;
                }
                kept.Add(part);
            }
            return string.Join("\\", kept.ToArray());
        }

        /// <summary>The rolling "latest" snapshot, or (before migration) the newest legacy one.</summary>
        public static BackupInfo Latest(string root, string profile)
        {
            List<BackupInfo> list = List(root, profile);
            foreach (BackupInfo info in list)
                if (info.IsLatest) return info;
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

        /// <summary>
        /// Rolling retention: a profile keeps "latest" plus the previous generation and the
        /// single "before-restore" safety copy (and a held quarantine candidate). Every legacy
        /// timestamped snapshot is removed, which also collapses pre-upgrade backup folders
        /// on first use. The keep argument is ignored now and remains only so existing call
        /// sites keep compiling.
        /// </summary>
        public static int ApplyRetention(string root, string profile, int keep)
        {
            return PruneLegacySnapshots(root, profile);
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

        // ---- Deleted-backup tombstones ----
        // When a user explicitly deletes a profile's backup, the fingerprint of the
        // save content that was deleted is recorded here. Automatic backup paths
        // (startup/idle/after-game sync) must never recreate a backup for that exact
        // content: deleting a backup is a deliberate, permanent act, and the entry
        // must stay gone in the local root, on the external mirror and in the cloud.
        // As soon as the saves actually change (different fingerprint) or the user
        // backs up manually, the tombstone no longer applies and protection resumes.

        public const string DeletedMetaName = "deleted-backups.ini";

        private static string DeletedFile(string root)
        {
            return Path.Combine(root, DeletedMetaName);
        }

        private static Dictionary<string, string> ReadDeleted(string root)
        {
            Dictionary<string, string> map =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string file = DeletedFile(root);
                if (!File.Exists(file)) return map;
                foreach (string raw in File.ReadAllLines(file))
                {
                    string line = (raw ?? "").Trim();
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    string stamp = line.Substring(0, tab).Trim();
                    string key = SafeName(line.Substring(tab + 1).Trim());
                    if (stamp.Length > 0) map[key] = stamp;
                }
            }
            catch { }
            return map;
        }

        private static void WriteDeleted(string root, Dictionary<string, string> map)
        {
            try
            {
                string file = DeletedFile(root);
                if (map == null || map.Count == 0)
                {
                    if (File.Exists(file)) File.Delete(file);
                    return;
                }
                Directory.CreateDirectory(root);
                StringBuilder sb = new StringBuilder();
                List<string> keys = new List<string>(map.Keys);
                keys.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string key in keys)
                    sb.AppendLine(map[key] + "\t" + key);
                File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>Fingerprint recorded for an explicitly deleted backup, or "".</summary>
        public static string DeletedStamp(string root, string profile)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(profile)) return "";
            string stamp;
            return ReadDeleted(root).TryGetValue(SafeName(profile), out stamp) ? stamp : "";
        }

        /// <summary>True when auto-backup must not recreate a backup for this exact content.</summary>
        public static bool IsDeletedSuppressed(string root, string profile, string stamp)
        {
            if (string.IsNullOrEmpty(stamp)) return false;
            return string.Equals(DeletedStamp(root, profile), stamp, StringComparison.Ordinal);
        }

        /// <summary>Records that `stamp` content was deliberately deleted for this profile.</summary>
        public static void RecordDeleted(string root, string profile, string stamp)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(profile) ||
                string.IsNullOrEmpty(stamp)) return;
            Dictionary<string, string> map = ReadDeleted(root);
            map[SafeName(profile)] = stamp;
            WriteDeleted(root, map);
        }

        /// <summary>Forgets a profile's tombstone (a fresh backup exists again).</summary>
        public static void ClearDeleted(string root, string profile)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(profile)) return;
            Dictionary<string, string> map = ReadDeleted(root);
            if (map.Remove(SafeName(profile))) WriteDeleted(root, map);
        }

        /// <summary>Moves a tombstone to a profile's new name after a rename.</summary>
        public static void RenameDeleted(string root, string oldProfile, string newProfile)
        {
            string stamp = DeletedStamp(root, oldProfile);
            if (stamp.Length == 0) return;
            ClearDeleted(root, oldProfile);
            RecordDeleted(root, newProfile, stamp);
        }

        // ---- Rename journal ----
        // A rename must never fork a profile's backup identity. The rename itself
        // moves every local copy immediately; copies that cannot be reached at that
        // moment (Drive offline, external drive unplugged) are recorded here and
        // healed by the next cloud listing: the old cloud folder is renamed to the
        // new name, or deleted when the new-name folder already holds the same
        // rolling snapshot. Entries are cleared once the old folder is gone.

        public const string RenamedMetaName = "renamed-profiles.ini";

        private static string RenamedFile(string root)
        {
            return Path.Combine(root, RenamedMetaName);
        }

        /// <summary>Recorded renames: old SafeName -> current profile name.</summary>
        public static Dictionary<string, string> RenameMap(string root)
        {
            Dictionary<string, string> map =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string file = RenamedFile(root);
                if (!File.Exists(file)) return map;
                foreach (string raw in File.ReadAllLines(file))
                {
                    string line = (raw ?? "").Trim();
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    string key = SafeName(line.Substring(0, tab).Trim());
                    string value = line.Substring(tab + 1).Trim();
                    if (value.Length > 0) map[key] = value;
                }
            }
            catch { }
            return map;
        }

        private static void WriteRenames(string root, Dictionary<string, string> map)
        {
            try
            {
                string file = RenamedFile(root);
                if (map == null || map.Count == 0)
                {
                    if (File.Exists(file)) File.Delete(file);
                    return;
                }
                Directory.CreateDirectory(root);
                StringBuilder sb = new StringBuilder();
                List<string> keys = new List<string>(map.Keys);
                keys.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string key in keys)
                    sb.AppendLine(key + "\t" + map[key]);
                File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>Records oldName -> newName, collapsing chains (A-&gt;B then B-&gt;C leaves A-&gt;C).</summary>
        public static void RecordRename(string root, string oldProfile, string newProfile)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(oldProfile) ||
                string.IsNullOrEmpty(newProfile)) return;
            string oldKey = SafeName(oldProfile);
            if (string.Equals(oldKey, SafeName(newProfile), StringComparison.OrdinalIgnoreCase))
                return; // case-only rename: same folder identity everywhere
            Dictionary<string, string> map = RenameMap(root);
            foreach (string key in new List<string>(map.Keys))
            {
                if (string.Equals(SafeName(map[key]), oldKey, StringComparison.OrdinalIgnoreCase))
                    map[key] = newProfile;
            }
            map[oldKey] = newProfile;
            WriteRenames(root, map);
        }

        /// <summary>Forgets one journal entry (its old cloud folder has been healed or is gone).</summary>
        public static void ClearRename(string root, string oldProfile)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(oldProfile)) return;
            Dictionary<string, string> map = RenameMap(root);
            if (map.Remove(SafeName(oldProfile))) WriteRenames(root, map);
        }

        /// <summary>Final name for a journal old-name, following the chain, or "".</summary>
        public static string ResolveRename(Dictionary<string, string> map, string oldProfile)
        {
            if (map == null || map.Count == 0 || string.IsNullOrEmpty(oldProfile)) return "";
            string current = (oldProfile ?? "").Trim();
            for (int i = 0; i < 16; i++)
            {
                string next;
                string key = SafeName(current);
                if (!map.TryGetValue(key, out next) || string.IsNullOrEmpty(next)) break;
                if (string.Equals(SafeName(next), key, StringComparison.OrdinalIgnoreCase)) break;
                current = next.Trim();
            }
            return string.Equals(SafeName(current), SafeName(oldProfile),
                StringComparison.OrdinalIgnoreCase) ? "" : current;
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

            // Integrity gate: a format-2 snapshot must match its SHA-256 manifest
            // exactly before anything in the profile is touched, so long-stored or
            // partially-synced backups can never overwrite good saves with damaged
            // content. Legacy snapshots without a manifest keep the checks above.
            string integrityError;
            if (!VerifyIntegrity(info.Dir, out integrityError))
                throw new InvalidDataException(
                    "This backup failed its integrity check: " + integrityError + ".\n\n" +
                    "Nothing was changed. The backup copy is damaged or incomplete - " +
                    "restore an older snapshot, or re-create this backup from the profile.");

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

            // Complete-capture entries beyond saves/storage: any other folder the
            // snapshot holds is restored the same swapped/rolled-back way, and any
            // other file (settings.ini handled separately below) replaces in kind.
            List<string> extraDirs = new List<string>();
            List<string> extraFiles = new List<string>();
            foreach (string d in Directory.GetDirectories(info.Dir))
            {
                string n = Path.GetFileName(d);
                if (string.Equals(n, "saves", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "storage", StringComparison.OrdinalIgnoreCase)) continue;
                extraDirs.Add(n);
            }
            foreach (string f in Directory.GetFiles(info.Dir))
            {
                string n = Path.GetFileName(f);
                if (string.Equals(n, MetaName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, ManifestName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "settings.ini", StringComparison.OrdinalIgnoreCase)) continue;
                extraFiles.Add(n);
            }
            foreach (string n in extraDirs)
            {
                if (Junction.IsJunction(Path.Combine(targetTitleDir, n)))
                    throw new InvalidOperationException(
                        "This profile's \"" + n + "\" folder is a link, so restoring into it would change the " +
                        "linked folder. Delete the profile and import the folder again (an import " +
                        "always makes a private copy), then restore.");
            }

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
            foreach (string n in extraDirs)
            {
                string oldPath = Path.Combine(targetTitleDir, n + ".__old");
                if (Directory.Exists(oldPath))
                    throw new InvalidOperationException(
                        "A previous restore did not finish. Your previous \"" + n + "\" folder is preserved in:\n" +
                        oldPath + "\nRename it back to \"" + n + "\" (or delete it yourself once you no " +
                        "longer need it), then try the restore again.");
            }
            foreach (string n in extraFiles)
            {
                string oldPath = Path.Combine(targetTitleDir, n + ".__old");
                if (File.Exists(oldPath))
                    throw new InvalidOperationException(
                        "A previous restore did not finish. Your previous file is preserved in:\n" +
                        oldPath + "\nRename it back to \"" + n + "\" (or delete it yourself once you no " +
                        "longer need it), then try the restore again.");
            }

            Dictionary<string, bool> extraDirOrig = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, bool> extraFileOrig = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (string n in extraDirs)
                extraDirOrig[n] = Directory.Exists(Path.Combine(targetTitleDir, n));
            foreach (string n in extraFiles)
                extraFileOrig[n] = File.Exists(Path.Combine(targetTitleDir, n));

            FileUtil.DeleteTreeSafe(savesNew);
            FileUtil.DeleteTreeSafe(storageNew);
            FileUtil.DeleteTreeSafe(savesOld);
            FileUtil.DeleteTreeSafe(storageOld);
            foreach (string n in extraDirs)
                FileUtil.DeleteTreeSafe(Path.Combine(targetTitleDir, n + ".__restore"));
            foreach (string n in extraFiles)
            {
                try { File.Delete(Path.Combine(targetTitleDir, n + ".__restore")); } catch { }
            }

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

                foreach (string n in extraDirs)
                {
                    if (progress != null) progress("Preparing the " + n + " copy...");
                    bytes += FileUtil.CopyTree(Path.Combine(info.Dir, n),
                        Path.Combine(targetTitleDir, n + ".__restore"), progress, n);
                    string prepared = Path.Combine(targetTitleDir, n + ".__restore");
                    if (FileUtil.ContainsFile(Path.Combine(info.Dir, n)) && !FileUtil.ContainsFile(prepared))
                        throw new IOException("The prepared " + n + " copy is empty. Nothing was replaced.");
                }
                foreach (string n in extraFiles)
                {
                    string src = Path.Combine(info.Dir, n);
                    File.Copy(src, Path.Combine(targetTitleDir, n + ".__restore"), true);
                    try { bytes += new FileInfo(src).Length; } catch { }
                }

                if (hasSaves && origSaves) Directory.Move(saves, savesOld);
                if (hasStorage && origStorage) Directory.Move(storage, storageOld);
                foreach (string n in extraDirs)
                {
                    string dest = Path.Combine(targetTitleDir, n);
                    if (extraDirOrig[n]) Directory.Move(dest, dest + ".__old");
                }
                foreach (string n in extraFiles)
                {
                    string dest = Path.Combine(targetTitleDir, n);
                    if (extraFileOrig[n]) File.Move(dest, dest + ".__old");
                }

                if (hasSaves) Directory.Move(savesNew, saves);
                if (hasStorage) Directory.Move(storageNew, storage);
                foreach (string n in extraDirs)
                    Directory.Move(Path.Combine(targetTitleDir, n + ".__restore"),
                        Path.Combine(targetTitleDir, n));
                foreach (string n in extraFiles)
                    File.Move(Path.Combine(targetTitleDir, n + ".__restore"),
                        Path.Combine(targetTitleDir, n));

                try { if (hasSaves && origSaves) FileUtil.DeleteTreeSafe(savesOld); } catch { }
                try { if (hasStorage && origStorage) FileUtil.DeleteTreeSafe(storageOld); } catch { }
                foreach (string n in extraDirs)
                {
                    try { FileUtil.DeleteTreeSafe(Path.Combine(targetTitleDir, n + ".__old")); } catch { }
                }
                foreach (string n in extraFiles)
                {
                    try { File.Delete(Path.Combine(targetTitleDir, n + ".__old")); } catch { }
                }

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

                int restoredFiles = CountFiles(saves) + CountFiles(storage);
                foreach (string n in extraDirs)
                    restoredFiles += CountFiles(Path.Combine(targetTitleDir, n));
                foreach (string n in extraFiles)
                    if (File.Exists(Path.Combine(targetTitleDir, n))) restoredFiles++;

                RestoreResult result = new RestoreResult();
                result.Bytes = bytes;
                result.Files = restoredFiles;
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

                    foreach (string n in extraDirs)
                    {
                        string dest = Path.Combine(targetTitleDir, n);
                        string oldPath = dest + ".__old";
                        if (extraDirOrig[n])
                        {
                            if (Directory.Exists(oldPath))
                            {
                                if (Directory.Exists(dest)) FileUtil.DeleteTreeSafe(dest);
                                Directory.Move(oldPath, dest);
                            }
                        }
                        else if (Directory.Exists(dest))
                        {
                            FileUtil.DeleteTreeSafe(dest);
                        }
                    }
                    foreach (string n in extraFiles)
                    {
                        string dest = Path.Combine(targetTitleDir, n);
                        string oldPath = dest + ".__old";
                        if (extraFileOrig[n])
                        {
                            if (File.Exists(oldPath))
                            {
                                if (File.Exists(dest)) File.Delete(dest);
                                File.Move(oldPath, dest);
                            }
                        }
                        else if (File.Exists(dest))
                        {
                            File.Delete(dest);
                        }
                    }
                }
                catch { }
                try { FileUtil.DeleteTreeSafe(savesNew); } catch { }
                try { FileUtil.DeleteTreeSafe(storageNew); } catch { }
                foreach (string n in extraDirs)
                {
                    try { FileUtil.DeleteTreeSafe(Path.Combine(targetTitleDir, n + ".__restore")); } catch { }
                }
                foreach (string n in extraFiles)
                {
                    try { File.Delete(Path.Combine(targetTitleDir, n + ".__restore")); } catch { }
                }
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
