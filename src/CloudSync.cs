// SaveDeck - optional Google Drive mirror of local backups.
// Sign-in uses the OAuth loopback flow with the user's own Google Cloud client
// (ID + secret configured in the app). Scope is drive.file only: the app can
// access just the folder/files it creates ("SaveDeck Backups" in Drive root).
// No third-party SDK is used; requests go through HttpWebRequest directly.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SaveDeck
{
    public sealed class CloudException : Exception
    {
        public CloudException(string message) : base(message) { }
    }

    /// <summary>One candidate external drive for the backup mirror.</summary>
    public sealed class ExternalDriveInfo
    {
        public string Root = "";        // e.g. "E:\\"
        public string Label = "";       // volume label, may be empty
        public DriveType Type;
        public long FreeBytes;
        public long TotalBytes;
    }

    /// <summary>Outcome of one external-drive mirror reconciliation.</summary>
    public sealed class ExternalSyncResult
    {
        public int Copied;
        public int Removed;
        public int Total;
    }

    public static class CloudSync
    {
        public const string Scope = "https://www.googleapis.com/auth/drive.file";
        public const string RootFolderName = "SaveDeck Backups";
        /// <summary>Legacy timestamped snapshots kept per profile in Drive before migration.
        /// Backups are rolling now: Drive holds the one "latest" snapshot per profile (always
        /// updated in place) plus the single "before-restore" safety copy.</summary>
        public const int CloudKeep = 1;
        // Developer-registered Desktop OAuth client, embedded so end users only click
        // the Google button and sign in in the browser. Fill these in before release;
        // per-user settings (if set) override them.
        public const string BuiltInClientId = "";
        public const string BuiltInClientSecret = "";

        public static string EffectiveClientId(AppConfig cfg)
        {
            return cfg != null && !string.IsNullOrEmpty(cfg.CloudClientId) ? cfg.CloudClientId : BuiltInClientId;
        }

        public static string EffectiveClientSecret(AppConfig cfg)
        {
            return cfg != null && !string.IsNullOrEmpty(cfg.CloudClientSecret) ? cfg.CloudClientSecret : BuiltInClientSecret;
        }

        public static bool HasOAuthClient(AppConfig cfg)
        {
            return EffectiveClientId(cfg).Length > 0 && EffectiveClientSecret(cfg).Length > 0;
        }

        private static readonly object tokenLock = new object();
        private static string accessToken = "";
        private static DateTime accessExpiry = DateTime.MinValue;
        // Serialized upload queue: every enqueued snapshot eventually uploads, one
        // at a time. (The previous single-flight flag silently DROPPED any enqueue
        // that arrived while another upload was running — and because auto-backup
        // skips unchanged stamps, that snapshot then stayed local-only forever:
        // this is exactly how a duplicate's first backup reached local storage
        // but never the cloud.)
        private static readonly object uploadQueueLock = new object();
        private static readonly Queue<UploadJob> uploadQueue = new Queue<UploadJob>();
        private static bool uploadWorkerActive;
        private static int externalSyncQueued = 0;

        private sealed class UploadJob
        {
            public AppConfig Cfg;
            public BackupInfo Info;
            public bool LocalMirror;
        }

        public static bool IsSignedIn(AppConfig cfg)
        {
            return cfg != null && !string.IsNullOrEmpty(cfg.CloudRefreshToken);
        }

        public static string BuildAuthUrl(string clientId, string redirectUri, string state)
        {
            return "https://accounts.google.com/o/oauth2/v2/auth" +
                   "?client_id=" + Uri.EscapeDataString(clientId ?? "") +
                   "&redirect_uri=" + Uri.EscapeDataString(redirectUri ?? "") +
                   "&response_type=code" +
                   "&scope=" + Uri.EscapeDataString(Scope) +
                   "&access_type=offline" +
                   "&prompt=consent" +
                   "&state=" + Uri.EscapeDataString(state ?? "");
        }

        /// <summary>
        /// Runs the loopback sign-in on the calling thread (use via ProgressDialog so the
        /// UI stays responsive). On success the config holds the refresh token and email.
        /// </summary>
        public static string SignIn(AppConfig cfg, Action<string> progress)
        {
            if (cfg == null) throw new CloudException("App settings are missing.");
            if (!HasOAuthClient(cfg))
                throw new CloudException("No Google OAuth client is configured in this build.");

            HttpListener listener = null;
            string redirect = null;
            for (int port = 53682; port <= 53695 && listener == null; port++)
            {
                try
                {
                    HttpListener candidate = new HttpListener();
                    candidate.Prefixes.Add("http://127.0.0.1:" + port + "/");
                    candidate.Start();
                    listener = candidate;
                    redirect = "http://127.0.0.1:" + port + "/";
                }
                catch { }
            }
            if (listener == null)
                throw new CloudException("Could not start the local sign-in listener on this PC.");

            string state = Guid.NewGuid().ToString("N");
            try
            {
                if (progress != null) progress("Opening your browser to sign in to Google...");
                Process.Start(BuildAuthUrl(EffectiveClientId(cfg), redirect, state));

                HttpListenerContext ctx = listener.GetContext();
                Dictionary<string, string> query = ParseQuery(ctx.Request.Url == null ? "" : ctx.Request.Url.Query);
                try
                {
                    string html = "<html><body style=\"font-family:sans-serif\">Signed in. You can close this tab and return to SaveDeck.</body></html>";
                    byte[] bytes = Encoding.UTF8.GetBytes(html);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "text/html";
                    ctx.Response.ContentLength64 = bytes.Length;
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
                catch { }

                string error;
                if (query.TryGetValue("error", out error) && error.Length > 0)
                    throw new CloudException("Google sign-in was cancelled (" + error + ").");
                string code;
                string returnedState;
                if (!query.TryGetValue("code", out code) || code.Length == 0)
                    throw new CloudException("Google did not return a sign-in code.");
                if (!query.TryGetValue("state", out returnedState) || returnedState != state)
                    throw new CloudException("Sign-in state mismatch. Please try again.");

                if (progress != null) progress("Finishing sign-in...");
                string form = "client_id=" + Uri.EscapeDataString(EffectiveClientId(cfg)) +
                              "&client_secret=" + Uri.EscapeDataString(EffectiveClientSecret(cfg)) +
                              "&code=" + Uri.EscapeDataString(code) +
                              "&grant_type=authorization_code" +
                              "&redirect_uri=" + Uri.EscapeDataString(redirect);
                string tokenBody = TokenPost(form);
                string refresh = JsonString(tokenBody, "refresh_token");
                string access = JsonString(tokenBody, "access_token");
                if (refresh.Length == 0 || access.Length == 0)
                    throw new CloudException("Google did not return a refresh token. Remove app access in your Google account and try again.");

                lock (tokenLock)
                {
                    accessToken = access;
                    accessExpiry = DateTime.Now.AddSeconds(Math.Max(60, JsonLong(tokenBody, "expires_in")));
                }
                cfg.CloudRefreshToken = refresh;
                cfg.CloudFolderId = "";
                cfg.CloudEmail = "";
                try
                {
                    string info = ApiRequest(cfg, "GET", "https://www.googleapis.com/oauth2/v3/userinfo", null, null);
                    cfg.CloudEmail = JsonString(info, "email");
                }
                catch { }
                cfg.CloudEnabled = true;
                try { cfg.Save(AppPaths.ConfigFile); } catch { }
                return cfg.CloudEmail;
            }
            finally
            {
                try { listener.Stop(); } catch { }
                try { listener.Close(); } catch { }
            }
        }

        /// <summary>Uploads one local snapshot folder to Drive. Returns files uploaded (new/changed).</summary>
        public static int UploadSnapshot(AppConfig cfg, BackupInfo info, Action<string> progress)
        {
            return UploadSnapshotInternal(cfg, info, progress,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase));
        }

        private static int UploadSnapshotInternal(AppConfig cfg, BackupInfo info, Action<string> progress,
            Dictionary<string, string> folders, Dictionary<string, FolderListing> listings)
        {
            if (!IsSignedIn(cfg)) throw new CloudException("Not signed in to Google Drive.");
            if (info == null || string.IsNullOrEmpty(info.Dir) || !Directory.Exists(info.Dir))
                throw new CloudException("The backup folder was not found.");

            string rootId = EnsureRootFolder(cfg);
            string profileId = EnsureFolder(cfg, info.Profile, rootId, folders);
            string snapId = EnsureFolder(cfg, Path.GetFileName(info.Dir.TrimEnd('\\')), profileId, folders);

            // Whole-snapshot skip: if Drive already holds this exact snapshot (same
            // fingerprint in its backup.ini), there is nothing to upload.
            string localStamp = !string.IsNullOrEmpty(info.Stamp)
                ? info.Stamp
                : ReadStamp(Path.Combine(info.Dir, SaveBackups.MetaName));
            FolderListing snapListing = LoadListing(cfg, snapId, listings);
            string remoteStamp = "";
            string remoteMetaId;
            if (localStamp.Length > 0 && snapListing.IdByName.TryGetValue(SaveBackups.MetaName, out remoteMetaId))
            {
                try
                {
                    string text = ApiRequest(cfg, "GET",
                        "https://www.googleapis.com/drive/v3/files/" + Uri.EscapeDataString(remoteMetaId) + "?alt=media", null, null);
                    remoteStamp = ReadStampText(text);
                }
                catch { }
            }
            if (localStamp.Length > 0 && remoteStamp == localStamp)
            {
                PruneRemoteSnapshots(cfg, profileId);
                return 0;
            }

            int uploaded = 0;
            string[] files = Directory.GetFiles(info.Dir, "*", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                string rel = file.Substring(info.Dir.Length).TrimStart('\\');
                if (progress != null) progress(info.Profile + "  " + rel);
                string parent = snapId;
                string dirRel = Path.GetDirectoryName(rel);
                if (!string.IsNullOrEmpty(dirRel))
                {
                    foreach (string seg in dirRel.Split('\\'))
                        if (seg.Length > 0) parent = EnsureFolder(cfg, seg, parent, folders);
                }
                string fileName = Path.GetFileName(file);
                FolderListing listing = LoadListing(cfg, parent, listings);
                string existingId;
                long existingSize;
                if (!listing.IdByName.TryGetValue(fileName, out existingId)) existingId = "";
                if (!listing.SizeByName.TryGetValue(fileName, out existingSize)) existingSize = -1;
                if (UploadFile(cfg, file, fileName, parent, existingId, existingSize))
                {
                    uploaded++;
                    listing.IdByName[fileName] = "uploaded";
                    try { listing.SizeByName[fileName] = new FileInfo(file).Length; } catch { }
                }
            }
            PruneRemoteStaleFiles(cfg, snapId, info.Dir, 0);
            PruneRemoteSnapshots(cfg, profileId);
            try { cfg.Save(AppPaths.ConfigFile); } catch { }
            return uploaded;
        }

        /// <summary>
        /// Deletes remote files/folders inside one snapshot folder that no longer exist
        /// locally. The rolling "latest" is updated in place, so renamed/deleted save
        /// files must not linger in Drive. Fresh listings are used (the upload cache
        /// holds placeholder ids). Best effort: failures here never fail the upload.
        /// </summary>
        private static void PruneRemoteStaleFiles(AppConfig cfg, string remoteDirId, string localDir, int depth)
        {
            if (depth > 32) return;
            try
            {
                FolderListing listing = LoadListing(cfg, remoteDirId,
                    new Dictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase));
                HashSet<string> localNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(localDir) && Directory.Exists(localDir))
                {
                    foreach (string f in Directory.GetFiles(localDir)) localNames.Add(Path.GetFileName(f));
                    foreach (string d in Directory.GetDirectories(localDir)) localNames.Add(Path.GetFileName(d));
                }
                List<string> staleIds = new List<string>();
                List<string> staleFolderIds = new List<string>();
                foreach (KeyValuePair<string, string> entry in listing.IdByName)
                {
                    if (localNames.Contains(entry.Key))
                    {
                        string mime;
                        if (listing.MimeByName.TryGetValue(entry.Key, out mime) && mime == FolderMime)
                            PruneRemoteStaleFiles(cfg, entry.Value, Path.Combine(localDir ?? "", entry.Key), depth + 1);
                        continue;
                    }
                    string entryMime;
                    if (listing.MimeByName.TryGetValue(entry.Key, out entryMime) && entryMime == FolderMime)
                        staleFolderIds.Add(entry.Value);
                    else
                        staleIds.Add(entry.Value);
                }
                foreach (string id in staleIds)
                {
                    try { ApiDeleteId(cfg, id); }
                    catch (Exception ex) { LogCloud(ex); }
                }
                foreach (string id in staleFolderIds)
                {
                    try { DeleteRemoteTree(cfg, id); }
                    catch (Exception ex) { LogCloud(ex); }
                }
            }
            catch { }
        }

        /// <summary>
        /// Permanently deletes one Drive object. A 404 (already gone) counts as success so
        /// retries and racing background cleanup stay idempotent.
        /// </summary>
        private static void ApiDeleteId(AppConfig cfg, string id)
        {
            try
            {
                ApiRequest(cfg, "DELETE",
                    "https://www.googleapis.com/drive/v3/files/" + Uri.EscapeDataString(id), null, null);
            }
            catch (CloudException ex)
            {
                if (ex.Message != null && ex.Message.Contains("(404)")) return;
                throw;
            }
        }

        /// <summary>
        /// Permanently deletes a Drive folder and everything inside it, bottom-up: files
        /// first, then subfolders, then the folder itself once empty. This matters because
        /// a single files.delete (or trash) call on a non-empty folder fails with 403
        /// ("may not have granted the app write access to all of the children") under the
        /// drive.file scope — even though every child is individually deletable. Seen in
        /// the wild: deleted backups silently surviving in Drive and resurrecting locally.
        /// </summary>
        private static void DeleteRemoteTree(AppConfig cfg, string folderId)
        {
            DeleteRemoteTree(cfg, folderId, 0);
        }

        private static void DeleteRemoteTree(AppConfig cfg, string folderId, int depth)
        {
            if (depth > 32) throw new CloudException("That cloud backup folder is nested too deeply to delete.");
            FolderListing listing = LoadListing(cfg, folderId,
                new Dictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase));
            List<KeyValuePair<string, string>> entries =
                new List<KeyValuePair<string, string>>(listing.IdByName);
            entries.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
            {
                return string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
            });
            foreach (KeyValuePair<string, string> entry in entries)
            {
                string mime;
                listing.MimeByName.TryGetValue(entry.Key, out mime);
                if (mime == FolderMime) continue;
                ApiDeleteId(cfg, entry.Value);
            }
            foreach (KeyValuePair<string, string> entry in entries)
            {
                string mime;
                listing.MimeByName.TryGetValue(entry.Key, out mime);
                if (mime != FolderMime) continue;
                DeleteRemoteTree(cfg, entry.Value, depth + 1);
            }
            ApiDeleteId(cfg, folderId);
        }

        private const string FolderMime = "application/vnd.google-apps.folder";

        private sealed class FolderListing
        {
            public readonly Dictionary<string, string> IdByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, long> SizeByName = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> MimeByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        private static FolderListing LoadListing(AppConfig cfg, string parentId, Dictionary<string, FolderListing> cache)
        {
            FolderListing hit;
            if (cache != null && cache.TryGetValue(parentId, out hit) && hit != null) return hit;
            FolderListing listing = new FolderListing();
            try
            {
                string q = "'" + EscapeDriveQuery(parentId) + "' in parents and trashed = false";
                string url = "https://www.googleapis.com/drive/v3/files?fields=files(id,name,size,mimeType)&pageSize=1000&q=" +
                             Uri.EscapeDataString(q);
                string body = ApiRequest(cfg, "GET", url, null, null);
                foreach (Match obj in Regex.Matches(body, "\\{[^{}]*\\}"))
                {
                    string id = JsonString(obj.Value, "id");
                    string name = JsonString(obj.Value, "name");
                    if (id.Length == 0 || name.Length == 0) continue;
                    listing.IdByName[name] = id;
                    listing.SizeByName[name] = JsonLong(obj.Value, "size");
                    listing.MimeByName[name] = JsonString(obj.Value, "mimeType");
                }
            }
            catch { }
            if (cache != null) cache[parentId] = listing;
            return listing;
        }

        private static void PruneRemoteSnapshots(AppConfig cfg, string profileId)
        {
            try
            {
                string q = "'" + EscapeDriveQuery(profileId) +
                           "' in parents and mimeType = 'application/vnd.google-apps.folder' and trashed = false";
                string url = "https://www.googleapis.com/drive/v3/files?fields=files(id,name)&pageSize=1000&q=" +
                             Uri.EscapeDataString(q);
                string body = ApiRequest(cfg, "GET", url, null, null);
                List<string[]> items = new List<string[]>();
                foreach (Match obj in Regex.Matches(body, "\\{[^{}]*\\}"))
                {
                    string id = JsonString(obj.Value, "id");
                    string name = JsonString(obj.Value, "name");
                    if (id.Length > 0 && name.Length > 0) items.Add(new string[] { id, name });
                }
                items.Sort(delegate(string[] a, string[] b)
                {
                    return string.Compare(b[1], a[1], StringComparison.OrdinalIgnoreCase);
                });
                // Rolling model: keep "latest" (+ "before-restore"), delete legacy folders.
                // Before migration (no rolling folder yet) keep the newest legacy one.
                bool hasRolling = false;
                foreach (string[] item in items)
                    if (SaveBackups.IsRollingName(item[1])) hasRolling = true;
                for (int i = 0; i < items.Count; i++)
                {
                    if (SaveBackups.IsRollingName(items[i][1])) continue;
                    if (!hasRolling && i == 0) continue;
                    try
                    {
                        DeleteRemoteTree(cfg, items[i][0]);
                    }
                    catch (Exception ex) { LogCloud(ex); }
                }
            }
            catch { }
        }

        private static string ReadStamp(string metaPath)
        {
            try { return ReadStampText(File.ReadAllText(metaPath)); }
            catch { return ""; }
        }

        private static string ReadStampText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            Match m = Regex.Match(text, "(?m)^stamp=(.+)$");
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        /// <summary>
        /// Finds the local Google Drive for Desktop folder ("My Drive"), if that app is
        /// installed and signed in. Mirroring into it needs no OAuth setup in this app:
        /// Google's own client handles sign-in and syncing.
        /// </summary>
        public static string FindGoogleDriveFolder()
        {
            try
            {
                string fs = Path.Combine(AppPaths.LocalAppData, "Google", "DriveFS");
                if (Directory.Exists(fs))
                {
                    foreach (string account in Directory.GetDirectories(fs))
                    {
                        string myDrive = Path.Combine(account, "My Drive");
                        if (Directory.Exists(myDrive)) return myDrive;
                    }
                }
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile))
                {
                    string a = Path.Combine(profile, "My Drive");
                    if (Directory.Exists(a)) return a;
                    string b = Path.Combine(profile, "Google Drive");
                    if (Directory.Exists(b)) return b;
                }
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.IsReady && (d.VolumeLabel ?? "").IndexOf("Google Drive", StringComparison.OrdinalIgnoreCase) >= 0)
                            return d.RootDirectory.FullName;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        /// <summary>Copies one snapshot into the Drive folder mirror (Google's client uploads it from there).</summary>
        public static int UploadSnapshotLocal(AppConfig cfg, BackupInfo info, Action<string> progress)
        {
            if (cfg == null || string.IsNullOrEmpty(cfg.CloudDrivePath))
                throw new CloudException("No Google Drive folder is connected.");
            if (info == null || string.IsNullOrEmpty(info.Dir) || !Directory.Exists(info.Dir))
                throw new CloudException("The backup folder was not found.");
            // Quarantined candidates are local evidence for a user decision, never a
            // syncable backup: refuse here as well as at every enqueue/selection point.
            if (info.IsQuarantine) return 0;

            string destSnap = Path.Combine(cfg.CloudDrivePath, RootFolderName,
                SaveBackups.SafeName(info.Profile), Path.GetFileName(info.Dir.TrimEnd('\\')));
            string localStamp = ReadStamp(Path.Combine(info.Dir, SaveBackups.MetaName));
            if (localStamp.Length > 0 && Directory.Exists(destSnap) &&
                string.Equals(ReadStamp(Path.Combine(destSnap, SaveBackups.MetaName)), localStamp,
                    StringComparison.Ordinal))
            {
                PruneLocalSnapshots(cfg, info.Profile);
                return 0;
            }
            // First copy, or the rolling snapshot changed: replace the mirror copy wholesale
            // so files that disappeared from the save do not linger in Drive.
            if (Directory.Exists(destSnap)) FileUtil.DeleteTreeSafe(destSnap);

            int copied = 0;
            string[] files = Directory.GetFiles(info.Dir, "*", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                string rel = file.Substring(info.Dir.Length).TrimStart('\\');
                if (progress != null) progress(info.Profile + "  " + rel);
                string dest = Path.Combine(destSnap, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(file, dest, true);
                copied++;
            }
            PruneLocalSnapshots(cfg, info.Profile);
            return copied;
        }

        internal static void PruneLocalSnapshots(AppConfig cfg, string profile)
        {
            PruneLocalSnapshots(cfg, profile, false);
        }

        /// <summary>
        /// Keeps the rolling snapshot folders ("latest" + "before-restore") per profile in
        /// the Drive folder mirror and deletes legacy timestamped ones. Before migration
        /// (no rolling folder anywhere yet) the newest legacy folder is kept; once the
        /// profile has a local "latest", legacy mirror folders are deleted too.
        /// </summary>
        internal static void PruneLocalSnapshots(AppConfig cfg, string profile, bool localHasLatest)
        {
            try
            {
                if (cfg == null || string.IsNullOrEmpty(cfg.CloudDrivePath) || string.IsNullOrEmpty(profile)) return;
                string profDir = Path.Combine(cfg.CloudDrivePath, RootFolderName, SaveBackups.SafeName(profile));
                if (!Directory.Exists(profDir)) return;
                string[] dirs = Directory.GetDirectories(profDir);
                bool hasRolling = localHasLatest;
                foreach (string d in dirs)
                    if (SaveBackups.IsRollingName(Path.GetFileName(d))) hasRolling = true;
                string keepLegacy = null;
                if (!hasRolling && dirs.Length > 0)
                {
                    Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                    keepLegacy = dirs[dirs.Length - 1]; // newest legacy understood by name order
                }
                foreach (string d in dirs)
                {
                    if (SaveBackups.IsRollingName(Path.GetFileName(d))) continue;
                    if (keepLegacy != null && string.Equals(d, keepLegacy, StringComparison.OrdinalIgnoreCase)) continue;
                    FileUtil.DeleteTreeSafe(d);
                }
            }
            catch { }
        }

        /// <summary>Snapshots worth mirroring for one profile: the rolling "latest", the
        /// "previous" generation and the "before-restore" safety copy when present (never a
        /// quarantined candidate); before migration, the newest legacy one.</summary>
        private static List<BackupInfo> SelectSyncSnapshots(List<BackupInfo> all)
        {
            List<BackupInfo> selected = new List<BackupInfo>();
            BackupInfo newestLegacy = null;
            if (all != null)
            {
                foreach (BackupInfo info in all)
                {
                    if (info.IsLatest || info.IsPrevious || info.IsBeforeRestore) selected.Add(info);
                    else if (!info.IsQuarantine && newestLegacy == null) newestLegacy = info;
                }
            }
            if (selected.Count == 0 && newestLegacy != null) selected.Add(newestLegacy);
            return selected;
        }

        /// <summary>Copies every managed local snapshot into the Drive folder mirror.</summary>
        public static int UploadAllLocal(AppConfig cfg, string backupRoot, Action<string> progress)
        {
            if (cfg == null || string.IsNullOrEmpty(cfg.CloudDrivePath))
                throw new CloudException("No Google Drive folder is connected.");
            int total = 0;
            foreach (string profile in SaveBackups.Profiles(backupRoot))
            {
                foreach (BackupInfo info in SelectSyncSnapshots(SaveBackups.List(backupRoot, profile)))
                {
                    // Explicitly deleted content is never uploaded, even if a stale
                    // local copy is somehow back on disk.
                    if (info.IsLatest && SaveBackups.IsDeletedSuppressed(backupRoot, profile, info.Stamp))
                        continue;
                    if (progress != null) progress("Uploading " + profile + " backup from " + info.CreatedText + "...");
                    total += UploadSnapshotLocal(cfg, info, progress);
                }
                PruneLocalSnapshots(cfg, profile);
            }
            return total;
        }

        /// <summary>
        /// Every snapshot known to the cloud for every profile, newest first per profile.
        /// Folder mode reads the Drive mirror folder on disk; OAuth mode lists Drive
        /// (root, then profile and snapshot folders, reading each backup.ini).
        /// Returned infos are marked CloudOnly; folder-mode ones also carry CloudDir.
        /// </summary>
        public static List<BackupInfo> ListCloudBackups(AppConfig cfg)
        {
            return ListCloudBackups(cfg, null);
        }

        /// <summary>
        /// Lists cloud snapshots and manages the cloud copy of the rolling model: legacy
        /// timestamped snapshot folders in Drive are permanently deleted for profiles that
        /// already have a rolling "latest" (locally or in Drive), so Drive stays clean with
        /// exactly one snapshot per profile. backupRoot may be null (no local knowledge).
        /// </summary>
        public static List<BackupInfo> ListCloudBackups(AppConfig cfg, string backupRoot)
        {
            List<BackupInfo> result = new List<BackupInfo>();
            if (cfg == null) return result;
            try
            {
                if (IsSignedIn(cfg)) return ListCloudBackupsOAuth(cfg, backupRoot, true);
                if (!string.IsNullOrEmpty(cfg.CloudDrivePath)) return ListCloudBackupsLocal(cfg, backupRoot);
            }
            catch { }
            return result;
        }

        /// <summary>Cloud snapshots visible in the local Drive-folder mirror (no network).</summary>
        public static List<BackupInfo> ListCloudBackupsLocal(AppConfig cfg)
        {
            return ListCloudBackupsLocal(cfg, null);
        }

        public static List<BackupInfo> ListCloudBackupsLocal(AppConfig cfg, string backupRoot)
        {
            List<BackupInfo> result = new List<BackupInfo>();
            if (cfg == null || string.IsNullOrEmpty(cfg.CloudDrivePath)) return result;
            try
            {
                string root = Path.Combine(cfg.CloudDrivePath, RootFolderName);
                if (!Directory.Exists(root)) return result;
                if (!string.IsNullOrEmpty(backupRoot)) HealRenamedLocalMirror(root, backupRoot);
                foreach (string profileDir in Directory.GetDirectories(root))
                {
                    // Manage the mirror: drop legacy timestamp folders once this profile
                    // has a rolling "latest" (in the mirror or locally).
                    string profileName = Path.GetFileName(profileDir);
                    bool localLatest = false;
                    if (!string.IsNullOrEmpty(backupRoot))
                    {
                        BackupInfo local = SaveBackups.Latest(backupRoot, profileName);
                        localLatest = local != null && local.IsLatest;
                    }
                    PruneLocalSnapshots(cfg, profileName, localLatest);
                    // Garbage-collect the profile folder itself once it is empty (its last
                    // snapshot was deleted): a deleted profile must leave no folder behind.
                    if (Directory.Exists(profileDir) &&
                        Directory.GetFileSystemEntries(profileDir).Length == 0)
                    {
                        try { FileUtil.DeleteTreeSafe(profileDir); } catch { }
                        continue;
                    }
                    foreach (string snapDir in Directory.GetDirectories(profileDir))
                    {
                        string snapName = Path.GetFileName(snapDir);
                        if (snapName.EndsWith(".partial", StringComparison.OrdinalIgnoreCase) ||
                            snapName.EndsWith(".__old", StringComparison.OrdinalIgnoreCase)) continue;
                        BackupInfo info = SaveBackups.Read(snapDir);
                        if (info == null) continue;
                        info.CloudOnly = true;
                        info.CloudDir = snapDir;
                        info.CloudName = snapName;
                        // Folder name is the mirror identity (see the OAuth listing).
                        info.Profile = Path.GetFileName(profileDir);
                        result.Add(info);
                    }
                }
            }
            catch { }
            SortCloudBackups(result);
            return result;
        }

        /// <summary>
        /// Mirror counterpart of HealRenamedCloudProfiles: a mirror profile folder
        /// with no matching local profile is renamed to the current name (journal or
        /// exact snapshot lineage), or removed when the new-name folder already
        /// holds the snapshot. Keeps the folder mirror from forking a renamed
        /// profile into two backup identities.
        /// </summary>
        private static void HealRenamedLocalMirror(string mirrorRoot, string backupRoot)
        {
            try
            {
                // Mirror layout: profile folders directly under mirrorRoot.
                string mirrorSnapshots = mirrorRoot;
                if (!Directory.Exists(mirrorSnapshots)) return;
                Dictionary<string, string> journal = SaveBackups.RenameMap(backupRoot);
                List<string> localNames = SaveBackups.Profiles(backupRoot);
                Dictionary<string, BackupInfo> localLatest =
                    new Dictionary<string, BackupInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (string n in localNames)
                    localLatest[SaveBackups.SafeName(n)] = SaveBackups.Latest(backupRoot, n);

                foreach (string profileDir in Directory.GetDirectories(mirrorSnapshots))
                {
                    string folderName = Path.GetFileName(profileDir);
                    string pKey = SaveBackups.SafeName(folderName);
                    if (localLatest.ContainsKey(pKey)) continue;

                    string target = "";
                    string resolved = SaveBackups.ResolveRename(journal, folderName);
                    if (resolved.Length > 0)
                    {
                        foreach (string n in localNames)
                        {
                            if (string.Equals(SaveBackups.SafeName(n), SaveBackups.SafeName(resolved),
                                    StringComparison.OrdinalIgnoreCase)) { target = n; break; }
                        }
                    }
                    if (target.Length == 0)
                    {
                        BackupInfo mirrorLatest = SaveBackups.Read(
                            Path.Combine(mirrorSnapshots, folderName, SaveBackups.LatestName));
                        if (mirrorLatest != null && mirrorLatest.Stamp.Length > 0 &&
                            mirrorLatest.Created != DateTime.MinValue)
                        {
                            foreach (string n in localNames)
                            {
                                BackupInfo ll;
                                if (!localLatest.TryGetValue(SaveBackups.SafeName(n), out ll) || ll == null)
                                    continue;
                                if (string.Equals(ll.Stamp, mirrorLatest.Stamp, StringComparison.Ordinal) &&
                                    ll.Created.Ticks == mirrorLatest.Created.Ticks)
                                { target = n; break; }
                            }
                        }
                    }
                    if (target.Length == 0) continue;

                    string dst = Path.Combine(mirrorSnapshots, SaveBackups.SafeName(target));
                    try
                    {
                        if (!Directory.Exists(dst))
                        {
                            Directory.Move(profileDir, dst);
                            RewriteMirrorProfileIni(dst, target);
                        }
                        else
                        {
                            FileUtil.DeleteTreeSafe(profileDir);
                        }
                        SaveBackups.ClearRename(backupRoot, folderName);
                    }
                    catch { }
                }

                foreach (string key in new List<string>(journal.Keys))
                {
                    if (!Directory.Exists(Path.Combine(mirrorSnapshots, key)))
                        SaveBackups.ClearRename(backupRoot, key);
                }
            }
            catch { }
        }

        private static List<BackupInfo> ListCloudBackupsOAuth(AppConfig cfg)
        {
            return ListCloudBackupsOAuth(cfg, null, false);
        }

        private static List<BackupInfo> ListCloudBackupsOAuth(AppConfig cfg, string backupRoot, bool pruneLegacy)
        {
            List<BackupInfo> result = new List<BackupInfo>();
            string rootId = FindFolder(cfg, RootFolderName, "root");
            if (rootId.Length == 0) return result;
            Dictionary<string, FolderListing> cache =
                new Dictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase);
            FolderListing rootListing = LoadListing(cfg, rootId, cache);
            List<string> emptyProfileIds = new List<string>();
            foreach (KeyValuePair<string, string> profileEntry in rootListing.IdByName)
            {
                string mime;
                if (!rootListing.MimeByName.TryGetValue(profileEntry.Key, out mime) || mime != FolderMime) continue;
                string profileFolderName = profileEntry.Key;
                FolderListing profileListing = LoadListing(cfg, profileEntry.Value, cache);
                // A profile folder with nothing in it is residue of a deleted profile:
                // collect it for removal below (only on the managing listing path).
                if (pruneLegacy && profileListing.IdByName.Count == 0)
                    emptyProfileIds.Add(profileEntry.Value);
                foreach (KeyValuePair<string, string> snapEntry in profileListing.IdByName)
                {
                    string snapMime;
                    if (!profileListing.MimeByName.TryGetValue(snapEntry.Key, out snapMime) || snapMime != FolderMime) continue;
                    FolderListing snapListing = LoadListing(cfg, snapEntry.Value, cache);
                    string metaId;
                    if (!snapListing.IdByName.TryGetValue(SaveBackups.MetaName, out metaId)) continue;
                    string text;
                    try
                    {
                        text = ApiRequest(cfg, "GET",
                            "https://www.googleapis.com/drive/v3/files/" + Uri.EscapeDataString(metaId) + "?alt=media", null, null);
                    }
                    catch { continue; }
                    BackupInfo info = SaveBackups.ParseMeta(text, "");
                    if (info == null) continue;
                    // The Drive folder name is the cloud identity of the profile; a
                    // stale profile= inside backup.ini (e.g. after a rename that
                    // could not reach Drive) must not split the listing.
                    info.Profile = profileFolderName;
                    info.CloudOnly = true;
                    info.CloudId = snapEntry.Value;
                    info.CloudName = snapEntry.Key;
                    info.Dir = "";
                    result.Add(info);
                }
            }
            SortCloudBackups(result);
            if (pruneLegacy)
            {
                foreach (string emptyId in emptyProfileIds)
                {
                    try { DeleteRemoteTree(cfg, emptyId); }
                    catch (Exception ex) { LogCloud(ex); }
                }
                result = HealRenamedCloudProfiles(cfg, result, backupRoot, rootListing);
                result = PruneCloudLegacy(cfg, result, backupRoot);
            }
            return result;
        }

        /// <summary>
        /// Heals renamed-profile residue in Drive. A cloud profile folder whose name
        /// has no local profile is a rename leftover when (a) the rename journal maps
        /// it to a still-existing profile, or (b) its cloud "latest" is the exact same
        /// snapshot lineage (identical stamp AND creation time) as that profile's
        /// local latest — the same snapshot file under the old name, which a merely
        /// duplicated profile never produces (a duplicate gets a fresh snapshot).
        /// The old folder is renamed to the current name, or deleted bottom-up when
        /// the new-name folder already holds the snapshot. Runs only on the managing
        /// listing path; failures are logged and the entries stay listed.
        /// </summary>
        private static List<BackupInfo> HealRenamedCloudProfiles(AppConfig cfg, List<BackupInfo> result,
            string backupRoot, FolderListing rootListing)
        {
            try
            {
                if (result == null || string.IsNullOrEmpty(backupRoot) || rootListing == null)
                    return result;
                Dictionary<string, string> journal = SaveBackups.RenameMap(backupRoot);
                List<string> localNames = SaveBackups.Profiles(backupRoot);
                Dictionary<string, BackupInfo> localLatest =
                    new Dictionary<string, BackupInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (string n in localNames)
                    localLatest[SaveBackups.SafeName(n)] = SaveBackups.Latest(backupRoot, n);

                List<string> cloudFolders = new List<string>();
                foreach (KeyValuePair<string, string> e in rootListing.IdByName)
                {
                    string mime;
                    if (rootListing.MimeByName.TryGetValue(e.Key, out mime) && mime == FolderMime)
                        cloudFolders.Add(e.Key);
                }

                foreach (string folderName in cloudFolders)
                {
                    string pKey = SaveBackups.SafeName(folderName);
                    if (localLatest.ContainsKey(pKey)) continue;

                    string target = "";
                    string resolved = SaveBackups.ResolveRename(journal, folderName);
                    if (resolved.Length > 0)
                    {
                        foreach (string n in localNames)
                        {
                            if (string.Equals(SaveBackups.SafeName(n), SaveBackups.SafeName(resolved),
                                    StringComparison.OrdinalIgnoreCase)) { target = n; break; }
                        }
                    }
                    if (target.Length == 0)
                    {
                        BackupInfo cloudLatest = null;
                        foreach (BackupInfo info in result)
                        {
                            if (string.Equals(SaveBackups.SafeName(info.Profile), pKey,
                                    StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(SnapshotNameOf(info), SaveBackups.LatestName,
                                    StringComparison.OrdinalIgnoreCase))
                            { cloudLatest = info; break; }
                        }
                        if (cloudLatest != null && cloudLatest.Stamp.Length > 0 &&
                            cloudLatest.Created != DateTime.MinValue)
                        {
                            foreach (string n in localNames)
                            {
                                BackupInfo ll;
                                if (!localLatest.TryGetValue(SaveBackups.SafeName(n), out ll) || ll == null)
                                    continue;
                                if (string.Equals(ll.Stamp, cloudLatest.Stamp, StringComparison.Ordinal) &&
                                    ll.Created.Ticks == cloudLatest.Created.Ticks)
                                { target = n; break; }
                            }
                        }
                    }
                    if (target.Length == 0) continue;

                    string folderId;
                    if (!rootListing.IdByName.TryGetValue(folderName, out folderId) ||
                        string.IsNullOrEmpty(folderId)) continue;
                    bool targetExists = false;
                    foreach (string cf in cloudFolders)
                    {
                        if (string.Equals(SaveBackups.SafeName(cf), SaveBackups.SafeName(target),
                                StringComparison.OrdinalIgnoreCase)) { targetExists = true; break; }
                    }
                    try
                    {
                        if (!targetExists)
                        {
                            string escaped = target.Replace("\\", "\\\\").Replace("\"", "\\\"");
                            byte[] body = Encoding.UTF8.GetBytes("{\"name\":\"" + escaped + "\"}");
                            ApiRequest(cfg, "PATCH",
                                "https://www.googleapis.com/drive/v3/files/" + Uri.EscapeDataString(folderId),
                                body, "application/json");
                            foreach (BackupInfo info in result)
                            {
                                if (string.Equals(SaveBackups.SafeName(info.Profile), pKey,
                                        StringComparison.OrdinalIgnoreCase))
                                    info.Profile = target;
                            }
                        }
                        else
                        {
                            DeleteRemoteTree(cfg, folderId);
                            result.RemoveAll(delegate(BackupInfo b)
                            {
                                return string.Equals(SaveBackups.SafeName(b.Profile), pKey,
                                    StringComparison.OrdinalIgnoreCase);
                            });
                        }
                        SaveBackups.ClearRename(backupRoot, folderName);
                    }
                    catch (Exception ex) { LogCloud(ex); }
                }

                // Journal entries whose old folder is already gone were healed at
                // rename time (or the profile was never uploaded): forget them.
                foreach (string key in new List<string>(journal.Keys))
                {
                    bool present = false;
                    foreach (string cf in cloudFolders)
                    {
                        if (string.Equals(SaveBackups.SafeName(cf), key,
                                StringComparison.OrdinalIgnoreCase)) { present = true; break; }
                    }
                    if (!present) SaveBackups.ClearRename(backupRoot, key);
                }
                return result;
            }
            catch { return result; }
        }

        /// <summary>
        /// Cloud cleanup for the rolling model: permanently deletes legacy timestamped
        /// snapshot folders in Drive. A profile with a rolling "latest" (in Drive, or
        /// locally ready to upload) loses ALL its legacy folders; a cloud-only profile
        /// with no rolling copy anywhere keeps just its newest legacy snapshot (so a lone
        /// cloud backup is never auto-deleted) and loses the older duplicates. Returns
        /// the cleaned listing; failures are logged and the entry stays listed.
        /// </summary>
        private static List<BackupInfo> PruneCloudLegacy(AppConfig cfg, List<BackupInfo> result, string backupRoot)
        {
            try
            {
                HashSet<string> cleanProfiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> seenProfiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, BackupInfo> newestLegacyByProfile =
                    new Dictionary<string, BackupInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (BackupInfo info in result)
                {
                    string key = SaveBackups.SafeName(info.Profile);
                    seenProfiles.Add(key);
                    if (SaveBackups.IsRollingName(SnapshotNameOf(info))) cleanProfiles.Add(key);
                    else
                    {
                        BackupInfo current;
                        if (!newestLegacyByProfile.TryGetValue(key, out current) ||
                            info.Created.CompareTo(current.Created) > 0 ||
                            (info.Created == current.Created &&
                             string.Compare(SnapshotNameOf(info), SnapshotNameOf(current),
                                 StringComparison.OrdinalIgnoreCase) > 0))
                            newestLegacyByProfile[key] = info;
                    }
                }
                if (!string.IsNullOrEmpty(backupRoot))
                {
                    foreach (string key in seenProfiles)
                    {
                        BackupInfo local = SaveBackups.Latest(backupRoot, key);
                        if (local != null && local.IsLatest) cleanProfiles.Add(key);
                    }
                }

                List<BackupInfo> kept = new List<BackupInfo>();
                foreach (BackupInfo info in result)
                {
                    string key = SaveBackups.SafeName(info.Profile);
                    bool legacy = !SaveBackups.IsRollingName(SnapshotNameOf(info));
                    BackupInfo newestLegacy;
                    bool isNewestLegacy = newestLegacyByProfile.TryGetValue(key, out newestLegacy) &&
                                          object.ReferenceEquals(newestLegacy, info);
                    bool prune = legacy && !string.IsNullOrEmpty(info.CloudId) &&
                                 (cleanProfiles.Contains(key) || !isNewestLegacy);
                    if (prune)
                    {
                        try
                        {
                            DeleteRemoteTree(cfg, info.CloudId);
                        }
                        catch (Exception ex) { LogCloud(ex); kept.Add(info); }
                        continue;
                    }
                    kept.Add(info);
                }
                return kept;
            }
            catch { return result; }
        }

        private static void SortCloudBackups(List<BackupInfo> list)
        {
            list.Sort(delegate(BackupInfo a, BackupInfo b)
            {
                int byCreated = b.Created.CompareTo(a.Created);
                if (byCreated != 0) return byCreated;
                return string.Compare(b.CloudName ?? "", a.CloudName ?? "", StringComparison.OrdinalIgnoreCase);
            });
        }

        internal static bool IsSafeNameSegment(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 128) return false;
            if (value == "." || value == "..") return false;
            foreach (char c in value)
            {
                if (c == '/' || c == '\\') return false;
                if (Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0) return false;
            }
            return true;
        }

        private static string SnapshotNameOf(BackupInfo info)
        {
            if (info == null) return "";
            if (!string.IsNullOrEmpty(info.CloudName)) return info.CloudName;
            if (!string.IsNullOrEmpty(info.CloudDir)) return Path.GetFileName(info.CloudDir.TrimEnd('\\'));
            if (!string.IsNullOrEmpty(info.Dir)) return Path.GetFileName(info.Dir.TrimEnd('\\'));
            return "";
        }

        /// <summary>
        /// Brings one cloud snapshot into the local managed backup root (download/copy into
        /// a .partial folder, verified, then moved into place) and returns the local
        /// BackupInfo. Idempotent: if the same snapshot (same stamp) is already local,
        /// that copy is returned without touching the network/disk copy again. The cloud
        /// copy is never modified or deleted.
        /// </summary>
        public static BackupInfo ImportCloudSnapshot(AppConfig cfg, string backupRoot, BackupInfo cloud, Action<string> progress)
        {
            if (cfg == null) throw new CloudException("App settings are missing.");
            if (cloud == null) throw new CloudException("Choose a cloud backup to restore.");
            string profile = (cloud.Profile ?? "").Trim();
            if (profile.Length == 0) throw new CloudException("That cloud backup does not say which profile it belongs to.");
            string snapName = SnapshotNameOf(cloud);
            if (!IsSafeNameSegment(snapName))
                throw new CloudException("That cloud backup has an unsafe folder name and cannot be imported.");

            string profileRoot = SaveBackups.ProfileRoot(backupRoot, profile);
            Directory.CreateDirectory(profileRoot);

            string final = Path.Combine(profileRoot, snapName);
            BackupInfo existing = SaveBackups.Read(final);
            if (existing != null &&
                (string.IsNullOrEmpty(existing.Stamp) || string.IsNullOrEmpty(cloud.Stamp) ||
                 string.Equals(existing.Stamp, cloud.Stamp, StringComparison.Ordinal)))
            {
                SaveBackups.ClearDeleted(backupRoot, profile);
                return existing;
            }
            if (existing != null && !SaveBackups.IsRollingName(snapName))
            {
                // Same legacy folder name, different content (clock collision on another PC):
                // import beside it under a -c1/-c2 name instead of overwriting. Rolling
                // names ("latest"/"before-restore") are replaced in place below once the
                // downloaded copy is verified — there is only ever one of each.
                int suffix = 1;
                while (SaveBackups.Read(final) != null || Directory.Exists(final))
                {
                    suffix++;
                    final = Path.Combine(profileRoot, snapName + "-c" + suffix);
                }
            }

            string sourceDir = !string.IsNullOrEmpty(cloud.CloudDir) ? cloud.CloudDir
                : (!string.IsNullOrEmpty(cfg.CloudDrivePath)
                    ? Path.Combine(cfg.CloudDrivePath, RootFolderName, SaveBackups.SafeName(profile), snapName)
                    : "");

            string partial = final + ".partial";
            FileUtil.DeleteTreeSafe(partial);
            try
            {
                Directory.CreateDirectory(partial);
                if (!string.IsNullOrEmpty(sourceDir) && Directory.Exists(sourceDir))
                {
                    if (progress != null) progress("Copying \"" + profile + "\" backup from your Google Drive folder...");
                    FileUtil.CopyTree(sourceDir, partial,
                        delegate(string s)
                        {
                            if (progress != null) progress("Copying from Google Drive: " + s);
                        }, snapName);
                }
                else if (IsSignedIn(cfg) && !string.IsNullOrEmpty(cloud.CloudId))
                {
                    if (progress != null) progress("Downloading \"" + profile + "\" backup from Google Drive...");
                    DownloadFolder(cfg, cloud.CloudId, partial, progress, profile + "  ",
                        new Dictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase), 0);
                }
                else
                {
                    throw new CloudException("That cloud backup cannot be reached right now. " +
                        "Check that Google Drive is connected, then try again.");
                }

                BackupInfo imported = SaveBackups.Read(partial);
                if (imported == null)
                    throw new CloudException("The downloaded backup is incomplete (its backup.ini is missing or unreadable). Nothing was restored.");
                string partialSaves = Path.Combine(partial, "saves");
                if (Directory.Exists(partialSaves) && !FileUtil.ContainsFile(partialSaves))
                    throw new CloudException("The downloaded backup's saves folder is empty. Nothing was restored.");
                if (!string.IsNullOrEmpty(cloud.Stamp) && !string.IsNullOrEmpty(imported.Stamp) &&
                    !string.Equals(cloud.Stamp, imported.Stamp, StringComparison.Ordinal))
                    throw new CloudException("The downloaded backup does not match the cloud listing. Nothing was restored.");
                // Integrity gate before the downloaded copy may replace the local one:
                // a damaged cloud copy (partial sync, bit-rot) must never overwrite a
                // good local snapshot, let alone reach the profile.
                string integrityError;
                if (!SaveBackups.VerifyIntegrity(partial, out integrityError))
                    throw new CloudException("The downloaded backup failed its integrity check: " +
                        integrityError + ". Nothing was restored and your local backup was kept.");

                // Verified: a rolling snapshot replaces the previous copy in place.
                if (Directory.Exists(final)) FileUtil.DeleteTreeSafe(final);
                Directory.Move(partial, final);
                BackupInfo local = SaveBackups.Read(final);
                if (local == null)
                {
                    imported.Dir = final;
                    local = imported;
                }
                local.CloudOnly = false;
                // Explicit user restore: this content is wanted locally again, so any
                // deleted-backup tombstone for it is lifted (otherwise migration
                // could later treat the imported copy as resurrected deleted content).
                SaveBackups.ClearDeleted(backupRoot, profile);
                return local;
            }
            catch
            {
                try { FileUtil.DeleteTreeSafe(partial); } catch { }
                throw;
            }
        }

        // Internal (not private) so the matching rules are unit-tested directly.
        internal static bool SameCloudSnapshot(BackupInfo a, BackupInfo b)
        {
            if (a == null || b == null) return false;
            if (!string.Equals(SaveBackups.SafeName(a.Profile), SaveBackups.SafeName(b.Profile),
                    StringComparison.OrdinalIgnoreCase)) return false;
            // Name identity first: the rolling "latest"/"before-restore" keep one folder
            // name while their content (stamp) changes with every backup. Matching by
            // stamp alone would miss the cloud copy after an update and leave it in Drive
            // to resurrect a deleted backup. Within a profile the folder name IS the
            // snapshot identity (legacy timestamp names are unique per snapshot too).
            string an = SnapshotNameOf(a);
            string bn = SnapshotNameOf(b);
            if (an.Length > 0 && bn.Length > 0)
                return string.Equals(an, bn, StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(a.Stamp) && !string.IsNullOrEmpty(b.Stamp))
                return string.Equals(a.Stamp, b.Stamp, StringComparison.Ordinal);
            return false;
        }

        private static void PruneEmptyMirrorProfile(AppConfig cfg, string profile)
        {
            try
            {
                string dir = Path.Combine(cfg.CloudDrivePath, RootFolderName, SaveBackups.SafeName(profile));
                if (!Directory.Exists(dir)) return;
                if (Directory.GetFileSystemEntries(dir).Length == 0) FileUtil.DeleteTreeSafe(dir);
            }
            catch { }
        }

        /// <summary>
        /// Raw (name, id) pairs of every snapshot folder a profile holds in Drive,
        /// straight from the folder listings — no backup.ini download involved, so a
        /// snapshot whose metadata fails to download is still found (and deletable).
        /// </summary>
        /// <summary>Drive folder id of one profile's folder inside the app root, or "".</summary>
        private static string RemoteProfileFolderId(AppConfig cfg, string profile)
        {
            string rootId = FindFolder(cfg, RootFolderName, "root");
            if (rootId.Length == 0) return "";
            FolderListing rootListing = LoadListing(cfg, rootId,
                new Dictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase));
            foreach (KeyValuePair<string, string> entry in rootListing.IdByName)
            {
                string mime;
                if (!rootListing.MimeByName.TryGetValue(entry.Key, out mime) || mime != FolderMime) continue;
                if (string.Equals(SaveBackups.SafeName(entry.Key), SaveBackups.SafeName(profile),
                        StringComparison.OrdinalIgnoreCase))
                    return entry.Value;
            }
            return "";
        }

        /// <summary>
        /// Removes a profile's own folder from Drive once it holds nothing (its last
        /// snapshot was deleted). Deleting a profile's backups is equivalent to deleting
        /// the profile from the cloud: no folder may be left behind. Best effort —
        /// failures are logged; the next listing's garbage collection retries.
        /// </summary>
        private static void DeleteEmptyRemoteProfileFolder(AppConfig cfg, string profile)
        {
            try
            {
                string profileId = RemoteProfileFolderId(cfg, profile);
                if (profileId.Length == 0) return;
                FolderListing listing = LoadListing(cfg, profileId,
                    new Dictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase));
                if (listing.IdByName.Count > 0) return;
                DeleteRemoteTree(cfg, profileId);
            }
            catch (Exception ex) { LogCloud(ex); }
        }

        private static List<KeyValuePair<string, string>> RemoteSnapshotEntries(AppConfig cfg, string profile)
        {
            List<KeyValuePair<string, string>> result = new List<KeyValuePair<string, string>>();
            string profileId = RemoteProfileFolderId(cfg, profile);
            if (profileId.Length == 0) return result;
            FolderListing profileListing = LoadListing(cfg, profileId,
                new Dictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase));
            foreach (KeyValuePair<string, string> entry in profileListing.IdByName)
            {
                string mime;
                if (!profileListing.MimeByName.TryGetValue(entry.Key, out mime) || mime != FolderMime) continue;
                result.Add(entry);
            }
            return result;
        }

        /// <summary>
        /// Deletes one snapshot's copy from the cloud (Drive-folder mirror folder, or the
        /// Drive folder via the API in OAuth mode). Accepts a local or cloud-only
        /// BackupInfo. Returns how many cloud snapshot folders were removed (0 when the
        /// profile has no matching cloud copy). Deleting the rolling "latest" also purges
        /// the same profile's legacy timestamped cloud folders — earlier incarnations of
        /// the same rolling snapshot — so a deleted backup can never resurrect from Drive.
        /// Throws when a matching cloud copy exists but cannot be deleted, so callers can
        /// keep the local copy intact for a retry.
        /// </summary>
        public static int DeleteCloudSnapshot(AppConfig cfg, BackupInfo snapshot)
        {
            if (cfg == null || snapshot == null) return 0;
            string profile = (snapshot.Profile ?? "").Trim();
            string name = SnapshotNameOf(snapshot);
            if (profile.Length == 0 || !IsSafeNameSegment(name))
                throw new CloudException("That backup has an unsafe name and cannot be deleted from the cloud.");
            bool isLatest = string.Equals(name, SaveBackups.LatestName, StringComparison.OrdinalIgnoreCase);

            if (IsSignedIn(cfg))
            {
                int removed = 0;
                foreach (KeyValuePair<string, string> entry in RemoteSnapshotEntries(cfg, profile))
                {
                    bool match = string.Equals(entry.Key, name, StringComparison.OrdinalIgnoreCase);
                    bool legacyDuplicate = isLatest && !SaveBackups.IsRollingName(entry.Key);
                    if (!match && !legacyDuplicate) continue;
                    DeleteRemoteTree(cfg, entry.Value);
                    removed++;
                }
                // Last snapshot gone -> the profile folder goes too, leaving nothing behind.
                DeleteEmptyRemoteProfileFolder(cfg, profile);
                return removed;
            }

            if (!string.IsNullOrEmpty(cfg.CloudDrivePath))
            {
                string profileRoot = Path.GetFullPath(Path.Combine(
                    cfg.CloudDrivePath, RootFolderName, SaveBackups.SafeName(profile))).TrimEnd('\\');
                string path = !string.IsNullOrEmpty(snapshot.CloudDir)
                    ? snapshot.CloudDir
                    : Path.Combine(profileRoot, name);
                string full = Path.GetFullPath(path).TrimEnd('\\');
                if (!string.Equals(Path.GetFileName(full), name, StringComparison.OrdinalIgnoreCase) ||
                    !(full + "\\").StartsWith(profileRoot + "\\", StringComparison.OrdinalIgnoreCase))
                    throw new CloudException("Refusing to delete a cloud folder outside the SaveDeck Backups folder.");
                int removed = 0;
                if (Directory.Exists(full))
                {
                    FileUtil.DeleteTreeSafe(full);
                    removed++;
                }
                if (isLatest && Directory.Exists(profileRoot))
                {
                    foreach (string dir in Directory.GetDirectories(profileRoot))
                    {
                        string snapName = Path.GetFileName(dir);
                        if (SaveBackups.IsRollingName(snapName)) continue;
                        if (snapName.EndsWith(".partial", StringComparison.OrdinalIgnoreCase) ||
                            snapName.EndsWith(".__old", StringComparison.OrdinalIgnoreCase)) continue;
                        FileUtil.DeleteTreeSafe(dir);
                        removed++;
                    }
                }
                PruneEmptyMirrorProfile(cfg, profile);
                return removed;
            }
            return 0;
        }

        /// <summary>Deletes every cloud copy held for one profile. Returns how many snapshots were removed.</summary>
        public static int DeleteAllCloudSnapshots(AppConfig cfg, string profile)
        {
            if (cfg == null || string.IsNullOrEmpty(profile)) return 0;
            if (IsSignedIn(cfg))
            {
                // Raw folder entries (not the parsed listing) so snapshots whose
                // backup.ini cannot be downloaded are still deleted. A failure throws,
                // leaving the rest for a retry instead of reporting a false success.
                int removed = 0;
                foreach (KeyValuePair<string, string> entry in RemoteSnapshotEntries(cfg, profile))
                {
                    DeleteRemoteTree(cfg, entry.Value);
                    removed++;
                }
                // Deleting a profile's backups deletes the profile from the cloud:
                // remove its folder too once the last snapshot is gone.
                DeleteEmptyRemoteProfileFolder(cfg, profile);
                return removed;
            }
            if (!string.IsNullOrEmpty(cfg.CloudDrivePath))
            {
                string dir = Path.Combine(cfg.CloudDrivePath, RootFolderName, SaveBackups.SafeName(profile));
                if (!Directory.Exists(dir)) return 0;
                int removed = 0;
                foreach (string snap in Directory.GetDirectories(dir))
                    if (!Path.GetFileName(snap).EndsWith(".partial", StringComparison.OrdinalIgnoreCase)) removed++;
                FileUtil.DeleteTreeSafe(dir);
                return removed;
            }
            return 0;
        }

        // ------------------------------------------------------------------
        // External-drive mirror: a second, plain folder copy of the managed
        // local backups on a removable/external drive (e.g. E:\SaveDeck
        // Backups\snapshots\...). Same structure as the local backup root, so
        // recovery after losing Documents is just copying the folder back.
        // ------------------------------------------------------------------

        private static string DriveRootOf(string path)
        {
            try { return (Path.GetPathRoot(Path.GetFullPath(path)) ?? "").TrimEnd('\\') + "\\"; }
            catch { return ""; }
        }

        private static bool SameDriveRoot(string a, string b)
        {
            return string.Equals((a ?? "").TrimEnd('\\'), (b ?? "").TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Ready drives worth offering as a backup mirror: removable and fixed drives,
        /// excluding the system drive and the drive that already holds the local
        /// backups, plus network/optical drives. Removable drives first, then most
        /// free space.
        /// </summary>
        public static List<ExternalDriveInfo> DetectExternalDrives(string backupRoot)
        {
            List<ExternalDriveInfo> results = new List<ExternalDriveInfo>();
            string systemRoot = DriveRootOf(Environment.SystemDirectory);
            string backupRootDrive = "";
            if (!string.IsNullOrEmpty(backupRoot)) backupRootDrive = DriveRootOf(backupRoot);
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch { return results; }
            foreach (DriveInfo d in drives)
            {
                try
                {
                    if (d.DriveType == DriveType.Network || d.DriveType == DriveType.CDRom ||
                        d.DriveType == DriveType.Unknown) continue;
                    if (!d.IsReady) continue;
                    string root = (d.Name ?? "").TrimEnd('\\') + "\\";
                    if (root.Length < 3) continue;
                    if (SameDriveRoot(root, systemRoot)) continue;
                    if (backupRootDrive.Length > 0 && SameDriveRoot(root, backupRootDrive)) continue;
                    ExternalDriveInfo info = new ExternalDriveInfo();
                    info.Root = root;
                    info.Type = d.DriveType;
                    info.FreeBytes = d.AvailableFreeSpace;
                    info.TotalBytes = d.TotalSize;
                    try { info.Label = d.VolumeLabel ?? ""; } catch { }
                    results.Add(info);
                }
                catch { }
            }
            results.Sort(delegate(ExternalDriveInfo a, ExternalDriveInfo b)
            {
                bool ar = a.Type == DriveType.Removable;
                bool br = b.Type == DriveType.Removable;
                if (ar != br) return ar ? -1 : 1;
                return b.FreeBytes.CompareTo(a.FreeBytes);
            });
            return results;
        }

        /// <summary>Bytes the local managed snapshots currently occupy.</summary>
        public static long LocalBackupsBytes(string backupRoot)
        {
            return FileUtil.DirectorySize(SaveBackups.SnapshotsRoot(backupRoot));
        }

        /// <summary>Free space a mirror drive should have: the backups plus a safety margin.</summary>
        public static long ExternalSpaceNeeded(string backupRoot)
        {
            long bytes = LocalBackupsBytes(backupRoot);
            long margin = bytes / 20;
            if (margin < 5L * 1024L * 1024L) margin = 5L * 1024L * 1024L;
            return bytes + margin;
        }

        /// <summary>The preferred external drive with enough free space, or null.</summary>
        public static ExternalDriveInfo BestExternalDrive(string backupRoot, long neededBytes)
        {
            foreach (ExternalDriveInfo d in DetectExternalDrives(backupRoot))
                if (d.FreeBytes >= neededBytes) return d;
            return null;
        }

        /// <summary>The preferred external drive regardless of space, or null.</summary>
        public static ExternalDriveInfo FirstExternalDrive(string backupRoot)
        {
            List<ExternalDriveInfo> all = DetectExternalDrives(backupRoot);
            return all.Count > 0 ? all[0] : null;
        }

        /// <summary>
        /// Finds an existing SaveDeck mirror folder on any candidate drive (e.g. after
        /// the USB stick came back with a different drive letter). Null when none.
        /// </summary>
        public static string FindExistingExternalMirror(string backupRoot)
        {
            foreach (ExternalDriveInfo d in DetectExternalDrives(backupRoot))
            {
                try
                {
                    string cand = Path.Combine(d.Root, RootFolderName);
                    if (Directory.Exists(SaveBackups.SnapshotsRoot(cand))) return cand;
                }
                catch { }
            }
            return null;
        }

        private static string ValidateExternalMirror(AppConfig cfg, string backupRoot)
        {
            if (cfg == null || string.IsNullOrEmpty(cfg.ExternalMirrorPath))
                throw new CloudException("No external drive folder is set up.");
            string mirror;
            try { mirror = Path.GetFullPath(cfg.ExternalMirrorPath).TrimEnd('\\'); }
            catch { throw new CloudException("The external backup folder path is invalid."); }
            if (!Path.IsPathRooted(mirror) ||
                !string.Equals(Path.GetFileName(mirror), RootFolderName, StringComparison.OrdinalIgnoreCase))
                throw new CloudException("The external backup folder must be named \"" + RootFolderName + "\".");
            string localRoot = "";
            try { localRoot = Path.GetFullPath(backupRoot).TrimEnd('\\'); } catch { }
            if (localRoot.Length > 0 &&
                (string.Equals(mirror, localRoot, StringComparison.OrdinalIgnoreCase) ||
                 (mirror + "\\").StartsWith(localRoot + "\\", StringComparison.OrdinalIgnoreCase) ||
                 (localRoot + "\\").StartsWith(mirror + "\\", StringComparison.OrdinalIgnoreCase)))
                throw new CloudException("The external backup folder overlaps the local backups folder. Nothing was synced.");
            string driveRoot = DriveRootOf(mirror);
            if (driveRoot.Length == 0 || !Directory.Exists(driveRoot))
                throw new CloudException("The external drive is not connected (" + driveRoot + ").");
            return mirror;
        }

        /// <summary>True when a mirror is configured and its drive/folder is present.</summary>
        public static bool ExternalMirrorConnected(AppConfig cfg, string backupRoot)
        {
            try
            {
                if (cfg == null || string.IsNullOrEmpty(cfg.ExternalMirrorPath)) return false;
                return Directory.Exists(ValidateExternalMirror(cfg, backupRoot));
            }
            catch { return false; }
        }

        private static Dictionary<string, string> MapSnapshotDirs(string snapshotsRoot)
        {
            return MapSnapshotDirs(snapshotsRoot, false);
        }

        private static Dictionary<string, string> MapSnapshotDirs(string snapshotsRoot, bool includeQuarantine)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!Directory.Exists(snapshotsRoot)) return map;
                foreach (string profileDir in Directory.GetDirectories(snapshotsRoot))
                {
                    string profile = Path.GetFileName(profileDir);
                    if (profile.StartsWith(".")) continue;
                    foreach (string snapDir in Directory.GetDirectories(profileDir))
                    {
                        string snap = Path.GetFileName(snapDir);
                        if (snap.StartsWith(".") || snap.EndsWith(".partial", StringComparison.OrdinalIgnoreCase) ||
                            snap.EndsWith(".__old", StringComparison.OrdinalIgnoreCase)) continue;
                        // Quarantined candidates never sync: excluded from the local map so
                        // they are never copied; the mirror map includes them so a stray
                        // mirror copy is reconciled away as mirror-only.
                        if (!includeQuarantine &&
                            string.Equals(snap, SaveBackups.QuarantineName, StringComparison.OrdinalIgnoreCase))
                            continue;
                        map[profile + "\\" + snap] = snapDir;
                    }
                }
            }
            catch { }
            return map;
        }

        /// <summary>How many snapshots the external mirror currently holds (0 when absent).</summary>
        public static int CountExternalSnapshots(AppConfig cfg)
        {
            try
            {
                if (cfg == null || string.IsNullOrEmpty(cfg.ExternalMirrorPath)) return 0;
                return MapSnapshotDirs(SaveBackups.SnapshotsRoot(cfg.ExternalMirrorPath)).Count;
            }
            catch { return 0; }
        }

        /// <summary>How many managed local snapshots exist.</summary>
        public static int CountLocalSnapshots(string backupRoot)
        {
            return MapSnapshotDirs(SaveBackups.SnapshotsRoot(backupRoot)).Count;
        }

        private static bool SameSnapshotStamp(string localDir, string mirrorDir)
        {
            string localStamp = ReadStamp(Path.Combine(localDir, SaveBackups.MetaName));
            if (localStamp.Length == 0) return false;
            return string.Equals(localStamp,
                ReadStamp(Path.Combine(mirrorDir, SaveBackups.MetaName)), StringComparison.Ordinal);
        }

        /// <summary>
        /// Reconciles the external mirror with the local managed backups, by snapshot
        /// folder name + stamp: missing or changed snapshots are copied (via a .partial
        /// folder, verified by backup.ini, then swapped in), mirror-only snapshots
        /// (deleted locally) are removed. The rolling "latest" changes content under the
        /// same folder name, so the stamp — not just the name — decides whether a copy
        /// is already current.
        /// </summary>
        public static ExternalSyncResult SyncExternalMirror(AppConfig cfg, string backupRoot, Action<string> progress)
        {
            string mirror = ValidateExternalMirror(cfg, backupRoot);
            string mirrorSnapshots = SaveBackups.SnapshotsRoot(mirror);
            Directory.CreateDirectory(mirrorSnapshots);

            Dictionary<string, string> local = MapSnapshotDirs(SaveBackups.SnapshotsRoot(backupRoot));
            Dictionary<string, string> existing = MapSnapshotDirs(mirrorSnapshots, true);

            ExternalSyncResult result = new ExternalSyncResult();
            result.Total = local.Count;

            foreach (KeyValuePair<string, string> entry in local)
            {
                // Deleted-backup tombstone vs. retained local snapshot: a deliberately
                // deleted backup has no local copy, so it never appears in this map
                // (and any mirror-only copy is removed below). When a local "latest"
                // DOES exist with a tombstoned stamp, the content was retained — a
                // duplicate renamed onto a name whose earlier incarnation deleted the
                // identical saves, or a manually restored snapshot folder. The
                // tombstone is stale: clear it and mirror the retained snapshot like
                // any other, instead of deleting its external copy while the local
                // and cloud copies stay.
                string[] keyParts = entry.Key.Split('\\');
                if (keyParts.Length == 2 &&
                    string.Equals(keyParts[1], SaveBackups.LatestName, StringComparison.OrdinalIgnoreCase))
                {
                    BackupInfo localInfo = SaveBackups.Read(entry.Value);
                    if (localInfo != null && SaveBackups.IsDeletedSuppressed(
                            backupRoot, keyParts[0], localInfo.Stamp))
                        SaveBackups.ClearDeleted(backupRoot, keyParts[0]);
                }
                string existingDir;
                if (existing.TryGetValue(entry.Key, out existingDir) &&
                    SameSnapshotStamp(entry.Value, existingDir)) continue;
                string dest = Path.Combine(mirrorSnapshots, entry.Key);
                string tmp = dest + ".partial";
                try
                {
                    if (progress != null) progress("External copy: " + entry.Key.Replace('\\', ' ') + "...");
                    if (Directory.Exists(tmp)) FileUtil.DeleteTreeSafe(tmp);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    FileUtil.CopyTree(entry.Value, tmp, progress, "backup");
                    if (!File.Exists(Path.Combine(tmp, SaveBackups.MetaName)))
                    {
                        FileUtil.DeleteTreeSafe(tmp);
                        throw new CloudException("The backup \"" + entry.Key +
                            "\" could not be copied to the external drive (incomplete). Nothing else was changed.");
                    }
                    // Re-verify the source still exists right before swapping in: if the
                    // user deleted this backup while the copy was being made, the
                    // mirror copy must not appear after the delete.
                    if (!Directory.Exists(entry.Value))
                    {
                        FileUtil.DeleteTreeSafe(tmp);
                        continue;
                    }
                    // Verified copy ready: replace any older mirror copy of this snapshot.
                    if (Directory.Exists(dest)) FileUtil.DeleteTreeSafe(dest);
                    Directory.Move(tmp, dest);
                    result.Copied++;
                }
                catch (CloudException) { throw; }
                catch (Exception ex)
                {
                    try { if (Directory.Exists(tmp)) FileUtil.DeleteTreeSafe(tmp); } catch { }
                    throw new CloudException("Copying to the external drive failed (" + ex.Message + ").");
                }
            }

            foreach (KeyValuePair<string, string> entry in existing)
            {
                if (local.ContainsKey(entry.Key)) continue;
                FileUtil.DeleteTreeSafe(entry.Value);
                result.Removed++;
            }

            // Tidy: drop leftover .partial folders and empty profile folders.
            try
            {
                foreach (string profileDir in Directory.GetDirectories(mirrorSnapshots))
                {
                    foreach (string snapDir in Directory.GetDirectories(profileDir))
                        if (Path.GetFileName(snapDir).EndsWith(".partial", StringComparison.OrdinalIgnoreCase))
                            FileUtil.DeleteTreeSafe(snapDir);
                    if (Directory.Exists(profileDir) &&
                        Directory.GetDirectories(profileDir).Length == 0 &&
                        Directory.GetFiles(profileDir).Length == 0)
                        FileUtil.DeleteTreeSafe(profileDir);
                }
            }
            catch { }
            return result;
        }

        /// <summary>Fire-and-forget external sync after a new local snapshot; failures go to cloud.log.</summary>
        public static void EnqueueExternalSync(AppConfig cfg, string backupRoot)
        {
            if (cfg == null || string.IsNullOrEmpty(cfg.ExternalMirrorPath)) return;
            try
            {
                if (!Directory.Exists(Path.GetFullPath(cfg.ExternalMirrorPath))) return;
            }
            catch { return; }
            if (Interlocked.Exchange(ref externalSyncQueued, 1) == 1) return;
            AppConfig snapshotCfg = cfg;
            string snapshotRoot = backupRoot;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { SyncExternalMirror(snapshotCfg, snapshotRoot, null); }
                catch (Exception ex) { LogCloud(ex); }
                finally { Interlocked.Exchange(ref externalSyncQueued, 0); }
            });
        }

        /// <summary>
        /// Removes one snapshot's copy from the external mirror (best effort for the
        /// delete flow: a disconnected read-only drive is reconciled by the next sync).
        /// Returns 1 when a copy was deleted, otherwise 0.
        /// </summary>
        public static int DeleteExternalSnapshot(AppConfig cfg, BackupInfo snapshot)
        {
            try
            {
                if (cfg == null || snapshot == null || string.IsNullOrEmpty(cfg.ExternalMirrorPath)) return 0;
                string profile = (snapshot.Profile ?? "").Trim();
                string name = SnapshotNameOf(snapshot);
                if (profile.Length == 0 || !IsSafeNameSegment(name)) return 0;
                string mirror = Path.GetFullPath(cfg.ExternalMirrorPath).TrimEnd('\\');
                string snapshots = Path.GetFullPath(SaveBackups.SnapshotsRoot(mirror)).TrimEnd('\\');
                string dest = Path.GetFullPath(Path.Combine(snapshots, SaveBackups.SafeName(profile), name)).TrimEnd('\\');
                if (!(dest + "\\").StartsWith(snapshots + "\\", StringComparison.OrdinalIgnoreCase)) return 0;
                if (!Directory.Exists(dest)) return 0;
                FileUtil.DeleteTreeSafe(dest);
                try
                {
                    string profDir = Path.GetDirectoryName(dest);
                    if (Directory.Exists(profDir) && Directory.GetFileSystemEntries(profDir).Length == 0)
                        FileUtil.DeleteTreeSafe(profDir);
                }
                catch { }
                return 1;
            }
            catch { return 0; }
        }

        /// <summary>Removes a profile's whole folder from the external mirror. Returns snapshots removed.</summary>
        public static int DeleteAllExternalSnapshots(AppConfig cfg, string profile)
        {
            try
            {
                if (cfg == null || string.IsNullOrEmpty(cfg.ExternalMirrorPath) || string.IsNullOrEmpty(profile)) return 0;
                string profDir = Path.Combine(SaveBackups.SnapshotsRoot(cfg.ExternalMirrorPath), SaveBackups.SafeName(profile));
                if (!Directory.Exists(profDir)) return 0;
                int removed = 0;
                foreach (string snap in Directory.GetDirectories(profDir))
                    if (!Path.GetFileName(snap).EndsWith(".partial", StringComparison.OrdinalIgnoreCase)) removed++;
                FileUtil.DeleteTreeSafe(profDir);
                return removed;
            }
            catch { return 0; }
        }

        // ---- Profile rename propagation ----
        // Renaming a profile renames its backup identity in every store. Each helper
        // is best effort: an unreachable store is left for the rename journal +
        // listing-time heal (see SaveBackups.RecordRename).

        private static void RewriteMirrorProfileIni(string profileDir, string newName)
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

        private static bool MoveMirrorProfileDir(string snapshotsRoot, string oldName, string newName)
        {
            try
            {
                if (string.IsNullOrEmpty(snapshotsRoot) || !Directory.Exists(snapshotsRoot))
                    return false;
                string src = Path.Combine(snapshotsRoot, SaveBackups.SafeName(oldName));
                string dst = Path.Combine(snapshotsRoot, SaveBackups.SafeName(newName));
                if (!Directory.Exists(src)) return false;
                if (string.Equals(SaveBackups.SafeName(oldName), SaveBackups.SafeName(newName),
                        StringComparison.OrdinalIgnoreCase))
                {
                    RewriteMirrorProfileIni(src, newName);
                    return true;
                }
                if (Directory.Exists(dst))
                {
                    // Replace only an empty shell (no snapshot metadata inside).
                    bool shell = true;
                    foreach (string snap in Directory.GetDirectories(dst))
                    {
                        if (File.Exists(Path.Combine(snap, SaveBackups.MetaName))) { shell = false; break; }
                    }
                    if (!shell) return false;
                    FileUtil.DeleteTreeSafe(dst);
                }
                Directory.Move(src, dst);
                RewriteMirrorProfileIni(dst, newName);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Renames one profile's folder on the external mirror (best effort).</summary>
        public static void RenameExternalProfile(AppConfig cfg, string oldName, string newName)
        {
            try
            {
                if (cfg == null || string.IsNullOrEmpty(cfg.ExternalMirrorPath)) return;
                string snapshots = SaveBackups.SnapshotsRoot(
                    Path.GetFullPath(cfg.ExternalMirrorPath).TrimEnd('\\'));
                MoveMirrorProfileDir(snapshots, oldName, newName);
            }
            catch (Exception ex) { LogCloud(ex); }
        }

        /// <summary>Renames one profile's folder in the Drive-folder mirror (best effort).
        /// Mirror layout: profile folders sit directly under the root folder.</summary>
        public static void RenameLocalMirrorProfile(AppConfig cfg, string oldName, string newName)
        {
            try
            {
                if (cfg == null || string.IsNullOrEmpty(cfg.CloudDrivePath)) return;
                string root = Path.Combine(cfg.CloudDrivePath, RootFolderName);
                MoveMirrorProfileDir(root, oldName, newName);
            }
            catch (Exception ex) { LogCloud(ex); }
        }

        /// <summary>
        /// Renames one profile's folder in Drive (API). Best effort: when the new-name
        /// folder already exists the old one is left for the listing-time heal (which
        /// deletes it when it is the same rolling snapshot under the old name).
        /// </summary>
        public static void RenameCloudProfile(AppConfig cfg, string oldName, string newName)
        {
            try
            {
                if (cfg == null || !IsSignedIn(cfg)) return;
                bool caseOnly = string.Equals(SaveBackups.SafeName(oldName),
                    SaveBackups.SafeName(newName), StringComparison.OrdinalIgnoreCase);
                if (!caseOnly && RemoteProfileFolderId(cfg, newName).Length > 0) return;
                string id = RemoteProfileFolderId(cfg, oldName);
                if (id.Length == 0) return;
                string escaped = (newName ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
                byte[] body = Encoding.UTF8.GetBytes("{\"name\":\"" + escaped + "\"}");
                ApiRequest(cfg, "PATCH",
                    "https://www.googleapis.com/drive/v3/files/" + Uri.EscapeDataString(id),
                    body, "application/json");
            }
            catch (Exception ex) { LogCloud(ex); }
        }

        /// <summary>
        /// Re-labels cloud-list entries that were fetched BEFORE a profile rename
        /// (the OAuth listing is cached for the Backups page's lifetime): an entry
        /// still carrying the old name is the same snapshot under its new identity,
        /// not a second "cloud-only" profile. Applied only when the old name no
        /// longer exists live/locally and the resolved name does (a reused old
        /// name keeps its own entries). Display identity only — the next managing
        /// listing still heals the actual Drive folder and clears the journal.
        /// </summary>
        public static void ApplyRenameJournal(List<BackupInfo> cloud, string backupRoot,
            IEnumerable<string> currentNames)
        {
            if (cloud == null || cloud.Count == 0 || string.IsNullOrEmpty(backupRoot)) return;
            try
            {
                Dictionary<string, string> journal = SaveBackups.RenameMap(backupRoot);
                if (journal.Count == 0) return;
                HashSet<string> current = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (currentNames != null)
                {
                    foreach (string n in currentNames)
                    {
                        if (string.IsNullOrEmpty(n)) continue;
                        current.Add(n.Trim());
                        current.Add(SaveBackups.SafeName(n));
                    }
                }
                foreach (BackupInfo info in cloud)
                {
                    if (info == null || string.IsNullOrEmpty(info.Profile)) continue;
                    string resolved = SaveBackups.ResolveRename(journal, info.Profile);
                    if (resolved.Length == 0 ||
                        string.Equals(resolved, info.Profile, StringComparison.OrdinalIgnoreCase)) continue;
                    if (current.Contains(info.Profile.Trim()) ||
                        current.Contains(SaveBackups.SafeName(info.Profile))) continue;
                    if (!current.Contains(resolved.Trim()) &&
                        !current.Contains(SaveBackups.SafeName(resolved))) continue;
                    info.Profile = resolved;
                }
            }
            catch { }
        }

        /// <summary>True when the rename journal would re-label any entry of this
        /// (possibly cached) cloud listing — i.e. the cache predates a rename.</summary>
        public static bool RenameJournalAffects(List<BackupInfo> cloud, string backupRoot)
        {
            if (cloud == null || cloud.Count == 0 || string.IsNullOrEmpty(backupRoot)) return false;
            try
            {
                Dictionary<string, string> journal = SaveBackups.RenameMap(backupRoot);
                if (journal.Count == 0) return false;
                foreach (BackupInfo info in cloud)
                {
                    if (info == null || string.IsNullOrEmpty(info.Profile)) continue;
                    string resolved = SaveBackups.ResolveRename(journal, info.Profile);
                    if (resolved.Length > 0 &&
                        !string.Equals(resolved, info.Profile, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static void DownloadFolder(AppConfig cfg, string folderId, string destDir,
            Action<string> progress, string prefix,
            Dictionary<string, FolderListing> cache, int depth)
        {
            if (depth > 32) throw new CloudException("That cloud backup folder is nested too deeply.");
            Directory.CreateDirectory(destDir);
            FolderListing listing = LoadListing(cfg, folderId, cache);
            List<string> names = new List<string>(listing.IdByName.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
            {
                if (!IsSafeNameSegment(name))
                    throw new CloudException("That cloud backup contains an unsafe file name (\"" + name + "\").");
                string id = listing.IdByName[name];
                string mime;
                listing.MimeByName.TryGetValue(name, out mime);
                if (mime == FolderMime)
                {
                    DownloadFolder(cfg, id, Path.Combine(destDir, name), progress, prefix + name + "\\", cache, depth + 1);
                }
                else
                {
                    if (progress != null) progress(prefix + name);
                    ApiDownloadToFile(cfg, id, Path.Combine(destDir, name));
                }
            }
        }

        private static void ApiDownloadToFile(AppConfig cfg, string fileId, string destPath)
        {
            bool tokenRefreshed = false;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(
                        "https://www.googleapis.com/drive/v3/files/" + Uri.EscapeDataString(fileId) + "?alt=media");
                    req.Method = "GET";
                    req.UserAgent = "SaveDeck/" + AppPaths.AppVersion;
                    req.Timeout = 180000;
                    req.Headers["Authorization"] = "Bearer " + AccessToken(cfg);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream src = resp.GetResponseStream())
                    using (FileStream dst = new FileStream(destPath, FileMode.Create, FileAccess.Write))
                    {
                        byte[] buffer = new byte[65536];
                        int read;
                        while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
                            dst.Write(buffer, 0, read);
                    }
                    return;
                }
                catch (WebException we)
                {
                    int status = we.Response == null ? 0 : (int)((HttpWebResponse)we.Response).StatusCode;
                    if (status == 401 && !tokenRefreshed)
                    {
                        tokenRefreshed = true;
                        lock (tokenLock) { accessToken = ""; accessExpiry = DateTime.MinValue; }
                        continue;
                    }
                    if (IsTransientHttp(status) && attempt < 3)
                    {
                        Thread.Sleep(700 * (attempt + 1));
                        continue;
                    }
                    string detail = ReadErrorBody(we);
                    throw new CloudException("Download failed (" + status + ")" + (detail.Length > 0 ? ": " + detail : "."));
                }
                catch (IOException ex)
                {
                    // Connection dropped mid-download; restart the file from scratch.
                    if (attempt < 3)
                    {
                        Thread.Sleep(700 * (attempt + 1));
                        continue;
                    }
                    throw new CloudException("Download failed: " + ex.Message);
                }
            }
            throw new CloudException("Download failed.");
        }

        /// <summary>Fire-and-forget folder mirror after a new local snapshot; failures go to cloud.log.</summary>
        public static void EnqueueLocalMirror(AppConfig cfg, BackupInfo info)
        {
            if (cfg == null || !cfg.CloudEnabled || string.IsNullOrEmpty(cfg.CloudDrivePath) || info == null) return;
            QueueUploadJob(cfg, info, true);
        }

        /// <summary>Uploads each profile's rolling snapshot(s) to Drive (skips ones already identical there).</summary>
        public static int UploadAll(AppConfig cfg, string backupRoot, Action<string> progress)
        {
            if (!IsSignedIn(cfg)) throw new CloudException("Not signed in to Google Drive.");
            int total = 0;
            Dictionary<string, string> folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, FolderListing> listings = new Dictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase);
            foreach (string profile in SaveBackups.Profiles(backupRoot))
            {
                foreach (BackupInfo info in SelectSyncSnapshots(SaveBackups.List(backupRoot, profile)))
                {
                    // Explicitly deleted content is never uploaded, even if a stale
                    // local copy is somehow back on disk.
                    if (info.IsLatest && SaveBackups.IsDeletedSuppressed(backupRoot, profile, info.Stamp))
                        continue;
                    if (progress != null) progress("Uploading " + profile + " backup from " + info.CreatedText + "...");
                    total += UploadSnapshotInternal(cfg, info, progress, folders, listings);
                }
            }
            return total;
        }

        /// <summary>Fire-and-forget upload after a new local snapshot; failures go to cloud.log.
        /// Jobs are queued (never dropped) and processed one at a time.</summary>
        public static void EnqueueUpload(AppConfig cfg, BackupInfo info)
        {
            if (cfg == null || !cfg.CloudEnabled || !IsSignedIn(cfg) || info == null) return;
            QueueUploadJob(cfg, info, false);
        }

        /// <summary>
        /// Queues an upload of every profile's rolling snapshot(s) — the automatic
        /// replacement for the old manual "Upload all" button. Used whenever a cloud
        /// connection is (re)established and as a startup self-heal for snapshots
        /// whose upload was ever lost. Deliberately deleted (tombstoned) content is
        /// never queued, and each upload stamp-checks Drive before copying.
        /// </summary>
        public static void EnqueueAllUploads(AppConfig cfg, string backupRoot)
        {
            if (cfg == null || !cfg.CloudEnabled || string.IsNullOrEmpty(backupRoot)) return;
            bool signed = IsSignedIn(cfg);
            bool folder = !string.IsNullOrEmpty(cfg.CloudDrivePath);
            if (!signed && !folder) return;
            foreach (string profile in SaveBackups.Profiles(backupRoot))
            {
                foreach (BackupInfo info in SelectSyncSnapshots(SaveBackups.List(backupRoot, profile)))
                {
                    if (info.IsLatest && SaveBackups.IsDeletedSuppressed(backupRoot, profile, info.Stamp))
                        continue;
                    QueueUploadJob(cfg, info, !signed);
                }
            }
        }

        private static void QueueUploadJob(AppConfig cfg, BackupInfo info, bool localMirror)
        {
            if (cfg == null || info == null || string.IsNullOrEmpty(info.Dir)) return;
            bool start = false;
            lock (uploadQueueLock)
            {
                // Coalesce: the same snapshot already waiting needs no second job.
                foreach (UploadJob queued in uploadQueue)
                {
                    if (queued.LocalMirror == localMirror &&
                        string.Equals(queued.Info.Dir, info.Dir, StringComparison.OrdinalIgnoreCase))
                        return;
                }
                uploadQueue.Enqueue(new UploadJob { Cfg = cfg, Info = info, LocalMirror = localMirror });
                if (!uploadWorkerActive) { uploadWorkerActive = true; start = true; }
            }
            if (start) ThreadPool.QueueUserWorkItem(UploadWorkerLoop);
        }

        private static void UploadWorkerLoop(object state)
        {
            while (true)
            {
                UploadJob job;
                lock (uploadQueueLock)
                {
                    if (uploadQueue.Count == 0)
                    {
                        uploadWorkerActive = false;
                        return;
                    }
                    job = uploadQueue.Dequeue();
                }
                try
                {
                    BackupInfo info = job.Info;
                    // The snapshot may have been deleted while waiting in the queue,
                    // and deliberately deleted content is never uploaded.
                    if (info != null && !string.IsNullOrEmpty(info.Dir) && Directory.Exists(info.Dir) &&
                        !UploadTombstoned(job.Cfg, info))
                    {
                        if (job.LocalMirror) UploadSnapshotLocal(job.Cfg, info, null);
                        else UploadSnapshot(job.Cfg, info, null);
                    }
                }
                catch (Exception ex) { LogCloud(ex); }
            }
        }

        private static bool UploadTombstoned(AppConfig cfg, BackupInfo info)
        {
            try
            {
                if (cfg == null || info == null || !info.IsLatest) return false;
                if (string.IsNullOrEmpty(info.Stamp)) return false;
                string root = SaveBackups.ResolveRoot(cfg.BackupDir, cfg.RunnerDir);
                return SaveBackups.IsDeletedSuppressed(root, info.Profile, info.Stamp);
            }
            catch { return false; }
        }

        private static void LogCloud(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.ConfigDir);
                File.AppendAllText(Path.Combine(AppPaths.ConfigDir, "cloud.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + ex.Message + Environment.NewLine);
            }
            catch { }
        }

        // ---- Drive API plumbing ----

        private static string AccessToken(AppConfig cfg)
        {
            lock (tokenLock)
            {
                if (accessToken.Length > 0 && accessExpiry > DateTime.Now.AddSeconds(60))
                    return accessToken;
            }
            string form = "client_id=" + Uri.EscapeDataString(EffectiveClientId(cfg)) +
                          "&client_secret=" + Uri.EscapeDataString(EffectiveClientSecret(cfg)) +
                          "&refresh_token=" + Uri.EscapeDataString(cfg.CloudRefreshToken ?? "") +
                          "&grant_type=refresh_token";
            string body = TokenPost(form);
            string access = JsonString(body, "access_token");
            if (access.Length == 0) throw new CloudException("Google did not return an access token.");
            lock (tokenLock)
            {
                accessToken = access;
                accessExpiry = DateTime.Now.AddSeconds(Math.Max(60, JsonLong(body, "expires_in")));
            }
            return access;
        }

        private static string TokenPost(string form)
        {
            return HttpPostForm("https://oauth2.googleapis.com/token", form);
        }

        private static string HttpPostForm(string url, string form)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(form ?? "");
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "POST";
                    req.ContentType = "application/x-www-form-urlencoded";
                    req.UserAgent = "SaveDeck/" + AppPaths.AppVersion;
                    req.Timeout = 30000;
                    req.ContentLength = bytes.Length;
                    using (Stream s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        return ReadBody(resp);
                }
                catch (WebException we)
                {
                    int status = we.Response == null ? 0 : (int)((HttpWebResponse)we.Response).StatusCode;
                    if (IsTransientHttp(status) && attempt < 2)
                    {
                        Thread.Sleep(700 * (attempt + 1));
                        continue;
                    }
                    string detail = ReadErrorBody(we);
                    throw new CloudException("Google request failed" + (detail.Length > 0 ? ": " + detail : "."));
                }
            }
            throw new CloudException("Google request failed.");
        }

        /// <summary>Transient failures worth retrying: no response (dropped connection,
        /// timeout, DNS), rate limiting, and server errors. A single dropped send must
        /// never abort a whole delete/upload (seen in the wild: "connection was closed
        /// on a send" during a backup delete).</summary>
        private static bool IsTransientHttp(int status)
        {
            return status == 0 || status == 429 || status >= 500;
        }

        private static string ApiRequest(AppConfig cfg, string method, string url, byte[] body, string contentType)
        {
            bool tokenRefreshed = false;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = method;
                    req.UserAgent = "SaveDeck/" + AppPaths.AppVersion;
                    req.Timeout = 60000;
                    req.Headers["Authorization"] = "Bearer " + AccessToken(cfg);
                    if (body != null)
                    {
                        req.ContentType = contentType ?? "application/octet-stream";
                        req.ContentLength = body.Length;
                        using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                    }
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        return ReadBody(resp);
                }
                catch (WebException we)
                {
                    int status = we.Response == null ? 0 : (int)((HttpWebResponse)we.Response).StatusCode;
                    if (status == 401 && !tokenRefreshed)
                    {
                        tokenRefreshed = true;
                        lock (tokenLock) { accessToken = ""; accessExpiry = DateTime.MinValue; }
                        continue;
                    }
                    if (IsTransientHttp(status) && attempt < 3)
                    {
                        Thread.Sleep(700 * (attempt + 1));
                        continue;
                    }
                    string detail = ReadErrorBody(we);
                    throw new CloudException(method + " failed (" + status + ")" + (detail.Length > 0 ? ": " + detail : "."));
                }
            }
            throw new CloudException(method + " failed.");
        }

        private static string ReadBody(HttpWebResponse resp)
        {
            using (StreamReader reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }

        private static string ReadErrorBody(WebException we)
        {
            try
            {
                if (we.Response == null) return (we.Message ?? "").Trim();
                string body = ReadBody((HttpWebResponse)we.Response);
                string msg = JsonString(body, "message");
                if (msg.Length > 0) return msg;
                string err = JsonString(body, "error");
                return (err.Length > 0 ? err : body.Trim()).Trim();
            }
            catch { return ""; }
        }

        private static string EnsureRootFolder(AppConfig cfg)
        {
            if (!string.IsNullOrEmpty(cfg.CloudFolderId))
            {
                try
                {
                    string body = ApiRequest(cfg, "GET",
                        "https://www.googleapis.com/drive/v3/files/" + Uri.EscapeDataString(cfg.CloudFolderId) + "?fields=id,name", null, null);
                    if (JsonString(body, "id").Length > 0) return cfg.CloudFolderId;
                }
                catch { }
            }
            string found = FindFolder(cfg, RootFolderName, "root");
            if (found.Length == 0) found = CreateFolder(cfg, RootFolderName, "root");
            cfg.CloudFolderId = found;
            return found;
        }

        private static string EnsureFolder(AppConfig cfg, string name, string parentId, Dictionary<string, string> cache)
        {
            string key = parentId + "/" + name;
            string cached;
            if (cache != null && cache.TryGetValue(key, out cached) && cached.Length > 0) return cached;
            string id = FindFolder(cfg, name, parentId);
            if (id.Length == 0) id = CreateFolder(cfg, name, parentId);
            if (cache != null) cache[key] = id;
            return id;
        }

        private static string FindFolder(AppConfig cfg, string name, string parentId)
        {
            string q = "name = '" + EscapeDriveQuery(name) +
                       "' and mimeType = 'application/vnd.google-apps.folder'" +
                       " and '" + EscapeDriveQuery(parentId) + "' in parents and trashed = false";
            string url = "https://www.googleapis.com/drive/v3/files?fields=files(id,name)&pageSize=10&q=" +
                         Uri.EscapeDataString(q);
            string body = ApiRequest(cfg, "GET", url, null, null);
            return JsonString(body, "id");
        }

        private static string CreateFolder(AppConfig cfg, string name, string parentId)
        {
            string json = "{\"name\":\"" + JsonEscape(name) +
                          "\",\"mimeType\":\"application/vnd.google-apps.folder\",\"parents\":[\"" +
                          JsonEscape(parentId) + "\"]}";
            string body = ApiRequest(cfg, "POST", "https://www.googleapis.com/drive/v3/files?fields=id,name",
                Encoding.UTF8.GetBytes(json), "application/json");
            string id = JsonString(body, "id");
            if (id.Length == 0) throw new CloudException("Google did not return the new folder id.");
            return id;
        }

        private static bool UploadFile(AppConfig cfg, string localPath, string fileName, string parentId,
            string existingId, long existingSize)
        {
            byte[] bytes = File.ReadAllBytes(localPath);
            if (existingId == null) existingId = "";
            if (existingId.Length > 0 && existingSize == bytes.Length) return false;

            string boundary = "SaveDeckBoundary" + Guid.NewGuid().ToString("N");
            string meta = existingId.Length > 0
                ? "{\"name\":\"" + JsonEscape(fileName) + "\"}"
                : "{\"name\":\"" + JsonEscape(fileName) + "\",\"parents\":[\"" + JsonEscape(parentId) + "\"]}";
            MemoryStream ms = new MemoryStream();
            WritePart(ms, boundary, "application/json; charset=UTF-8", Encoding.UTF8.GetBytes(meta));
            WritePart(ms, boundary, "application/octet-stream", bytes);
            string tail = "--" + boundary + "--\r\n";
            byte[] tailBytes = Encoding.UTF8.GetBytes(tail);
            ms.Write(tailBytes, 0, tailBytes.Length);

            string uploadUrl = existingId.Length > 0
                ? "https://www.googleapis.com/upload/drive/v3/files/" + Uri.EscapeDataString(existingId) + "?uploadType=multipart"
                : "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart";
            ApiRequest(cfg, existingId.Length > 0 ? "PATCH" : "POST", uploadUrl, ms.ToArray(),
                "multipart/related; boundary=" + boundary);
            return true;
        }

        private static void WritePart(MemoryStream ms, string boundary, string contentType, byte[] body)
        {
            string head = "--" + boundary + "\r\nContent-Type: " + contentType + "\r\n\r\n";
            byte[] hb = Encoding.UTF8.GetBytes(head);
            ms.Write(hb, 0, hb.Length);
            ms.Write(body, 0, body.Length);
            byte[] crlf = Encoding.UTF8.GetBytes("\r\n");
            ms.Write(crlf, 0, crlf.Length);
        }

        // ---- small helpers (unit-tested) ----

        internal static string EscapeDriveQuery(string value)
        {
            return (value ?? "").Replace("\\", "\\\\").Replace("'", "\\'");
        }

        internal static string JsonString(string body, string key)
        {
            if (string.IsNullOrEmpty(body)) return "";
            Match m = Regex.Match(body, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            if (!m.Success) return "";
            return JsonUnescape(m.Groups[1].Value);
        }

        internal static long JsonLong(string body, string key)
        {
            if (string.IsNullOrEmpty(body)) return 0;
            Match m = Regex.Match(body, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(-?\\d+)");
            long v;
            return m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        private static string JsonEscape(string value)
        {
            return (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string JsonUnescape(string value)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\' && i + 1 < value.Length)
                {
                    char n = value[++i];
                    if (n == 'n') sb.Append('\n');
                    else if (n == 'r') sb.Append('\r');
                    else if (n == 't') sb.Append('\t');
                    else sb.Append(n);
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query)) return map;
            foreach (string pair in query.TrimStart('?').Split('&'))
            {
                if (pair.Length == 0) continue;
                int eq = pair.IndexOf('=');
                string k = eq < 0 ? pair : pair.Substring(0, eq);
                string v = eq < 0 ? "" : pair.Substring(eq + 1);
                map[Uri.UnescapeDataString(k)] = Uri.UnescapeDataString(v);
            }
            return map;
        }
    }
}
