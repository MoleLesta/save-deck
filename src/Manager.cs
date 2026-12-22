// SaveDeck - profile, import and launch logic.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;

namespace SaveDeck
{
    public sealed class ProfileInfo
    {
        public string Name;
        public string Dir;
        public string TitleDir;
        public bool HasTitle;
        public bool HasSaves;
        public bool HasStorage;
        /// <summary>The saves/storage folders exist and actually contain files.</summary>
        public bool SavesHaveFiles;
        public bool StorageHaveFiles;
        /// <summary>A junction that points at a missing target, so the folder is unreachable.</summary>
        public bool SavesBroken;
        public bool StorageBroken;
        /// <summary>The profile's title/saves/storage is a junction, so it is not a private copy.</summary>
        public bool TitleLinked;
        public bool SavesLinked;
        public bool StorageLinked;
        public string LinkedTarget = "";
        /// <summary>
        /// Another listed profile whose saves/storage resolve to the very same folder.
        /// The two names are then aliases of one save, not separate progressions.
        /// </summary>
        public string SharedWith = "";
        public DateTime Modified = DateTime.MinValue;
        public bool IsActive;
        public bool IsBackup;
        public long SizeBytes = -1;
        /// <summary>The most recently written save file found under the saves folder.</summary>
        public DateTime NewestSaveTime = DateTime.MinValue;
        /// <summary>Container name without its hash, for example "SARC0015" or "Player".</summary>
        public string NewestSaveName = "";
        /// <summary>Version folder, for example "v1961".</summary>
        public string NewestSaveVersion = "";
        /// <summary>
        /// The newest SARC story/progression save. Small Player/Settings writes can be newer
        /// than the last story save, so the two are reported separately.
        /// </summary>
        public DateTime NewestStoryTime = DateTime.MinValue;
        public string NewestStoryName = "";
        public string NewestStoryVersion = "";
        /// <summary>The newest Player container file, for separation from story progress.</summary>
        public DateTime NewestPlayerTime = DateTime.MinValue;
        public string NewestPlayerName = "";
        public string NewestPlayerVersion = "";

        public bool IsLinked
        {
            get { return TitleLinked || SavesLinked || StorageLinked; }
        }

        public bool IsShared
        {
            get { return !string.IsNullOrEmpty(SharedWith); }
        }

        public bool SavesEmpty
        {
            get { return HasSaves && !SavesHaveFiles && !SavesBroken; }
        }

        public bool StorageEmpty
        {
            get { return HasStorage && !StorageHaveFiles && !StorageBroken; }
        }

        public bool SaveReady
        {
            get { return HasSaves && SavesHaveFiles && !SavesBroken; }
        }

        public bool StorageReady
        {
            get { return HasStorage && StorageHaveFiles && !StorageBroken; }
        }

        public string SizeText
        {
            get { return SizeBytes < 0 ? "..." : FileUtil.FormatBytes(SizeBytes); }
        }

        /// <summary>Human readable newest save, for example "SARC0015 v1961  -  2026-12-06  22:35".</summary>
        public string NewestSaveText
        {
            get { return FormatSave(NewestSaveName, NewestSaveVersion, NewestSaveTime, false); }
        }

        /// <summary>Compact newest save for the profile table, for example "SARC0015 v1961  12-06 22:35".</summary>
        public string NewestSaveShort
        {
            get { return FormatSave(NewestSaveName, NewestSaveVersion, NewestSaveTime, true); }
        }

        public string NewestStoryText
        {
            get { return FormatSave(NewestStoryName, NewestStoryVersion, NewestStoryTime, false); }
        }

        public string NewestStoryShort
        {
            get { return FormatSave(NewestStoryName, NewestStoryVersion, NewestStoryTime, true); }
        }

        public string NewestPlayerText
        {
            get { return FormatSave(NewestPlayerName, NewestPlayerVersion, NewestPlayerTime, false); }
        }

        public string NewestPlayerShort
        {
            get { return FormatSave(NewestPlayerName, NewestPlayerVersion, NewestPlayerTime, true); }
        }

        private static string FormatSave(string name, string version, DateTime time, bool compact)
        {
            if (time == DateTime.MinValue) return "";
            string tag = (name ?? "").Trim();
            string v = (version ?? "").Trim();
            if (v.Length > 0) tag = tag.Length == 0 ? v : tag + " " + v;
            if (tag.Length == 0) tag = "save";
            string stamp = compact
                ? time.ToString("MM-dd HH:mm")
                : time.ToString("yyyy-MM-dd  HH:mm");
            return tag + "  " + stamp;
        }
    }

    public sealed class ImportResult
    {
        public string TitleFolder = "";
        public long Bytes;
        public bool HadSettings;
        public bool HadTemp;
        public bool MissingSaves;
        public bool MissingStorage;
        /// <summary>The saves/storage folder existed but had no files, so nothing useful was copied.</summary>
        public bool EmptySaves;
        public bool EmptyStorage;
        /// <summary>Where the source's saves/storage/title link points, if it was a link.</summary>
        public string LinkedSavesTo = "";
        public string LinkedStorageTo = "";
        public string LinkedTitleTo = "";
        /// <summary>An existing profile that resolves to exactly the same save data, if any.</summary>
        public string SameAsProfile = "";
        /// <summary>Reparse points found inside the imported profile. Must be 0 for a private copy.</summary>
        public int DestinationLinks;

        public bool IsLinked
        {
            get
            {
                return LinkedSavesTo.Length > 0 || LinkedStorageTo.Length > 0 || LinkedTitleTo.Length > 0;
            }
        }
    }

    public sealed class LaunchResult
    {
        public Process Process;
        public string StdOutLog = "";
        public string StdErrLog = "";
    }

    public sealed class FrameGenStatusInfo
    {
        public string Text = "";
        public Color Tone = Color.FromArgb(158, 174, 200);
        public bool DlssFilesMissing;
    }

    public sealed class Manager
    {
        public AppConfig Config;

        public Manager(AppConfig cfg)
        {
            Config = cfg;
            Config.RunnerDir = Runners.Detect(Config.RunnerDir);
            Config.TitleId = DetectTitleId(Config.RunnerDir, Config.TitleId);
            Config.DisplayMode = NormalizeDisplayMode(Config.DisplayMode);
        }

        public string RunnerDir { get { return Config.RunnerDir; } }
        public string DataDir { get { return Path.Combine(RunnerDir, "data"); } }
        public string ProfilesDir { get { return Path.Combine(RunnerDir, "profiles"); } }
        public string TitleId { get { return Config.TitleId; } }

        public bool IsReady
        {
            get { return Runners.IsRunner(RunnerDir); }
        }

        public static bool IsTitleId(string name)
        {
            if (name == null || name.Length != 8) return false;
            foreach (char c in name)
            {
                bool ok = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');
                if (!ok) return false;
            }
            return true;
        }

        public static string DetectTitleId(string runner, string configured)
        {
            // Search the disk first: the configured value defaults to 7952987A, so trusting
            // it first would make profiles of any other title invisible on a fresh install.
            // After a runner major upgrade ("key" change) several title folders can
            // coexist for a while (old profile folders + the new data skeleton), so the
            // winner is elected deterministically instead of depending on enumeration
            // order: the title used by the most locations (data junction + each profile)
            // wins; ties prefer the configured value, then the data folder's title,
            // then the lowest name. Profile folders still under an old title resolve
            // through ResolveTitleDir's fallback, and AdoptTitleId renames them in
            // place when a new title is confirmed, so no saves are ever stranded.
            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string dataHit = "";
            try
            {
                dataHit = AddTitleCandidates(Path.Combine(runner, "data"), counts);
                string profiles = Path.Combine(runner, "profiles");
                if (Directory.Exists(profiles))
                {
                    foreach (string p in Directory.GetDirectories(profiles))
                        AddTitleCandidates(p, counts);
                }
            }
            catch { }

            if (counts.Count == 0)
            {
                if (IsTitleId(configured)) return configured.ToUpperInvariant();
                return "7952987A";
            }

            int best = 0;
            foreach (KeyValuePair<string, int> e in counts)
                if (e.Value > best) best = e.Value;

            string configuredUp = IsTitleId(configured) ? configured.ToUpperInvariant() : "";
            int configuredVotes;
            if (configuredUp.Length > 0 && counts.TryGetValue(configuredUp, out configuredVotes) &&
                configuredVotes == best) return configuredUp;
            int dataVotes;
            if (dataHit.Length > 0 && counts.TryGetValue(dataHit, out dataVotes) && dataVotes == best)
                return dataHit;

            string pick = null;
            foreach (KeyValuePair<string, int> e in counts)
            {
                if (e.Value != best) continue;
                if (pick == null || string.Compare(e.Key, pick, StringComparison.OrdinalIgnoreCase) < 0)
                    pick = e.Key;
            }
            return pick;
        }

        /// <summary>Counts the distinct title folders directly inside one location; returns the first.</summary>
        private static string AddTitleCandidates(string dir, Dictionary<string, int> counts)
        {
            string first = "";
            try
            {
                if (!Directory.Exists(dir)) return first;
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string n = Path.GetFileName(sub);
                    if (!IsTitleId(n)) continue;
                    if (!Directory.Exists(Path.Combine(sub, "saves")) &&
                        !Directory.Exists(Path.Combine(sub, "storage"))) continue;
                    string up = n.ToUpperInvariant();
                    int votes;
                    counts[up] = counts.TryGetValue(up, out votes) ? votes + 1 : 1;
                    if (first.Length == 0) first = up;
                }
            }
            catch { }
            return first;
        }

        /// <summary>
        /// Adopts a newly confirmed title id (for example revealed by a runner major
        /// update): every profile's old title folder is renamed in place to the new
        /// name — a pure folder rename, all files (saves, storage, settings.ini)
        /// carried over untouched — and the configured title switches. Profiles that
        /// already have a folder under the new name, and linked (junction) title
        /// folders, are left exactly as they are. Backups need no migration: they are
        /// keyed by profile name and store title-relative saves/storage folders.
        /// Returns how many profile folders were renamed.
        /// </summary>
        public int AdoptTitleId(string newTitleId)
        {
            if (!IsTitleId(newTitleId)) return 0;
            string target = newTitleId.ToUpperInvariant();
            string current = TitleId;
            if (string.Equals(current, target, StringComparison.OrdinalIgnoreCase)) return 0;

            int migrated = 0;
            try
            {
                string profiles = ProfilesDir;
                if (Directory.Exists(profiles))
                {
                    foreach (string p in Directory.GetDirectories(profiles))
                    {
                        string oldDir = Path.Combine(p, current);
                        string newDir = Path.Combine(p, target);
                        if (!Directory.Exists(oldDir) || Directory.Exists(newDir)) continue;
                        if (Junction.IsJunction(oldDir)) continue; // never move a link
                        Directory.Move(oldDir, newDir);
                        migrated++;
                    }
                }
            }
            catch { }
            Config.TitleId = target;
            return migrated;
        }

        /// <summary>
        /// Finds the folder that actually holds saves/storage for a profile. A profile
        /// copied by hand can end up as Name\7952987A (correct), Name\data\7952987A, or
        /// Name\Name\7952987A. Returns the direct folder first, then a unique nested one.
        /// Never follows junctions while searching, so an external store cannot be adopted.
        /// </summary>
        public static string ResolveTitleDir(string profileDir, string titleId)
        {
            if (string.IsNullOrEmpty(profileDir) || !Directory.Exists(profileDir)) return null;

            string direct = Path.Combine(profileDir, titleId);
            if (HasSaveFolder(direct)) return direct;

            // Some people copy the contents of a title folder straight into the profile.
            if (HasSaveFolder(profileDir)) return profileDir;

            // data\<title> is what a whole runner\data folder copy looks like.
            string data = Path.Combine(profileDir, "data");
            if (!Junction.IsJunction(data))
            {
                string nested = Path.Combine(data, titleId);
                if (HasSaveFolder(nested)) return nested;
            }

            string[] children;
            try { children = Directory.GetDirectories(profileDir); }
            catch { return null; }

            // One wrapper level: <profile>\<something>\<title>.
            string only = null;
            int hits = 0;
            foreach (string child in children)
            {
                if (Junction.IsJunction(child)) continue;
                string nested = Path.Combine(child, titleId);
                if (HasSaveFolder(nested))
                {
                    only = nested;
                    hits++;
                }
            }
            if (hits == 1) return only;

            // A wrapper that itself contains saves/storage but is not named after the title.
            only = null;
            hits = 0;
            foreach (string child in children)
            {
                if (Junction.IsJunction(child)) continue;
                if (HasSaveFolder(child))
                {
                    only = child;
                    hits++;
                }
            }
            return hits == 1 ? only : null;
        }

        /// <summary>
        /// Makes a profile usable by the game by moving a nested title folder to
        /// <profiles>\<name>\<titleId>. The game always reads data\<titleId>\saves, so a
        /// nested copy must be promoted before it is linked. Existing direct folders are
        /// never overwritten or merged.
        /// </summary>
        public string NormalizeProfileLayout(string name)
        {
            string dir = Path.Combine(ProfilesDir, name);
            if (!Directory.Exists(dir)) return null;

            string direct = Path.Combine(dir, TitleId);
            if (Directory.Exists(direct)) return direct;

            string resolved = ResolveTitleDir(dir, TitleId);
            if (resolved == null) return null;
            if (PathsEqual(resolved, direct)) return direct;

            string parent = Path.GetDirectoryName(resolved);
            if (string.IsNullOrEmpty(parent) || !IsInside(dir, resolved))
                return null;

            if (string.Equals(Path.GetFileName(resolved), TitleId, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(resolved, direct);
            }
            else
            {
                Directory.CreateDirectory(direct);
                // Move the whole wrapper contents (saves, storage, settings.ini, temp, logs):
                // nothing the profile owned is orphaned behind in the wrapper folder.
                foreach (string entry in Directory.GetFileSystemEntries(resolved))
                {
                    if (PathsEqual(entry, direct)) continue;
                    MoveIfExists(entry, Path.Combine(direct, Path.GetFileName(entry)));
                }
            }

            RemoveEmptyParents(parent, dir);
            return direct;
        }

        private static void MoveIfExists(string source, string dest)
        {
            if (!Directory.Exists(source) && !File.Exists(source)) return;
            if (Directory.Exists(dest) || File.Exists(dest)) return;
            if (Directory.Exists(source)) Directory.Move(source, dest);
            else File.Move(source, dest);
        }

        private static void RemoveEmptyParents(string start, string stop)
        {
            string current = start;
            while (!string.IsNullOrEmpty(current) && !PathsEqual(current, stop) && IsInside(stop, current))
            {
                try
                {
                    if (Directory.GetFileSystemEntries(current).Length != 0) return;
                    Directory.Delete(current, false);
                }
                catch { return; }
                current = Path.GetDirectoryName(current);
            }
        }

        private static bool IsInside(string root, string path)
        {
            try
            {
                string r = Path.GetFullPath(root).TrimEnd('\\') + "\\";
                string p = Path.GetFullPath(path).TrimEnd('\\') + "\\";
                return p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static bool PathsEqual(string a, string b)
        {
            return string.Equals((a ?? "").TrimEnd('\\'), (b ?? "").TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Refreshes one profile on demand (used before activating or launching).</summary>
        public ProfileInfo GetProfile(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string profilesDir = ProfilesDir;
            if (!Directory.Exists(profilesDir)) return null;

            string foundDir = null;
            string exact = Path.Combine(profilesDir, name);
            if (Directory.Exists(exact)) foundDir = exact;
            else
            {
                try
                {
                    foreach (string d in Directory.GetDirectories(profilesDir))
                    {
                        if (string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase))
                        {
                            foundDir = d;
                            break;
                        }
                    }
                }
                catch { return null; }
            }
            if (foundDir == null) return null;
            if (Path.GetFileName(foundDir).StartsWith("_deleted_", StringComparison.OrdinalIgnoreCase)) return null;

            ProfileInfo pi = BuildProfileInfo(foundDir, ActiveProfile());

            // Shared marking needs the other profiles' resolved paths (but not their file scans).
            if (pi.TitleDir != null)
            {
                string myTitle = ResolvedOrNull(pi.TitleDir);
                string mySaves = ResolvedOrNull(Path.Combine(pi.TitleDir, "saves"));
                string myStorage = ResolvedOrNull(Path.Combine(pi.TitleDir, "storage"));
                if (myTitle != null || mySaves != null || myStorage != null)
                {
                    try
                    {
                        foreach (string d in Directory.GetDirectories(profilesDir))
                        {
                            if (string.Equals(d.TrimEnd('\\'), foundDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                            string otherName = Path.GetFileName(d);
                            if (otherName.StartsWith("_deleted_", StringComparison.OrdinalIgnoreCase)) continue;
                            string otherTitle = ResolveTitleDir(d, TitleId);
                            if (otherTitle == null) continue;
                            if (!SamePath(myTitle, ResolvedOrNull(otherTitle)) &&
                                !SamePath(mySaves, ResolvedOrNull(Path.Combine(otherTitle, "saves"))) &&
                                !SamePath(myStorage, ResolvedOrNull(Path.Combine(otherTitle, "storage")))) continue;
                            pi.SharedWith = otherName;
                            break;
                        }
                    }
                    catch { }
                }
            }
            return pi;
        }
        /// <summary>
        /// One profile's info, including the recursive newest-save scans.
        /// GetProfile builds only the requested profile instead of scanning every folder.
        /// </summary>
        private ProfileInfo BuildProfileInfo(string d, string active)
        {
            string name = Path.GetFileName(d);

            ProfileInfo pi = new ProfileInfo();
            pi.Name = name;
            pi.Dir = d;
            string title = ResolveTitleDir(d, TitleId);
            pi.TitleDir = title;
            pi.HasTitle = title != null;

            if (title != null)
            {
                string saves = Path.Combine(title, "saves");
                string storage = Path.Combine(title, "storage");
                pi.SavesBroken = FileUtil.IsBrokenLink(saves);
                pi.StorageBroken = FileUtil.IsBrokenLink(storage);
                pi.HasSaves = Directory.Exists(saves) && !pi.SavesBroken;
                pi.HasStorage = Directory.Exists(storage) && !pi.StorageBroken;
                pi.SavesHaveFiles = pi.HasSaves && FileUtil.ContainsFile(saves);
                pi.StorageHaveFiles = pi.HasStorage && FileUtil.ContainsFile(storage);

                // Show the newest real saves, not just the folder time. This makes it
                // obvious when a session closed without writing story progress: a tiny
                // Player write moves, but the SARC story save stays on the old date.
                if (pi.SavesHaveFiles)
                {
                    // One walk for all three newest-save views (any / story / player).
                    FileUtil.NewestFiles newest = FileUtil.ScanNewestFiles(saves,
                        new Func<string, bool>[] { null, IsStorySaveFile, IsPlayerSaveFile });
                    if (newest.Found[0])
                    {
                        pi.NewestSaveTime = newest.Times[0];
                        DescribeSavePath(saves, newest.Paths[0], out pi.NewestSaveName, out pi.NewestSaveVersion);
                    }
                    if (newest.Found[1])
                    {
                        pi.NewestStoryTime = newest.Times[1];
                        DescribeSavePath(saves, newest.Paths[1], out pi.NewestStoryName, out pi.NewestStoryVersion);
                    }
                    if (newest.Found[2])
                    {
                        pi.NewestPlayerTime = newest.Times[2];
                        DescribeSavePath(saves, newest.Paths[2], out pi.NewestPlayerName, out pi.NewestPlayerVersion);
                    }
                }

                // A profile made by another profile tool is often a shell of junctions.
                // It is not a private copy: the game and that tool write to the same files.
                pi.TitleLinked = Junction.IsJunction(title);
                pi.SavesLinked = Junction.IsJunction(saves);
                pi.StorageLinked = Junction.IsJunction(storage);
                pi.LinkedTarget = FileUtil.LinkTarget(saves);
                if (string.IsNullOrEmpty(pi.LinkedTarget)) pi.LinkedTarget = FileUtil.LinkTarget(storage);
                if (string.IsNullOrEmpty(pi.LinkedTarget)) pi.LinkedTarget = FileUtil.LinkTarget(title);
                if (pi.LinkedTarget == null) pi.LinkedTarget = "";
            }

            pi.IsActive = string.Equals(name, active, StringComparison.OrdinalIgnoreCase);
            pi.IsBackup = name.StartsWith("_");
            try
            {
                pi.Modified = pi.HasTitle ? Directory.GetLastWriteTime(title) : Directory.GetLastWriteTime(d);
            }
            catch { }
            return pi;
        }

        private static bool SamePath(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
                   string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Finds an existing profile that resolves to the same save folder as this source.
        /// Another profile tool can expose the same data under several player names; importing one
        /// of those aliases would silently create a duplicate of an existing profile.
        /// </summary>
        public string FindProfileSharingTitle(string titleDir)
        {
            if (string.IsNullOrEmpty(titleDir)) return null;
            string srcSaves = FileUtil.ResolveFinal(Path.Combine(titleDir, "saves"));
            string srcStorage = FileUtil.ResolveFinal(Path.Combine(titleDir, "storage"));
            if (srcSaves == null && srcStorage == null) return null;

            foreach (ProfileInfo pi in ListProfiles())
            {
                if (string.IsNullOrEmpty(pi.TitleDir)) continue;
                string saves = FileUtil.ResolveFinal(Path.Combine(pi.TitleDir, "saves"));
                string storage = FileUtil.ResolveFinal(Path.Combine(pi.TitleDir, "storage"));
                if (SamePath(srcSaves, saves) || SamePath(srcStorage, storage)) return pi.Name;
            }
            return null;
        }

        public static string NormalizeDisplayMode(string mode)
        {
            string m = (mode ?? "").Trim().ToLowerInvariant();
            // The runner treats every non-windowed mode as the same borderless result, so
            // the old "borderless" choice is folded into fullscreen for clarity.
            if (m == "borderless" || m == "exclusive") return "fullscreen";
            if (m == "fullscreen" || m == "windowed") return m;
            return "windowed";
        }

        public static string NormalizeFrameGen(string mode)
        {
            string m = (mode ?? "").Trim().ToLowerInvariant();
            if (m == "2x" || m == "x2" || m == "2") return "2x";
            if (m == "3x" || m == "x3" || m == "3") return "3x";
            if (m == "4x" || m == "x4" || m == "4") return "4x";
            return "off";
        }

        public static int FrameGenIndex(string mode)
        {
            string m = NormalizeFrameGen(mode);
            if (m == "2x") return 1;
            if (m == "3x") return 2;
            if (m == "4x") return 3;
            return 0;
        }

        public static string FrameGenFromIndex(int index)
        {
            if (index == 1) return "2x";
            if (index == 2) return "3x";
            if (index == 3) return "4x";
            return "off";
        }

        public static string NormalizeFrameRateCap(string value)
        {
            string v = (value ?? "").Trim().ToLowerInvariant();
            if (v == "default" || v == "options" || v == "options.ini" || v.Length == 0) return "default";
            int n;
            if (int.TryParse(v, out n))
            {
                switch (n)
                {
                    case 30:
                    case 40:
                    case 60:
                    case 72:
                    case 90:
                    case 120:
                    case 144:
                    case 165:
                    case 240:
                        return n.ToString();
                }
            }
            return "default";
        }

        /// <summary>Where isolated save snapshots are written. Never inside the runner folder.</summary>
        public string BackupRoot
        {
            get { return SaveBackups.ResolveRoot(Config.BackupDir, RunnerDir); }
        }

        /// <summary>Legacy setting: backups are rolling now (one "latest" per profile), so the
        /// old keep-count no longer applies. Kept for settings-file compatibility.</summary>
        public static int NormalizeBackupKeep(int value)
        {
            return 1;
        }

        /// <summary>Queues cloud + external-drive sync of one refreshed snapshot (best effort,
        /// background; the external sync is a no-op unless a mirror is set up and connected).</summary>
        private void EnqueueBackupSyncs(BackupInfo info)
        {
            if (info == null) return;
            EnqueueOneSync(info);
            // Promotion rotates the displaced latest into "previous": that generation changed
            // too, so queue it alongside in the same mode (the external mirror reconciles the
            // whole store either way). Quarantine is never enqueued here.
            if (info.IsLatest)
            {
                try
                {
                    BackupInfo previous = SaveBackups.Slot(BackupRoot, info.Profile, SaveBackups.PreviousName);
                    if (previous != null && !string.Equals(previous.Dir, info.Dir, StringComparison.OrdinalIgnoreCase))
                        EnqueueOneSync(previous);
                }
                catch { }
            }
            CloudSync.EnqueueExternalSync(Config, BackupRoot);
        }

        private void EnqueueOneSync(BackupInfo info)
        {
            if (info == null || info.IsQuarantine) return;
            if (Config.CloudEnabled && CloudSync.IsSignedIn(Config))
                CloudSync.EnqueueUpload(Config, info);
            else if (Config.CloudEnabled && !string.IsNullOrEmpty(Config.CloudDrivePath))
                CloudSync.EnqueueLocalMirror(Config, info);
        }

        /// <summary>
        /// Human-readable reason the current saves look damaged versus the last good
        /// snapshot, or "" when the change looks like normal play. A deliberate restore of
        /// "previous"/"before-restore" counts as trusted: its content matching a retained
        /// good snapshot is never treated as damage.
        /// </summary>
        private string SuspectReasonFor(ProfileInfo pi, BackupInfo baseline, string stamp)
        {
            try
            {
                if (pi == null || baseline == null || string.IsNullOrEmpty(baseline.Dir) ||
                    string.IsNullOrEmpty(pi.TitleDir)) return "";
                try
                {
                    foreach (string slot in new string[] { SaveBackups.PreviousName, SaveBackups.BeforeRestoreName })
                    {
                        BackupInfo retained = SaveBackups.Slot(BackupRoot, pi.Name, slot);
                        if (retained != null && stamp.Length > 0 &&
                            string.Equals(retained.Stamp, stamp, StringComparison.Ordinal))
                            return "";
                    }
                }
                catch { }
                return SaveBackups.SuspiciousSaveChange(baseline.Dir, pi.TitleDir);
            }
            catch { return ""; }
        }

        /// <summary>Why an automatic backup of this profile would be blocked right now, or "".</summary>
        public string SuspiciousSaveChange(string name)
        {
            ProfileInfo pi = GetProfile(name);
            if (pi == null || pi.TitleDir == null) return "";
            BackupInfo latest = SaveBackups.Latest(BackupRoot, name);
            string stamp = SaveBackups.Fingerprint(pi.TitleDir);
            return SuspectReasonFor(pi, latest, stamp);
        }

        /// <summary>
        /// Refreshes the profile's single rolling "latest" snapshot (outside the Runner
        /// folder) in place and syncs it to the cloud/external mirror. The snapshot is a
        /// private copy even when the profile is linked.
        /// </summary>
        public BackupInfo BackupProfile(string name, string kind, Action<string> progress)
        {
            return BackupProfile(name, kind, progress, false);
        }

        public BackupInfo BackupProfile(string name, string kind, Action<string> progress, bool afterExit)
        {
            if (!afterExit && ProcessUtil.GameIsRunning())
                throw new InvalidOperationException("Close the game before backing up its saves.");

            ProfileInfo pi = GetProfile(name);
            if (pi == null)
                throw new DirectoryNotFoundException("The profile was not found: " + name);
            if (pi.TitleDir == null || !Directory.Exists(pi.TitleDir))
                throw new DirectoryNotFoundException("The profile has no " + TitleId + " save folder.");
            if (pi.SavesBroken)
                throw new InvalidOperationException("The saves link is broken, so it cannot be backed up.");

            BackupInfo info = SaveBackups.Create(BackupRoot, name, pi.TitleDir, TitleId, kind, progress);
            SaveBackups.ApplyRetention(BackupRoot, name, NormalizeBackupKeep(Config.BackupKeep));
            EnqueueBackupSyncs(info);
            return info;
        }

        /// <summary>
        /// Creates a snapshot only when the save data changed since the newest one. Used before
        /// play, after play and before destructive actions so repeated calls do not pile up.
        /// </summary>
        public BackupAttempt AutoBackup(string name, string kind, Action<string> progress)
        {
            return AutoBackup(name, kind, progress, false);
        }

        public BackupAttempt AutoBackup(string name, string kind, Action<string> progress, bool afterExit)
        {
            BackupAttempt attempt = new BackupAttempt();
            if (!Config.BackupsEnabled)
            {
                attempt.Disabled = true;
                return attempt;
            }
            if (!afterExit && ProcessUtil.GameIsRunning())
                throw new InvalidOperationException("Close the game before backing up its saves.");

            ProfileInfo pi = GetProfile(name);
            if (pi == null || pi.TitleDir == null || !pi.SavesHaveFiles || pi.SavesBroken)
            {
                attempt.NoSave = true;
                return attempt;
            }

            string stamp = SaveBackups.Fingerprint(pi.TitleDir);
            BackupInfo latest = SaveBackups.Latest(BackupRoot, name);
            // Deleted-backup tombstone: the user deliberately deleted this exact save
            // content, so no automatic path (startup, idle, after game, before
            // switch/delete) may resurrect it. Changed saves (new fingerprint) and
            // manual backups are unaffected.
            // Exception — retained snapshot: when a complete local "latest" with this
            // exact stamp already exists, the content was KEPT, not resurrected (a
            // duplicate renamed onto a name whose earlier incarnation tombstoned the
            // identical content; a manually restored snapshot folder). The tombstone
            // is stale then: clear it so cloud/external syncs treat the retained
            // snapshot consistently instead of deleting/skipping its other copies.
            // A deliberately deleted backup has no local latest, so it stays deleted.
            if (SaveBackups.IsDeletedSuppressed(BackupRoot, name, stamp))
            {
                if (latest != null && latest.IsLatest && latest.Complete &&
                    latest.Stamp.Length > 0 && latest.Stamp == stamp)
                {
                    SaveBackups.ClearDeleted(BackupRoot, name);
                }
                else
                {
                    attempt.Skipped = true;
                    return attempt;
                }
            }
            // An unchanged save normally skips the copy — except when the stored
            // snapshot is still legacy format 1: refreshing it once upgrades years
            // of stored backups to the integrity-manifest format without waiting
            // for the next gameplay change.
            if (latest != null && latest.Complete && latest.Stamp.Length > 0 && latest.Stamp == stamp &&
                latest.FormatVersion >= SaveBackups.CurrentFormat)
            {
                // Startup self-heal: re-queue the cloud/external sync once per launch
                // so a snapshot whose upload was ever lost (an older build silently
                // dropped queued uploads; app closed mid-upload) still reaches every
                // store with no manual buttons. The upload stamp-checks first, so an
                // already-synced snapshot costs one metadata read.
                if (string.Equals(kind, "startup", StringComparison.OrdinalIgnoreCase))
                    EnqueueBackupSyncs(latest);
                attempt.Skipped = true;
                return attempt;
            }

            // Damage gate: every automatic path funnels through here (startup, after-game,
            // before switch/delete, runner update via SnapshotAllProfiles). A candidate that
            // looks like partial save loss versus the last good snapshot is quarantined
            // locally instead of replacing it — latest/previous and both mirrors stay
            // untouched, and nothing syncs. The exact rejected content is remembered by its
            // quarantine stamp so repeated triggers do not re-capture it.
            string suspect = SuspectReasonFor(pi, latest, stamp);
            if (suspect.Length > 0)
            {
                attempt.Blocked = true;
                attempt.Skipped = true;
                attempt.BlockReason = suspect;
                BackupInfo quarantined = null;
                try { quarantined = SaveBackups.Slot(BackupRoot, name, SaveBackups.QuarantineName); }
                catch { }
                if (quarantined == null || !string.Equals(quarantined.Stamp, stamp, StringComparison.Ordinal))
                {
                    quarantined = SaveBackups.CreateNamed(BackupRoot, name, pi.TitleDir,
                        TitleId, kind, progress, SaveBackups.QuarantineName);
                }
                attempt.Quarantined = quarantined;
                return attempt;
            }

            attempt.Backup = BackupProfile(name, kind, progress, afterExit);
            return attempt;
        }

        /// <summary>True when an automatic backup would copy something.</summary>
        public bool NeedsBackup(string name)
        {
            if (!Config.BackupsEnabled) return false;
            ProfileInfo pi = GetProfile(name);
            if (pi == null || pi.TitleDir == null || !pi.SavesHaveFiles || pi.SavesBroken) return false;
            string stamp = SaveBackups.Fingerprint(pi.TitleDir);
            if (SaveBackups.IsDeletedSuppressed(BackupRoot, name, stamp)) return false;
            BackupInfo latest = SaveBackups.Latest(BackupRoot, name);
            if (latest == null || latest.Stamp.Length == 0) return true;
            if (latest.FormatVersion < SaveBackups.CurrentFormat) return true; // upgrade pass
            if (string.Equals(latest.Stamp, stamp, StringComparison.Ordinal)) return false;
            // A suspicious candidate already quarantined under this exact stamp needs
            // a user decision, not another automatic pass — but only while it still
            // looks suspicious. If the evidence is gone (e.g. a heuristic fix reclassifies
            // the state), the block self-heals: the backup proceeds and promotion clears
            // the stale quarantine.
            BackupInfo quarantined = SaveBackups.Slot(BackupRoot, name, SaveBackups.QuarantineName);
            if (quarantined != null && string.Equals(quarantined.Stamp, stamp, StringComparison.Ordinal) &&
                SuspectReasonFor(pi, latest, stamp).Length > 0)
                return false;
            return true;
        }

        /// <summary>
        /// Pre-upgrade protection: makes sure every profile that has saves holds a
        /// current-format "latest" snapshot before the runner is swapped. Profiles
        /// whose backup was deliberately deleted (tombstone) stay deleted, and an
        /// unchanged current-format snapshot is left as is. Any failure throws, so
        /// the caller can cancel the runner update before a single runner file has
        /// changed. Returns a short summary for the status line.
        /// </summary>
        public string SnapshotAllProfiles(string kind, Action<string> progress)
        {
            int made = 0, upToDate = 0, skipped = 0;
            List<string> problems = new List<string>();
            foreach (ProfileInfo pi in ListProfiles())
            {
                if (pi == null || !pi.SavesHaveFiles || pi.SavesBroken) continue;
                try
                {
                    string stamp = SaveBackups.Fingerprint(pi.TitleDir);
                    if (!string.IsNullOrEmpty(stamp) &&
                        SaveBackups.IsDeletedSuppressed(BackupRoot, pi.Name, stamp))
                    {
                        skipped++;
                        continue;
                    }
                    BackupInfo latest = SaveBackups.Latest(BackupRoot, pi.Name);
                    if (latest != null && latest.Complete && latest.Stamp.Length > 0 &&
                        string.Equals(latest.Stamp, stamp, StringComparison.Ordinal) &&
                        latest.FormatVersion >= SaveBackups.CurrentFormat)
                    {
                        upToDate++;
                        continue;
                    }
                    // Same damage gate as the automatic paths: suspicious saves abort the
                    // runner update before anything changes (the good backups stay put).
                    string suspect = SuspectReasonFor(pi, latest, stamp);
                    if (suspect.Length > 0)
                    {
                        problems.Add("\"" + pi.Name + "\": the current saves look damaged compared " +
                            "with the last good backup (" + suspect + "). Restore the good backup, " +
                            "or back up manually if the change is intentional, then try again.");
                        continue;
                    }
                    if (progress != null)
                        progress("Backing up \"" + pi.Name + "\" before the runner update...");
                    BackupProfile(pi.Name, kind, progress);
                    made++;
                }
                catch (Exception ex)
                {
                    problems.Add("\"" + pi.Name + "\": " + ex.Message);
                }
            }
            if (problems.Count > 0)
            {
                throw new IOException(
                    "A profile could not be backed up, so the runner update was cancelled " +
                    "before anything changed:\n\n" + string.Join("\n", problems.ToArray()) +
                    "\n\nFix the backup problem (or close the game), then try the update again.");
            }
            return made + (made == 1 ? " profile backed up" : " profiles backed up") +
                   ", " + upToDate + " already up to date" +
                   (skipped > 0 ? ", " + skipped + " deliberately deleted (left deleted)" : "") + ".";
        }

        public List<BackupInfo> ListBackups(string name)
        {
            // Clean up pre-rolling profiles on first sight: newest legacy snapshot becomes
            // "latest", the rest are deleted — one snapshot per profile, immediately.
            SaveBackups.MigrateToRolling(BackupRoot, name);
            return SaveBackups.List(BackupRoot, name);
        }

        /// <summary>Existing profiles plus profile names that survive only as snapshots.</summary>
        public List<string> ListBackupProfiles()
        {
            List<string> names = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ProfileInfo pi in ListProfiles())
                if (seen.Add(pi.Name)) names.Add(pi.Name);
            foreach (string name in SaveBackups.Profiles(BackupRoot))
                if (seen.Add(name)) names.Add(name);
            return names;
        }

        public bool HasProfile(string name)
        {
            return !string.IsNullOrEmpty(name) && GetProfile(name) != null;
        }

        /// <summary>
        /// Restores a managed snapshot into the profile. A deleted profile is recreated from the
        /// snapshot. A safety snapshot of the current state is written first; linked profiles are
        /// refused so no external store is overwritten.
        /// </summary>
        public RestoreResult RestoreBackup(string name, BackupInfo backup, Action<string> progress)
        {
            if (ProcessUtil.GameIsRunning())
                throw new InvalidOperationException("Close the game before restoring a backup.");
            if (backup == null)
                throw new InvalidOperationException("Choose a backup to restore.");
            if (!SaveBackups.IsManagedSnapshot(BackupRoot, backup.Dir))
                throw new InvalidOperationException("That folder is not one of this profile's managed backups.");
            if (string.IsNullOrEmpty(Config.RunnerDir))
                throw new InvalidOperationException("Choose a valid Runner folder before restoring a backup.");
            // Integrity first, before any safety snapshot or profile change: a damaged
            // long-stored backup must fail loudly with everything untouched.
            string integrityError;
            if (!SaveBackups.VerifyIntegrity(backup.Dir, out integrityError))
                throw new InvalidDataException(
                    "This backup failed its integrity check: " + integrityError + ".\n\n" +
                    "Nothing was changed. The backup copy is damaged or incomplete - " +
                    "restore an older snapshot, or re-create this backup from the profile.");
            // A snapshot taken under a previous title id (runner major/"key" upgrade)
            // stays restorable: saves/storage are stored title-relative inside the
            // snapshot, so they land intact in the current title folder. Only the
            // profile identity must match (enforced below) — never refuse by title.
            bool titleMigrated = !string.IsNullOrEmpty(backup.TitleId) &&
                !string.Equals(backup.TitleId, TitleId, StringComparison.OrdinalIgnoreCase);
            if (titleMigrated && progress != null)
                progress("Note: this backup was taken under title \"" + backup.TitleId +
                         "\"; restoring into the current title \"" + TitleId +
                         "\". The save content is unchanged by the title rename.");

            string owner = string.IsNullOrEmpty(backup.Profile)
                ? Path.GetFileName(Path.GetDirectoryName(backup.Dir.TrimEnd('\\')))
                : backup.Profile;
            if (!string.IsNullOrEmpty(owner) &&
                !string.Equals(owner, name, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(SaveBackups.SafeName(owner), SaveBackups.SafeName(name),
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "That backup belongs to profile \"" + owner + "\", not \"" + name + "\".");

            ProfileInfo pi = GetProfile(name);
            if (pi == null)
            {
                string error;
                if (!IsValidProfileName(name, out error))
                    throw new InvalidOperationException(
                        "The deleted profile \"" + name + "\" cannot be recreated. " + error);
                CreateProfile(name);
                pi = GetProfile(name);
            }
            if (pi == null)
                throw new DirectoryNotFoundException("The profile was not found: " + name);
            if (pi.IsShared)
                throw new InvalidOperationException(
                    "This profile shares its saves/storage with \"" + pi.SharedWith + "\". " +
                    "Restoring would overwrite the shared folder both names use. " +
                    "Delete the alias name you don't need, or import the save folder into a new " +
                    "profile (an import always makes a private copy), then restore there.");
            if (pi.IsLinked || (pi.TitleDir != null && Junction.IsJunction(pi.TitleDir)) ||
                (pi.TitleDir != null && (Junction.IsJunction(Path.Combine(pi.TitleDir, "saves")) ||
                                         Junction.IsJunction(Path.Combine(pi.TitleDir, "storage")))))
                throw new InvalidOperationException(
                    "This profile is linked to another folder, so restoring into it would change " +
                    "that folder too. Delete this profile and import the folder again (an import " +
                    "always makes a private copy), then restore.");
            if (pi.TitleDir == null)
                throw new DirectoryNotFoundException("The profile has no " + TitleId + " save folder.");

            // Never replace the current save without a restore point for it. The safety copy
            // is the single rolling "before-restore" snapshot — except when the snapshot
            // being restored IS that safety copy (undoing the last restore), where the state
            // being undone goes into "latest" instead, so nothing overwrites the source.
            // When the current saves already match the snapshot, no safety copy is needed.
            if (pi.SaveReady)
            {
                try
                {
                    string currentStamp = SaveBackups.Fingerprint(pi.TitleDir);
                    bool sameAsBackup = !string.IsNullOrEmpty(backup.Stamp) &&
                        string.Equals(backup.Stamp, currentStamp, StringComparison.Ordinal);
                    if (!sameAsBackup)
                    {
                        BackupInfo safety;
                        if (backup.IsBeforeRestore)
                        {
                            safety = SaveBackups.Create(BackupRoot, name, pi.TitleDir, TitleId,
                                "before restore", progress);
                        }
                        else
                        {
                            safety = SaveBackups.CreateNamed(BackupRoot, name, pi.TitleDir, TitleId,
                                "before restore", progress, SaveBackups.BeforeRestoreName);
                        }
                        EnqueueBackupSyncs(safety);
                    }
                }
                catch (Exception ex)
                {
                    throw new IOException(
                        "The current save could not be backed up, so the restore was cancelled.\n\n" +
                        ex.Message, ex);
                }
            }

            RestoreResult result = SaveBackups.Restore(backup, pi.TitleDir, progress);
            result.TitleMigrated = titleMigrated;
            result.FromTitleId = titleMigrated ? backup.TitleId : "";
            SaveBackups.ApplyRetention(BackupRoot, name, NormalizeBackupKeep(Config.BackupKeep));
            // A successful restore resolves any quarantine block for this profile: the
            // restored content is a retained good snapshot by definition.
            SaveBackups.ClearQuarantine(BackupRoot, name);
            return result;
        }

        /// <summary>Snapshots held only in the cloud (Drive-folder mirror or OAuth Drive), newest first.</summary>
        public List<BackupInfo> ListCloudBackups()
        {
            try { return CloudSync.ListCloudBackups(Config, BackupRoot); }
            catch { return new List<BackupInfo>(); }
        }

        /// <summary>
        /// Restores a cloud-only snapshot: it is first imported into the local managed
        /// backup root (downloaded/copied and verified), then restored through exactly
        /// the same guarded path as a local snapshot — safety snapshot first, linked and
        /// shared profiles refused, settings.ini never overwritten on existing profiles.
        /// </summary>
        public RestoreResult RestoreFromCloud(string name, BackupInfo cloud, Action<string> progress)
        {
            if (ProcessUtil.GameIsRunning())
                throw new InvalidOperationException("Close the game before restoring a backup.");
            if (cloud == null)
                throw new InvalidOperationException("Choose a cloud backup to restore.");
            if (string.IsNullOrEmpty(Config.RunnerDir))
                throw new InvalidOperationException("Choose a valid Runner folder before restoring a backup.");
            // Title-id note/refusal intentionally omitted here: RestoreBackup applies
            // the same cross-title migration path (and integrity gate) after import.

            string owner = !string.IsNullOrEmpty(cloud.Profile) ? cloud.Profile
                : (!string.IsNullOrEmpty(cloud.CloudDir)
                    ? Path.GetFileName(Path.GetDirectoryName(cloud.CloudDir.TrimEnd('\\'))) : "");
            if (!string.IsNullOrEmpty(owner) &&
                !string.Equals(owner, name, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(SaveBackups.SafeName(owner), SaveBackups.SafeName(name),
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "That cloud backup belongs to profile \"" + owner + "\", not \"" + name + "\".");

            BackupInfo local = CloudSync.ImportCloudSnapshot(Config, BackupRoot, cloud, progress);
            return RestoreBackup(name, local, progress);
        }

        /// <summary>
        /// Fingerprint to tombstone when a backup is deleted: the profile's current
        /// save fingerprint when the profile still exists (that is the content auto
        /// paths would recreate), otherwise the deleted snapshot's own stamp.
        /// </summary>
        private string DeletionSuppressStamp(BackupInfo backup, string owner)
        {
            try
            {
                ProfileInfo pi = !string.IsNullOrEmpty(owner) ? GetProfile(owner) : null;
                if (pi != null && pi.TitleDir != null && pi.SavesHaveFiles)
                {
                    string fp = SaveBackups.Fingerprint(pi.TitleDir);
                    if (!string.IsNullOrEmpty(fp)) return fp;
                }
            }
            catch { }
            return backup != null ? (backup.Stamp ?? "") : "";
        }

        private void RecordDeletedBackup(BackupInfo backup, string owner)
        {
            if (backup == null || string.IsNullOrEmpty(owner) || !backup.IsLatest) return;
            SaveBackups.RecordDeleted(BackupRoot, owner, DeletionSuppressStamp(backup, owner));
        }

        /// <summary>Owner profile name for a backup row (metadata name, else folder).</summary>
        private static string BackupOwner(BackupInfo backup)
        {
            if (backup == null) return null;
            if (!string.IsNullOrEmpty(backup.Profile)) return backup.Profile;
            string parent = Path.GetDirectoryName((backup.Dir ?? "").TrimEnd('\\'));
            return parent == null ? null : Path.GetFileName(parent);
        }

        /// <summary>True when a cloud listing entry is the same snapshot as the given
        /// local/cloud backup (same rolling slot: fingerprint, else folder name).</summary>
        private static bool CloudSnapshotMatches(BackupInfo cloud, BackupInfo other)
        {
            if (cloud == null || other == null) return false;
            if (!string.IsNullOrEmpty(other.Stamp) && !string.IsNullOrEmpty(cloud.Stamp) &&
                string.Equals(cloud.Stamp, other.Stamp, StringComparison.Ordinal)) return true;
            string fc = Path.GetFileName((cloud.Dir ?? "").TrimEnd('\\'));
            string fo = Path.GetFileName((other.Dir ?? "").TrimEnd('\\'));
            return fo.Length > 0 && string.Equals(fc, fo, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// True when the profile still has any backup copy anywhere (local store or
        /// cloud listing, best effort). The given local folder / cloud snapshot are
        /// treated as already gone — used both for the active-profile refusal before
        /// a permanent delete and for the profile removal after it.
        /// </summary>
        private bool HasRemainingBackups(string owner, string excludeLocalDir, BackupInfo excludeCloud)
        {
            try
            {
                foreach (BackupInfo b in ListBackups(owner))
                {
                    // A quarantined candidate is damaged-state evidence, not a good
                    // backup keeping the profile alive.
                    if (b.IsQuarantine) continue;
                    if (excludeLocalDir != null &&
                        string.Equals(b.Dir, excludeLocalDir, StringComparison.OrdinalIgnoreCase)) continue;
                    return true;
                }
            }
            catch { return true; } // unknown state: keep the profile
            try
            {
                foreach (BackupInfo c in CloudSync.ListCloudBackups(Config, BackupRoot))
                {
                    if (!string.Equals(c.Profile, owner, StringComparison.OrdinalIgnoreCase)) continue;
                    if (excludeCloud != null && CloudSnapshotMatches(c, excludeCloud)) continue;
                    return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>Refuses a permanent delete that would remove the ACTIVE profile
        /// (its last backup is going away): switch profiles first, like DeleteProfile.</summary>
        private void RefuseIfPermanentDeleteRemovesActive(string owner, string excludeLocalDir, BackupInfo excludeCloud)
        {
            if (string.IsNullOrEmpty(owner)) return;
            if (!Directory.Exists(Path.Combine(ProfilesDir, owner))) return;
            if (!string.Equals(ActiveProfile(), owner, StringComparison.OrdinalIgnoreCase)) return;
            if (HasRemainingBackups(owner, excludeLocalDir, excludeCloud)) return;
            throw new InvalidOperationException(
                "Switch to another profile before permanently deleting this backup. " +
                "It is \"" + owner + "\"'s last backup, so deleting it would also remove the profile itself.");
        }

        /// <summary>
        /// Permanent (passcode) backup deletion is final for the profile too: once
        /// its last backup copy anywhere is gone, the profile folder is removed as
        /// well, so it leaves both the Backups list and the Profiles tab — there is
        /// no way back. (Deleting a profile from the Profiles tab stays temporary:
        /// its backups survive and it can be restored.) Best effort: an active
        /// profile is refused up front by RefuseIfPermanentDeleteRemovesActive.
        /// </summary>
        private void RemoveProfileIfNoBackupsLeft(string owner, string excludeLocalDir, BackupInfo excludeCloud)
        {
            if (string.IsNullOrEmpty(owner)) return;
            try
            {
                if (!Directory.Exists(Path.Combine(ProfilesDir, owner))) return;
                if (string.Equals(ActiveProfile(), owner, StringComparison.OrdinalIgnoreCase)) return;
                if (HasRemainingBackups(owner, excludeLocalDir, excludeCloud)) return;
                DeleteProfile(owner);
            }
            catch { }
        }

        /// <summary>
        /// Permanently removes one snapshot everywhere it exists: its Google Drive copy
        /// (when there is one) and its local managed copy. The cloud copy goes first, so
        /// if Drive cannot be reached the local copy is left intact for a retry. A
        /// cloud-only snapshot deletes just the cloud copy.
        /// </summary>
        public void DeleteBackup(BackupInfo backup)
        {
            if (backup == null) return;
            if (ProcessUtil.GameIsRunning())
                throw new InvalidOperationException("Close the game before deleting a backup.");

            // Permanent delete is final for the profile too when this is its last
            // backup — refuse up front (nothing deleted yet) if it is active.
            RefuseIfPermanentDeleteRemovesActive(BackupOwner(backup),
                backup.CloudOnly ? null : backup.Dir, backup);

            if (backup.CloudOnly)
            {
                if (CloudSync.DeleteCloudSnapshot(Config, backup) == 0 &&
                    !SaveBackups.IsManagedSnapshot(BackupRoot, backup.Dir))
                    throw new InvalidOperationException(
                        "That cloud backup could not be found in Google Drive. Nothing was deleted.");
                CloudSync.DeleteExternalSnapshot(Config, backup);
                RecordDeletedBackup(backup, BackupOwner(backup));
                RemoveProfileIfNoBackupsLeft(BackupOwner(backup), null, backup);
                return;
            }

            if (!SaveBackups.IsManagedSnapshot(BackupRoot, backup.Dir))
                throw new InvalidOperationException(
                    "Refusing to delete a folder that is not a managed save backup.");
            try
            {
                CloudSync.DeleteCloudSnapshot(Config, backup);
            }
            catch (CloudException ex)
            {
                throw new InvalidOperationException(
                    "The local copy was NOT deleted because its Google Drive copy could not be deleted:\n\n" +
                    ex.Message, ex);
            }
            // External-drive copy goes too (best effort: if the drive is away or
            // read-only, the next mirror sync reconciles it away by name).
            CloudSync.DeleteExternalSnapshot(Config, backup);
            FileUtil.DeleteTreeSafe(backup.Dir);
            string owner = BackupOwner(backup);
            if (!string.IsNullOrEmpty(owner)) SaveBackups.PruneEmptyProfileFolder(BackupRoot, owner);
            RecordDeletedBackup(backup, owner);
            // Last backup gone for good: the profile itself goes too.
            RemoveProfileIfNoBackupsLeft(owner, backup.Dir, backup);
        }

        /// <summary>
        /// Permanently removes every backup of one profile — all local snapshots and all
        /// cloud copies — so the profile leaves no entry in the backup browser. Returns
        /// how many snapshot copies were removed. The profile itself is removed too:
        /// permanent means final, with no way back from either tab. (Deleting a profile
        /// from the Profiles tab is the temporary version and keeps its backups.)
        /// </summary>
        public int DeleteAllBackups(string name)
        {
            if (string.IsNullOrEmpty(name))
                throw new InvalidOperationException("Choose a profile whose backups to delete.");
            if (ProcessUtil.GameIsRunning())
                throw new InvalidOperationException("Close the game before deleting backups.");

            // Deleting every backup also removes the profile itself: refuse up
            // front (nothing deleted yet) while it is the active profile.
            if (Directory.Exists(Path.Combine(ProfilesDir, name)) &&
                string.Equals(ActiveProfile(), name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "Switch to another profile before permanently deleting its backups. " +
                    "Deleting all of \"" + name + "\"'s backups also removes the profile itself.");

            int removed = 0;
            foreach (BackupInfo local in ListBackups(name))
            {
                DeleteBackup(local); // includes that snapshot's cloud copy
                removed++;
            }
            removed += CloudSync.DeleteAllCloudSnapshots(Config, name);
            removed += CloudSync.DeleteAllExternalSnapshots(Config, name);
            SaveBackups.PruneEmptyProfileFolder(BackupRoot, name);
            // Delete-all is explicit for the profile as a whole: tombstone the current
            // save content so no automatic path recreates any of it. (DeleteBackup
            // above already records for "latest"; this also covers legacy-only sets.)
            SaveBackups.RecordDeleted(BackupRoot, name, DeletionSuppressStamp(null, name));
            // Nothing of this profile's backups exists anywhere now: the profile
            // itself goes too (final — unlike a Profiles-tab delete).
            RemoveProfileIfNoBackupsLeft(name, null, null);
            return removed;
        }

        /// <summary>Name of the profile the data junction currently points at, or null.</summary>
        public string ActiveProfile()
        {
            string data = DataDir;
            if (!Junction.IsJunction(data)) return null;
            string target = Junction.GetTarget(data);
            if (string.IsNullOrEmpty(target)) return null;
            if (!Path.IsPathRooted(target))
                target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(data), target));
            target = target.TrimEnd('\\');
            string profiles = ProfilesDir.TrimEnd('\\');
            if (string.Equals(Path.GetDirectoryName(target), profiles, StringComparison.OrdinalIgnoreCase))
                return Path.GetFileName(target);
            return null;
        }

        public List<ProfileInfo> ListProfiles()
        {
            List<ProfileInfo> list = new List<ProfileInfo>();
            string profiles = ProfilesDir;
            if (!Directory.Exists(profiles)) return list;
            string active = ActiveProfile();
            string[] dirs;
            try { dirs = Directory.GetDirectories(profiles); }
            catch { return list; }

            foreach (string d in dirs)
            {
                string name = Path.GetFileName(d);
                if (name.StartsWith(".")) continue;
                // Retired profiles are kept on disk but must not come back into the list,
                // otherwise each Delete press just renames them again.
                if (name.StartsWith("_deleted_", StringComparison.OrdinalIgnoreCase)) continue;

                list.Add(BuildProfileInfo(d, active));
            }

            MarkSharedProfiles(list);

            // Stable alphabetical order (internal "_" profiles last). The active
            // profile must NOT jump to the top on activation: a row that moves when
            // clicked looks like the list changed under the user's cursor. Position
            // in this list never depends on which profile is active.
            list.Sort(delegate(ProfileInfo a, ProfileInfo b)
            {
                if (a.IsBackup != b.IsBackup) return a.IsBackup ? 1 : -1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        /// <summary>
        /// Flags profile pairs whose saves or storage resolve (through junctions) to the
        /// same real folder. Identical *copies* in separate folders are fine and stay
        /// unflagged: only a shared target means the names are aliases of one save.
        /// </summary>
        private static void MarkSharedProfiles(List<ProfileInfo> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                ProfileInfo a = list[i];
                if (a == null || string.IsNullOrEmpty(a.TitleDir)) continue;
                string aTitle = ResolvedOrNull(a.TitleDir);
                string aSaves = ResolvedOrNull(Path.Combine(a.TitleDir, "saves"));
                string aStorage = ResolvedOrNull(Path.Combine(a.TitleDir, "storage"));
                if (aTitle == null && aSaves == null && aStorage == null) continue;

                for (int j = i + 1; j < list.Count; j++)
                {
                    ProfileInfo b = list[j];
                    if (b == null || string.IsNullOrEmpty(b.TitleDir)) continue;
                    string bTitle = ResolvedOrNull(b.TitleDir);
                    string bSaves = ResolvedOrNull(Path.Combine(b.TitleDir, "saves"));
                    string bStorage = ResolvedOrNull(Path.Combine(b.TitleDir, "storage"));
                    if (!SamePath(aTitle, bTitle) && !SamePath(aSaves, bSaves) &&
                        !SamePath(aStorage, bStorage)) continue;
                    if (string.IsNullOrEmpty(a.SharedWith)) a.SharedWith = b.Name;
                    if (string.IsNullOrEmpty(b.SharedWith)) b.SharedWith = a.Name;
                }
            }
        }

        private static string ResolvedOrNull(string path)
        {
            try { return FileUtil.ResolveFinal(path); }
            catch { return null; }
        }

        /// <summary>
        /// Splits a save file path into its container name and version folder. The save tree is
        /// saves\&lt;slot&gt;\&lt;guid&gt;\&lt;Container&gt;~&lt;hash&gt;\v&lt;n&gt;\&lt;file&gt;, so the folder
        /// before the "vNNN" segment is the container and the hash is dropped for display.
        /// </summary>
        private static void DescribeSavePath(string savesRoot, string filePath,
            out string container, out string version)
        {
            container = "";
            version = "";
            try
            {
                string root = Path.GetFullPath(savesRoot).TrimEnd('\\') + "\\";
                string full = Path.GetFullPath(filePath);
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    // A junction was followed to its real target, so the path no longer
                    // starts with the saves folder. Parse the container from the full path.
                    string[] all = full.Split('\\');
                    for (int i = 1; i < all.Length; i++)
                    {
                        if (!IsVersionSegment(all[i])) continue;
                        version = all[i];
                        container = StripSaveHash(all[i - 1]);
                        return;
                    }
                    return;
                }
                string rel = full.Substring(root.Length);
                string[] parts = rel.Split('\\');
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    if (!IsVersionSegment(parts[i])) continue;
                    version = parts[i];
                    if (i > 0) container = StripSaveHash(parts[i - 1]);
                    return;
                }
                // No version folder (a plain save file): fall back to the parent folder name.
                if (parts.Length >= 2) container = StripSaveHash(parts[parts.Length - 2]);
            }
            catch { }
        }

        private static bool IsVersionSegment(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length < 2) return false;
            if (name[0] != 'v' && name[0] != 'V') return false;
            for (int i = 1; i < name.Length; i++)
                if (name[i] < '0' || name[i] > '9') return false;
            return true;
        }

        private static string StripSaveHash(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            int tilde = name.IndexOf('~');
            return tilde > 0 ? name.Substring(0, tilde) : name;
        }

        private static bool IsStorySaveFile(string filePath)
        {
            string container;
            return SavePathContainer(filePath, out container) &&
                   container.StartsWith("SARC", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPlayerSaveFile(string filePath)
        {
            string container;
            return SavePathContainer(filePath, out container) &&
                   string.Equals(container, "Player", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Container segment before the first vNNN folder in any save file path.</summary>
        private static bool SavePathContainer(string filePath, out string container)
        {
            container = "";
            if (string.IsNullOrEmpty(filePath)) return false;
            try
            {
                string[] parts = filePath.Split('\\');
                for (int i = 1; i < parts.Length; i++)
                {
                    if (!IsVersionSegment(parts[i])) continue;
                    container = StripSaveHash(parts[i - 1]);
                    return container.Length > 0;
                }
            }
            catch { }
            return false;
        }

        public static bool IsValidProfileName(string name, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(name) || name.Trim().Length == 0)
            {
                error = "Enter a profile name.";
                return false;
            }
            name = name.Trim();
            if (name == "." || name == "..")
            {
                error = "That name is not allowed.";
                return false;
            }
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                error = "The name contains characters a folder cannot use.";
                return false;
            }
            if (name.EndsWith(".") || name.EndsWith(" "))
            {
                error = "A name cannot end with a dot or a space.";
                return false;
            }
            if (name.Length > 64)
            {
                error = "Keep the name under 64 characters.";
                return false;
            }
            // Names the app itself hides or purges (leading dot, legacy "_deleted_" prefix)
            // must never be creatable: the profile would vanish from the list instantly.
            if (name.StartsWith(".") ||
                name.StartsWith("_deleted_", StringComparison.OrdinalIgnoreCase))
            {
                error = "That name is reserved by the app. Use a different name.";
                return false;
            }
            // '%' would be expanded by cmd.exe when the data junction is created, silently
            // linking the game to some other folder (%TEMP% and friends).
            if (name.IndexOf('%') >= 0 || name.IndexOf('"') >= 0)
            {
                error = "The name contains '%' or a quote, which would break the profile link.";
                return false;
            }
            if (IsReservedDeviceName(name))
            {
                error = "\"" + name + "\" is a reserved Windows device name.";
                return false;
            }
            return true;
        }

        private static bool IsReservedDeviceName(string name)
        {
            string stem = name;
            int dot = stem.IndexOf('.');
            if (dot >= 0) stem = stem.Substring(0, dot);
            string u = stem.ToUpperInvariant();
            if (u == "CON" || u == "PRN" || u == "AUX" || u == "NUL") return true;
            if (u.Length == 4 && (u.StartsWith("COM") || u.StartsWith("LPT")) &&
                u[3] >= '1' && u[3] <= '9') return true;
            return false;
        }

        public string UniqueName(string baseName)
        {
            string n = (baseName ?? "").Trim();
            if (n.Length == 0) n = "Profile";
            string candidate = n;
            int i = 2;
            while (Directory.Exists(Path.Combine(ProfilesDir, candidate)) ||
                   File.Exists(Path.Combine(ProfilesDir, candidate)))
            {
                candidate = n + " (" + i + ")";
                i++;
            }
            return candidate;
        }

        public ProfileInfo CreateProfile(string name)
        {
            string dir = Path.Combine(ProfilesDir, name);
            if (Directory.Exists(dir))
                throw new IOException("A profile called \"" + name + "\" already exists.");
            string title = Path.Combine(dir, TitleId);
            Directory.CreateDirectory(Path.Combine(title, "saves"));
            Directory.CreateDirectory(Path.Combine(title, "storage"));

            ProfileInfo pi = new ProfileInfo();
            pi.Name = name;
            pi.Dir = dir;
            pi.TitleDir = title;
            pi.HasTitle = true;
            pi.HasSaves = true;
            pi.HasStorage = true;
            pi.Modified = DateTime.Now;
            return pi;
        }

        public long DuplicateProfile(string sourceName, string destName, Action<string> progress)
        {
            string sourceTitle = NormalizeProfileLayout(sourceName);
            if (sourceTitle == null || !HasSaveFolder(sourceTitle))
                throw new DirectoryNotFoundException("The selected profile has no " + TitleId + " save folder.");
            string destTitle = Path.Combine(ProfilesDir, destName, TitleId);
            if (Directory.Exists(Path.Combine(ProfilesDir, destName)))
                throw new IOException("A profile called \"" + destName + "\" already exists.");

            long bytes = 0;
            try
            {
                Directory.CreateDirectory(destTitle);
                // Complete title-folder copy (same scope as a snapshot): every entry
                // except the volatile temp cache, so the duplicate never lacks part
                // of the source profile's structure.
                foreach (string entry in Directory.GetFileSystemEntries(sourceTitle))
                {
                    string entryName = Path.GetFileName(entry);
                    if (SaveBackups.IsVolatileEntry(entryName)) continue;
                    if (Directory.Exists(entry))
                    {
                        if (FileUtil.IsBrokenLink(entry)) continue;
                        bytes += FileUtil.CopyTree(entry, Path.Combine(destTitle, entryName), progress, entryName);
                    }
                    else if (File.Exists(entry))
                    {
                        File.Copy(entry, Path.Combine(destTitle, entryName), true);
                        try { bytes += new FileInfo(entry).Length; } catch { }
                    }
                }

                // A duplicate must be a fully independent profile: private files only,
                // never a link into the source (or anywhere else), and its saves must
                // resolve to its own folder.
                string destDir = Path.Combine(ProfilesDir, destName);
                if (FileUtil.CountReparsePoints(destDir) > 0)
                    throw new IOException("The duplicate would contain a link instead of private files, so it was discarded.");
                string srcResolved = FileUtil.ResolveFinal(Path.Combine(sourceTitle, "saves"));
                string destResolved = FileUtil.ResolveFinal(Path.Combine(destTitle, "saves"));
                if (!string.IsNullOrEmpty(srcResolved) && !string.IsNullOrEmpty(destResolved) &&
                    string.Equals(srcResolved.TrimEnd('\\'), destResolved.TrimEnd('\\'),
                        StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The duplicate would share the source profile's save folder, so it was discarded.");
            }
            catch
            {
                try { FileUtil.DeleteTreeSafe(Path.Combine(ProfilesDir, destName)); } catch { }
                throw;
            }

            // Backup independence: nothing from the source profile's backup store is
            // copied or linked here. The duplicate then follows the normal lifecycle
            // under its own name only — its first backup is made from its own folder,
            // stored under its own name, uploads under its own name, and can be
            // deleted/diverged without ever touching the source profile.
            return bytes;
        }

        public void RenameProfile(string oldName, string newName)
        {
            if (string.Equals(oldName, newName, StringComparison.Ordinal)) return;
            string src = Path.Combine(ProfilesDir, oldName);
            string dst = Path.Combine(ProfilesDir, newName);
            if (!Directory.Exists(src)) throw new DirectoryNotFoundException("The profile was not found.");
            bool caseOnly = string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && Directory.Exists(dst))
                throw new IOException("A profile called \"" + newName + "\" already exists.");

            bool wasActive = string.Equals(ActiveProfile(), oldName, StringComparison.OrdinalIgnoreCase);
            if (wasActive && ProcessUtil.GameIsRunning())
                throw new InvalidOperationException("Close the game before renaming the active profile.");

            if (caseOnly)
            {
                // Windows folders are case-insensitive: go through a temporary name.
                string tmp = Path.Combine(ProfilesDir, UniqueName(oldName + "-renaming"));
                Directory.Move(src, tmp);
                try { Directory.Move(tmp, dst); }
                catch
                {
                    try { if (Directory.Exists(tmp) && !Directory.Exists(src)) Directory.Move(tmp, src); } catch { }
                    throw;
                }
            }
            else
            {
                Directory.Move(src, dst);
            }

            MigrateBackupsOnRename(oldName, newName);

            if (wasActive)
            {
                try
                {
                    if (Junction.IsJunction(DataDir)) Junction.Remove(DataDir);
                    Junction.Create(DataDir, dst);
                }
                catch
                {
                    // Best effort: leave the runner pointing at the renamed profile again.
                    try { if (!Junction.IsJunction(DataDir)) Junction.Create(DataDir, dst); } catch { }
                    throw;
                }
                Config.ActiveProfile = newName;
            }
        }

        /// <summary>
        /// A rename is an identity migration, not a new profile: every copy of this
        /// profile's backups moves to the new name — local managed root, external
        /// mirror, Drive-folder mirror and the Drive folder itself — and the
        /// profile= line inside each snapshot follows. Copies that cannot be reached
        /// right now (offline/unplugged) are recorded in the rename journal and
        /// healed by the next cloud listing. Best effort per store: a store that
        /// cannot be reached never blocks the rename.
        /// </summary>
        private void MigrateBackupsOnRename(string oldName, string newName)
        {
            try
            {
                string root = BackupRoot;
                SaveBackups.RenameDeleted(root, oldName, newName);
                SaveBackups.RecordRename(root, oldName, newName);
                string srcDir = SaveBackups.ProfileRoot(root, oldName);
                string dstDir = SaveBackups.ProfileRoot(root, newName);
                bool caseOnly = string.Equals(SaveBackups.SafeName(oldName),
                    SaveBackups.SafeName(newName), StringComparison.OrdinalIgnoreCase);
                bool localMoved = false;

                if (caseOnly)
                {
                    // Same folder on disk everywhere; only the metadata name changes case.
                    RewriteSnapshotProfileNames(srcDir, newName);
                }
                else if (Directory.Exists(srcDir))
                {
                    if (!Directory.Exists(dstDir))
                    {
                        Directory.Move(srcDir, dstDir);
                        localMoved = true;
                        RewriteSnapshotProfileNames(dstDir, newName);
                    }
                    else if (SaveBackups.List(root, newName).Count == 0)
                    {
                        // Destination is an empty shell (no managed snapshots): replace it.
                        SaveBackups.PruneEmptyProfileFolder(root, newName);
                        if (Directory.Exists(dstDir)) FileUtil.DeleteTreeSafe(dstDir);
                        if (!Directory.Exists(dstDir))
                        {
                            Directory.Move(srcDir, dstDir);
                            localMoved = true;
                            RewriteSnapshotProfileNames(dstDir, newName);
                        }
                    }
                    // Destination already holds another profile's snapshots (the new
                    // name was used before): never merge or overwrite — the source
                    // stays under the old name and the journal keeps the link visible
                    // to the cloud heal instead of silently mixing identities.
                }
                // Retained-copy rename onto a tombstoned name: when the moved local
                // store's latest is exactly the content the new name tombstoned (the
                // earlier incarnation of this name deleted the identical saves), the
                // tombstone is stale — the snapshot was kept in every store. Clear it
                // so external/cloud syncs stop deleting/skipping the retained copies.
                if (localMoved)
                {
                    BackupInfo movedLatest = SaveBackups.Latest(root, newName);
                    string tomb = SaveBackups.DeletedStamp(root, newName);
                    if (movedLatest != null && tomb.Length > 0 &&
                        string.Equals(movedLatest.Stamp, tomb, StringComparison.Ordinal))
                        SaveBackups.ClearDeleted(root, newName);
                }
            }
            catch { }

            try { CloudSync.RenameExternalProfile(Config, oldName, newName); } catch { }
            try { CloudSync.RenameLocalMirrorProfile(Config, oldName, newName); } catch { }
            try { CloudSync.RenameCloudProfile(Config, oldName, newName); } catch { }
        }

        private static void RewriteSnapshotProfileNames(string profileDir, string newName)
        {
            try
            {
                if (string.IsNullOrEmpty(profileDir) || !Directory.Exists(profileDir)) return;
                foreach (string snap in Directory.GetDirectories(profileDir))
                {
                    string ini = Path.Combine(snap, SaveBackups.MetaName);
                    if (!File.Exists(ini)) continue;
                    try
                    {
                        string[] lines = File.ReadAllLines(ini);
                        bool changed = false;
                        for (int i = 0; i < lines.Length; i++)
                        {
                            if (lines[i].Trim().StartsWith("profile=", StringComparison.OrdinalIgnoreCase))
                            {
                                lines[i] = "profile=" + newName;
                                changed = true;
                            }
                        }
                        if (changed) File.WriteAllLines(ini, lines, Encoding.UTF8);
                    }
                    catch { }
                }
            }
            catch { }
        }

        /// <summary>Permanently deletes a profile folder (junction-safe).</summary>
        public void DeleteProfile(string name)
        {
            if (string.Equals(ActiveProfile(), name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Switch to another profile before deleting this one.");
            if (ProcessUtil.GameIsRunning())
                throw new InvalidOperationException("Close the game before deleting a profile.");
            if (string.IsNullOrEmpty(name) || name == "." || name == "..")
                throw new InvalidOperationException("Invalid profile name.");

            string src = Path.Combine(ProfilesDir, name);
            if (!Directory.Exists(src)) throw new DirectoryNotFoundException("The profile was not found.");

            // Never delete anything except a direct child of the profiles folder.
            string full = Path.GetFullPath(src).TrimEnd('\\');
            string parent = Path.GetFullPath(ProfilesDir).TrimEnd('\\');
            if (!string.Equals(Path.GetDirectoryName(full), parent, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Refusing to delete a folder outside the profiles directory.");

            // This walks the tree and removes junctions as links, so a profile whose
            // save folder points at another tool's store is unlinked, not erased.
            FileUtil.DeleteTreeSafe(src);
        }

        /// <summary>Names of legacy "_deleted_" folders hidden from the profile list.</summary>
        public List<string> RetiredProfiles()
        {
            List<string> list = new List<string>();
            string profiles = ProfilesDir;
            if (!Directory.Exists(profiles)) return list;
            try
            {
                foreach (string d in Directory.GetDirectories(profiles))
                {
                    string name = Path.GetFileName(d);
                    if (name.StartsWith("_deleted_", StringComparison.OrdinalIgnoreCase))
                        list.Add(name);
                }
            }
            catch { }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>Permanently removes all legacy "_deleted_" folders. Returns how many.</summary>
        public int PurgeRetired()
        {
            int removed = 0;
            foreach (string name in RetiredProfiles())
            {
                FileUtil.DeleteTreeSafe(Path.Combine(ProfilesDir, name));
                removed++;
            }
            return removed;
        }

        /// <summary>Repoints the runner's "data" junction at the chosen profile.</summary>
        public void SetActive(string name)
        {
            if (ProcessUtil.GameIsRunning())
                throw new InvalidOperationException("Close the game before switching profiles.");

            string profileDir = Path.Combine(ProfilesDir, name);
            if (!Directory.Exists(profileDir))
                throw new DirectoryNotFoundException("The profile folder does not exist:\n" + profileDir);

            bool alreadyActive = string.Equals(ActiveProfile(), name, StringComparison.OrdinalIgnoreCase);

            // Foundation rule, checked BEFORE any folder is moved: two profile names must
            // never be aliases of the same saves/storage. Activating one would silently
            // play (and overwrite) the other's progression, as happened with junctioned
            // alias profiles. A refused activation must not mutate anything.
            if (!alreadyActive)
            {
                ProfileInfo targetInfo = GetProfile(name);
                if (targetInfo != null && targetInfo.IsShared)
                    throw new InvalidOperationException(
                        "\"" + name + "\" shares its saves/storage with \"" + targetInfo.SharedWith + "\".\n\n" +
                        "They are the same data, not separate profiles. Playing either one writes " +
                        "into that shared folder.\n\n" +
                        "Delete the alias name you don't need, or import the save folder into a new " +
                        "profile (an import always makes a private copy), then switch to that.");
            }

            // Promote a nested title folder. It must run even when this profile is
            // already active, otherwise a hand-copied layout keeps launching a new save.
            string titleDir = NormalizeProfileLayout(name);
            if (titleDir == null || !HasSaveFolder(titleDir))
                throw new DirectoryNotFoundException(
                    "This profile has no " + TitleId + " save folder.\n\n" +
                    "Looked in:\n" + profileDir +
                    "\nand one level below it. Import the save folder instead of copying it by hand.");

            if (alreadyActive)
            {
                Config.ActiveProfile = name;
                return;
            }

            // Keep graphics settings shared: carry the current settings.ini into the
            // profile being activated. Import never copies settings.ini, and switching
            // should not change the game's graphics/controls either.
            byte[] sharedSettings = null;
            try
            {
                string currentIni = Path.Combine(DataDir, TitleId, "settings.ini");
                if (File.Exists(currentIni)) sharedSettings = File.ReadAllBytes(currentIni);
            }
            catch { }

            Directory.CreateDirectory(ProfilesDir);
            string data = DataDir;
            string oldJunctionTarget = Junction.IsJunction(data) ? Junction.GetTarget(data) : null;
            string adoptedName = null;
            try
            {
                if (Directory.Exists(data))
                {
                    if (Junction.IsJunction(data))
                    {
                        Junction.Remove(data);
                    }
                    else
                    {
                        // The runner still has a plain data folder. Adopt it as a profile
                        // instead of deleting anything.
                        if (Directory.GetFileSystemEntries(data).Length == 0)
                        {
                            Directory.Delete(data, false);
                        }
                        else
                        {
                            adoptedName = string.IsNullOrEmpty(Config.ActiveProfile)
                                ? UniqueName("Imported")
                                : UniqueName(Config.ActiveProfile);
                            Directory.Move(data, Path.Combine(ProfilesDir, adoptedName));
                            Config.ActiveProfile = adoptedName;
                        }
                    }
                }
                else if (File.Exists(data))
                {
                    throw new IOException("A file named \"data\" is in the way:\n" + data);
                }

                Junction.Create(data, profileDir);
            }
            catch
            {
                // Roll back: never leave the runner with no data folder at all.
                try
                {
                    if (!Directory.Exists(data) && !string.IsNullOrEmpty(oldJunctionTarget) &&
                        Directory.Exists(oldJunctionTarget))
                        Junction.Create(data, oldJunctionTarget);
                    else if (!Directory.Exists(data) && !string.IsNullOrEmpty(adoptedName))
                        Directory.Move(Path.Combine(ProfilesDir, adoptedName), data);
                }
                catch { }
                throw;
            }

            if (sharedSettings != null)
            {
                try
                {
                    string targetIni = Path.Combine(profileDir, TitleId, "settings.ini");
                    // Preserve the target's own divergent settings before overwriting them
                    // with the shared ones, so nothing is unrecoverable after a switch.
                    if (File.Exists(targetIni))
                    {
                        byte[] existing = File.ReadAllBytes(targetIni);
                        bool differs = existing.Length != sharedSettings.Length;
                        if (!differs)
                        {
                            for (int i = 0; i < existing.Length; i++)
                                if (existing[i] != sharedSettings[i]) { differs = true; break; }
                        }
                        if (differs) File.Copy(targetIni, targetIni + ".pre-switch", true);
                    }
                    File.WriteAllBytes(targetIni, sharedSettings);
                }
                catch { }
            }

            Config.ActiveProfile = name;
        }

        public ImportResult Import(string sourceDir, string profileName, Action<string> progress)
        {
            string title = FindImportTitle(sourceDir, TitleId);
            if (title == null)
                throw new InvalidOperationException(
                    "That folder does not look like a save folder.\n\n" +
                    "Expected a folder named " + TitleId + " containing \"saves\" and \"storage\", " +
                    "or the folder that holds it.");

            bool hasSaves = Directory.Exists(Path.Combine(title, "saves"));
            bool hasStorage = Directory.Exists(Path.Combine(title, "storage"));
            if (!hasSaves && !hasStorage)
                throw new InvalidOperationException("No \"saves\" or \"storage\" folder was found in:\n" + title);

            string profileDir = Path.Combine(ProfilesDir, profileName);
            if (Directory.Exists(profileDir))
                throw new IOException("A profile called \"" + profileName + "\" already exists.");
            string destTitle = Path.Combine(profileDir, TitleId);

            ImportResult r = new ImportResult();
            r.TitleFolder = title;
            r.HadSettings = File.Exists(Path.Combine(title, "settings.ini"));
            r.HadTemp = Directory.Exists(Path.Combine(title, "temp"));
            r.MissingSaves = !hasSaves;
            r.MissingStorage = !hasStorage;
            r.EmptySaves = hasSaves && !FileUtil.ContainsFile(Path.Combine(title, "saves"));
            r.EmptyStorage = hasStorage && !FileUtil.ContainsFile(Path.Combine(title, "storage"));
            r.LinkedTitleTo = FileUtil.LinkTarget(title);
            r.LinkedSavesTo = FileUtil.LinkTarget(Path.Combine(title, "saves"));
            r.LinkedStorageTo = FileUtil.LinkTarget(Path.Combine(title, "storage"));
            if (r.LinkedTitleTo == null) r.LinkedTitleTo = "";
            if (r.LinkedSavesTo == null) r.LinkedSavesTo = "";
            if (r.LinkedStorageTo == null) r.LinkedStorageTo = "";
            r.SameAsProfile = FindProfileSharingTitle(title);
            if (r.SameAsProfile == null) r.SameAsProfile = "";

            try
            {
                Directory.CreateDirectory(destTitle);
                r.Bytes += FileUtil.CopyTree(Path.Combine(title, "saves"),
                    Path.Combine(destTitle, "saves"), progress, "saves");
                r.Bytes += FileUtil.CopyTree(Path.Combine(title, "storage"),
                    Path.Combine(destTitle, "storage"), progress, "storage");
                r.DestinationLinks = FileUtil.CountReparsePoints(profileDir);
            }
            catch
            {
                try { Directory.Delete(profileDir, true); } catch { }
                throw;
            }
            return r;
        }

        /// <summary>
        /// Finds a folder holding saves/storage. Accepts the title folder itself,
        /// a data folder that contains it, or a player folder two levels up.
        /// </summary>
        public static string FindImportTitle(string source, string titleId)
        {
            if (string.IsNullOrEmpty(source) || !Directory.Exists(source)) return null;
            if (HasSaveFolder(source)) return source;

            Queue<string> queue = new Queue<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            queue.Enqueue(source);
            int depth = 0;
            while (queue.Count > 0 && depth < 4)
            {
                int atLevel = queue.Count;
                for (int i = 0; i < atLevel; i++)
                {
                    string d = queue.Dequeue();
                    string canon;
                    try { canon = Path.GetFullPath(d).TrimEnd('\\'); }
                    catch { continue; }
                    if (!seen.Add(canon)) continue;

                    string named = Path.Combine(d, titleId);
                    if (Directory.Exists(named) && HasSaveFolder(named)) return named;

                    string[] children;
                    try { children = Directory.GetDirectories(d); }
                    catch { continue; }
                    foreach (string child in children)
                    {
                        if (Junction.IsJunction(child)) continue;
                        if (HasSaveFolder(child)) return child;
                        queue.Enqueue(child);
                    }
                }
                depth++;
            }
            return null;
        }

        private static bool HasSaveFolder(string dir)
        {
            return Directory.Exists(Path.Combine(dir, "saves")) ||
                   Directory.Exists(Path.Combine(dir, "storage"));
        }

        public ProcessStartInfo BuildStartInfo(out string outLog, out string errLog)
        {
            string larp = Runners.LarpExe(RunnerDir);
            if (string.IsNullOrEmpty(larp) || !File.Exists(larp))
                throw new FileNotFoundException("The runner executable was not found. Choose the correct runner folder.", string.IsNullOrEmpty(larp) ? Path.Combine(RunnerDir, "bin", "larp.exe") : larp);
            string bin = Path.GetDirectoryName(larp) ?? Path.Combine(RunnerDir, "bin");

            string gameFile = Path.Combine(RunnerDir, "game-dir.txt");
            if (!File.Exists(gameFile))
                throw new FileNotFoundException("game-dir.txt is missing. Run configure.cmd in the Runner folder first.", gameFile);

            string[] gameLines = File.ReadAllLines(gameFile);
            string gameDir = gameLines.Length > 0 ? gameLines[0].Trim() : "";
            string gameExe = Path.Combine(gameDir, "game_scarlett_master.exe");
            if (!File.Exists(gameExe))
                throw new FileNotFoundException("The game was not found at:\n" + gameExe + "\n\nRun configure.cmd again.", gameExe);

            string frameRate = "60";
            string streamBudget = "default";
            string options = Path.Combine(RunnerDir, "options.ini");
            try
            {
                if (File.Exists(options))
                {
                    foreach (string raw in File.ReadAllLines(options))
                    {
                        string t = raw;
                        int cut = t.IndexOf(';');
                        if (cut >= 0) t = t.Substring(0, cut);
                        cut = t.IndexOf('#');
                        if (cut >= 0) t = t.Substring(0, cut);
                        t = t.Trim();
                        if (t.Length == 0) continue;
                        int eq = t.IndexOf('=');
                        if (eq < 0) continue;
                        string k = t.Substring(0, eq).Trim().ToLowerInvariant();
                        string v = t.Substring(eq + 1).Trim();
                        if (k == "frame_rate") frameRate = v;
                        else if (k == "stream_budget") streamBudget = v;
                    }
                }
            }
            catch { }
            string cap = NormalizeFrameRateCap(Config.FrameRateCap);
            if (cap == "default")
            {
                // Respect any positive rate the runner's own options.ini asks for (e.g. 120);
                // only missing/unparseable values fall back to 60.
                int parsedRate;
                if (!int.TryParse(frameRate, out parsedRate) || parsedRate <= 0) frameRate = "60";
                else frameRate = parsedRate.ToString();
            }
            else
            {
                frameRate = cap;
            }

            string cache = Path.Combine(RunnerDir, "cache");
            string logs = Path.Combine(RunnerDir, "logs");
            Directory.CreateDirectory(cache);
            Directory.CreateDirectory(logs);

            ProcessStartInfo psi = new ProcessStartInfo(larp);
            psi.WorkingDirectory = RunnerDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            StringBuilder args = new StringBuilder();
            args.Append("run \"").Append(gameExe).Append("\" --execute");
            if (!Config.SeriesX) args.Append(" --console series-s");
            if (!string.Equals(streamBudget, "default", StringComparison.OrdinalIgnoreCase) && streamBudget.Length > 0)
            {
                // Only a plain number is passed through; anything else could break quoting.
                bool numeric = true;
                foreach (char c in streamBudget)
                    if (!char.IsDigit(c) && c != '.') { numeric = false; break; }
                if (numeric) args.Append(" --stream-budget ").Append(streamBudget);
            }
            args.Append(" -- -skipToIIS");
            psi.Arguments = args.ToString();

            // The runner launch script clears every inherited LARP_* variable, so we
            // build the environment ourselves and can pass LARP_DISPLAY_MODE directly.
            List<string> inherited = new List<string>();
            foreach (string key in psi.EnvironmentVariables.Keys)
            {
                if (key.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)) inherited.Add(key);
            }
            foreach (string key in inherited) psi.EnvironmentVariables.Remove(key);

            psi.EnvironmentVariables["LARP_CACHE_DIR"] = cache;
            psi.EnvironmentVariables["LARP_DATA_DIR"] = DataDir;
            psi.EnvironmentVariables["LARP_FRAME_RATE"] = frameRate;
            psi.EnvironmentVariables["LARP_DLSS_PATH"] = Path.Combine(bin, "dlss");
            psi.EnvironmentVariables["LARP_FSR_PATH"] = Path.Combine(bin, "fsr");
            psi.EnvironmentVariables["LARP_DS_TRIGGERS"] = "1";
            psi.EnvironmentVariables["LARP_PROMPTS"] = Config.ControllerPrompts ? "xbox" : "auto";
            psi.EnvironmentVariables["LARP_TRAINER"] = "1";
            psi.EnvironmentVariables["LARP_DISPLAY_MODE"] = NormalizeDisplayMode(Config.DisplayMode);
            if (Config.FpsOverlay) psi.EnvironmentVariables["LARP_PERF_OVERLAY"] = "mini";
            // On hides the world-map cursor together with map mouse click/drag/zoom.
            if (Config.HideMapCursor) psi.EnvironmentVariables["LARP_MAP_MOUSE"] = "0";
            string fg = NormalizeFrameGen(Config.FrameGen);
            if (fg != "off")
            {
                // DLSS upscaler is required by DLSS-G; Reflex is the recommended companion.
                psi.EnvironmentVariables["LARP_UPSCALER"] = "dlss";
                psi.EnvironmentVariables["LARP_FRAME_GENERATION"] = fg;
                psi.EnvironmentVariables["LARP_FRAME_GENERATOR"] = "dlss";
                psi.EnvironmentVariables["LARP_REFLEX"] = "on";
            }

            outLog = Path.Combine(logs, "play.log");
            errLog = Path.Combine(logs, "play.log.err");
            try { File.WriteAllText(outLog, ""); } catch { }
            try { File.WriteAllText(errLog, ""); } catch { }

            return psi;
        }

        public LaunchResult Launch()
        {
            string outLog;
            string errLog;
            ProcessStartInfo psi = BuildStartInfo(out outLog, out errLog);

            Process proc = new Process();
            proc.StartInfo = psi;
            if (!proc.Start())
                throw new InvalidOperationException("The game process could not be started.");

            StartPump(proc.StandardOutput, outLog);
            StartPump(proc.StandardError, errLog);

            LaunchResult result = new LaunchResult();
            result.Process = proc;
            result.StdOutLog = outLog;
            result.StdErrLog = errLog;
            return result;
        }

        public FrameGenStatusInfo GetFrameGenStatus(string requested, bool gameRunning)
        {
            string req = NormalizeFrameGen(requested);
            FrameGenStatusInfo info = new FrameGenStatusInfo();

            bool hasDlss = File.Exists(Path.Combine(RunnerDir, "bin", "dlss", "nvngx_dlss.dll"));
            bool hasDlssG = File.Exists(Path.Combine(RunnerDir, "bin", "dlss", "nvngx_dlssg.dll"));
            bool hasStreamline = File.Exists(Path.Combine(RunnerDir, "bin", "streamline", "sl.interposer.dll"));

            Color muted = Color.FromArgb(158, 174, 200);
            Color green = Color.FromArgb(92, 220, 164);
            Color amber = Color.FromArgb(247, 201, 109);
            Color red = Color.FromArgb(255, 126, 144);
            Color cyan = Color.FromArgb(103, 215, 255);

            if (req == "off")
            {
                info.Text = hasDlssG
                    ? "Off. DLSS-G runtime is present (nvngx_dlssg.dll)."
                    : "Off. The runner will use the normal frame rate.";
                info.Tone = muted;
                return info;
            }

            if (!hasDlss || !hasDlssG)
            {
                info.DlssFilesMissing = true;
                info.Text = "x" + req.Substring(0, 1) + " needs DLSS + DLSS-G files in bin\\dlss (missing).";
                info.Tone = red;
                return info;
            }
            if ((req == "3x" || req == "4x") && !hasStreamline)
            {
                info.Text = req + " requested (MFG unlocker may be needed on RTX 40). x2 is safest.";
                info.Tone = amber;
                // keep going; log may still confirm it.
            }

            string log = Path.Combine(RunnerDir, "logs", "play.log");
            string err = Path.Combine(RunnerDir, "logs", "play.log.err");
            string logText = ReadTailText(log, 200000);
            string errText = ReadTailText(err, 300000);
            string all = logText + "\n" + errText;

            if (all.Length == 0)
            {
                info.Text = req + " ready to apply on next launch (DLSS-G files found).";
                info.Tone = cyan;
                return info;
            }

            string lower = all.ToLowerInvariant();
            if (lower.Contains("frame generation: off") || lower.Contains("frame generation off at the start"))
            {
                // could still be active later; check active markers below
            }

            if (lower.Contains("dlss frame generation: feature made") ||
                lower.Contains("frame generation: on,") ||
                lower.Contains("sl.dlss_g") && lower.Contains("frame generation"))
            {
                info.Text = req + " active in last run (DLSS-G feature made).";
                info.Tone = green;
                return info;
            }

            if (lower.Contains("given up for the rest of the run") ||
                lower.Contains("frame generation is off for the rest of the run") ||
                lower.Contains("could not be released") && lower.Contains("frame generation"))
            {
                info.Text = req + " requested but DLSS-G gave up in last run. Check play.log.err.";
                info.Tone = red;
                return info;
            }

            if (lower.Contains("frame generation by dlss available"))
            {
                string cap = "";
                int at = lower.IndexOf("frame generation by dlss available");
                if (at >= 0)
                {
                    int lineEnd = lower.IndexOf('\n', at);
                    if (lineEnd < 0) lineEnd = Math.Min(all.Length, at + 180);
                    cap = CompactLine(all.Substring(at, lineEnd - at));
                }
                if (gameRunning)
                {
                    info.Text = "Game running: " + (cap.Length > 0 ? cap : "DLSS-G available; waiting for confirmation.");
                    info.Tone = cyan;
                }
                else
                {
                    info.Text = req + " ready (DLSS-G available). " + (cap.Length > 0 ? cap : "Launch to confirm.");
                    info.Tone = cyan;
                }
                return info;
            }

            if (lower.Contains("frame generation by dlss not") || lower.Contains("dlss: ngx is not ready"))
            {
                info.Text = "DLSS-G not available in last run. Check driver/NVIDIA files.";
                info.Tone = red;
                return info;
            }

            info.Text = req + " selected. " + (gameRunning ? "Game running; status will confirm from logs." : "Launch to confirm DLSS-G activation.");
            info.Tone = muted;
            return info;
        }

        private static string ReadTailText(string path, int maxBytes)
        {
            try
            {
                if (!File.Exists(path)) return "";
                FileInfo fi = new FileInfo(path);
                if (fi.Length <= 0) return "";
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long start = fi.Length > maxBytes ? fi.Length - maxBytes : 0;
                    fs.Seek(start, SeekOrigin.Begin);
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                        return sr.ReadToEnd();
                }
            }
            catch { return ""; }
        }

        private static string CompactLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = text.Replace("\r", " ").Replace("\n", " ").Trim();
            while (s.IndexOf("  ", StringComparison.Ordinal) >= 0) s = s.Replace("  ", " ");
            if (s.Length > 140) s = s.Substring(0, 137) + "...";
            return s;
        }

        private static void StartPump(StreamReader reader, string path)
        {
            Thread t = new Thread(delegate()
            {
                try
                {
                    using (StreamWriter writer = new StreamWriter(path, false))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null) writer.WriteLine(line);
                    }
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
