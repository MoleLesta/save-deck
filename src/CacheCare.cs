// SaveDeck - runner cache visibility and stale-generation cleanup.
//
// The runner keeps one cache folder (<RunnerDir>\cache) shared by every
// profile. It holds four classes, and only two of them (`pipelines` and
// `shaders`) are translated-shader stores that accumulate orphaned entries
// whenever a runner update changes the translator: new generations are
// written under fresh keys and the old ones are simply left behind (the
// upstream runner has no garbage collection for them yet).
//
// This helper measures the cache per class and finds the stale tail: files
// in `pipelines`/`shaders` that have not been touched since the current
// runner version was installed. `dstorage` (the live decompressed-asset
// store), `images`, loose index/manifest files at the `pipelines` root and
// everything under `data` (the saves) are NEVER deletion candidates.
// Deleting a wrongly-flagged entry is recoverable by design - the runner
// rebuilds it on demand - but cleaning is still previewed and confirmed in
// the UI, and every candidate is re-validated immediately before deletion.
using System;
using System.Collections.Generic;
using System.IO;

namespace SaveDeck
{
    public sealed class CacheScan
    {
        public bool Exists;
        public string RunnerDir = "";
        public string CacheDir = "";
        /// <summary>Files last written before this moment count as stale candidates.</summary>
        public DateTime Cutoff = DateTime.MinValue;

        public long TotalBytes;
        public long TotalFiles;

        public long DstorageBytes;
        public long DstorageFiles;
        public long PipelinesBytes;
        public long PipelinesFiles;
        public long ShadersBytes;
        public long ShadersFiles;
        public long ImagesBytes;
        public long ImagesFiles;
        public long OtherBytes;
        public long OtherFiles;

        /// <summary>Full paths of stale candidates (pipelines/shaders only, never the class roots).</summary>
        public readonly List<string> StaleFiles = new List<string>();
        public long StaleBytes;

        /// <summary>Free space on the cache volume, or -1 when it cannot be read.</summary>
        public long DriveFreeBytes = -1;

        public int StaleCount
        {
            get { return StaleFiles.Count; }
        }
    }

    public sealed class CacheCleanResult
    {
        public int FilesDeleted;
        public long BytesFreed;
        public int Skipped;
        public int Errors;
    }

    public static class CacheCare
    {
        public static string CacheDirFor(string runnerDir)
        {
            return string.IsNullOrEmpty(runnerDir) ? "" : Path.Combine(runnerDir, "cache");
        }

        /// <summary>
        /// The moment the current runner version landed on disk, as closely as
        /// the files themselves tell it: BUILD.txt is rewritten by every
        /// install, with bin\larp.exe as the fallback. Whether the package
        /// extraction preserves the build timestamps or stamps the install
        /// time, the result errs on the safe side (fewer stale candidates,
        /// never more than the truly untouched ones). DateTime.MinValue when
        /// neither file exists - then nothing is ever called stale.
        /// </summary>
        public static DateTime InstallCutoff(string runnerDir)
        {
            if (string.IsNullOrEmpty(runnerDir)) return DateTime.MinValue;
            DateTime best = DateTime.MinValue;
            try
            {
                string build = Path.Combine(runnerDir, "BUILD.txt");
                if (File.Exists(build)) best = File.GetLastWriteTime(build);
            }
            catch { }
            if (best == DateTime.MinValue)
            {
                try
                {
                    string exe = Path.Combine(runnerDir, "bin", "larp.exe");
                    if (File.Exists(exe)) best = File.GetLastWriteTime(exe);
                }
                catch { }
            }
            if (best > DateTime.Now) best = DateTime.Now;
            return best;
        }

        /// <summary>Full per-class measurement of <RunnerDir>\cache. Junction folders are never followed.</summary>
        public static CacheScan Scan(string runnerDir, DateTime cutoff)
        {
            CacheScan scan = new CacheScan();
            scan.RunnerDir = runnerDir ?? "";
            scan.CacheDir = CacheDirFor(runnerDir);
            scan.Cutoff = cutoff == DateTime.MinValue ? InstallCutoff(runnerDir) : cutoff;
            if (string.IsNullOrEmpty(scan.CacheDir)) return scan;

            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(scan.CacheDir));
                if (!string.IsNullOrEmpty(root))
                {
                    DriveInfo drive = new DriveInfo(root);
                    if (drive.IsReady) scan.DriveFreeBytes = drive.AvailableFreeSpace;
                }
            }
            catch { }

            if (!Directory.Exists(scan.CacheDir)) return scan;
            scan.Exists = true;

            string cacheFull;
            try { cacheFull = Path.GetFullPath(scan.CacheDir).TrimEnd('\\'); }
            catch { cacheFull = scan.CacheDir.TrimEnd('\\'); }
            string pipelinesRoot = Path.Combine(cacheFull, "pipelines");
            string shadersRoot = Path.Combine(cacheFull, "shaders");

            Stack<string> pending = new Stack<string>();
            pending.Push(cacheFull);
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                string[] files;
                string[] children;
                try
                {
                    files = Directory.GetFiles(dir);
                    children = Directory.GetDirectories(dir);
                }
                catch { continue; }

                foreach (string child in children)
                {
                    try
                    {
                        if (Junction.IsJunction(child)) continue;
                    }
                    catch { }
                    pending.Push(child);
                }

                foreach (string file in files)
                {
                    long length;
                    DateTime written;
                    FileAttributes attrs;
                    try
                    {
                        FileInfo info = new FileInfo(file);
                        length = info.Length;
                        written = info.LastWriteTime;
                        attrs = info.Attributes;
                    }
                    catch { continue; }
                    if ((attrs & FileAttributes.ReparsePoint) != 0) continue;

                    scan.TotalBytes += length;
                    scan.TotalFiles++;

                    string rel = file.Length > cacheFull.Length
                        ? file.Substring(cacheFull.Length).TrimStart('\\')
                        : "";
                    int sep = rel.IndexOf('\\');
                    string cls = sep >= 0 ? rel.Substring(0, sep) : "";

                    bool pipelines = string.Equals(cls, "pipelines", StringComparison.OrdinalIgnoreCase);
                    bool shaders = string.Equals(cls, "shaders", StringComparison.OrdinalIgnoreCase);
                    if (string.Equals(cls, "dstorage", StringComparison.OrdinalIgnoreCase))
                    {
                        scan.DstorageBytes += length;
                        scan.DstorageFiles++;
                    }
                    else if (pipelines)
                    {
                        scan.PipelinesBytes += length;
                        scan.PipelinesFiles++;
                    }
                    else if (shaders)
                    {
                        scan.ShadersBytes += length;
                        scan.ShadersFiles++;
                    }
                    else if (string.Equals(cls, "images", StringComparison.OrdinalIgnoreCase))
                    {
                        scan.ImagesBytes += length;
                        scan.ImagesFiles++;
                    }
                    else
                    {
                        scan.OtherBytes += length;
                        scan.OtherFiles++;
                    }

                    // Stale candidates: translated-shader entries untouched since
                    // the current runner landed. Files directly in the class
                    // root (indexes/manifests such as created-pipelines.bin)
                    // are never candidates - they describe the live stores.
                    if (!pipelines && !shaders) continue;
                    if (scan.Cutoff == DateTime.MinValue) continue;
                    if (written >= scan.Cutoff) continue;
                    string fileDir;
                    try { fileDir = Path.GetDirectoryName(file); }
                    catch { continue; }
                    if (string.Equals(fileDir, pipelinesRoot, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(fileDir, shadersRoot, StringComparison.OrdinalIgnoreCase))
                        continue;

                    scan.StaleFiles.Add(file);
                    scan.StaleBytes += length;
                }
            }
            return scan;
        }

        /// <summary>
        /// Deletes exactly the scan's stale candidates, re-validating every
        /// path at deletion time: it must still live under cache\pipelines or
        /// cache\shaders (never the class root itself), still be untouched
        /// since the cutoff, and not be a link. Empty folders left behind are
        /// pruned up to - but never including - the class roots. Reading the
        /// timestamps again guards against a file the game rewrote between
        /// the scan and the confirmation dialog.
        /// </summary>
        public static CacheCleanResult CleanStale(CacheScan scan, Action<string> progress)
        {
            CacheCleanResult result = new CacheCleanResult();
            if (scan == null || scan.StaleFiles.Count == 0) return result;

            string cacheFull;
            try { cacheFull = Path.GetFullPath(scan.CacheDir).TrimEnd('\\'); }
            catch { return result; }
            string pipelinesRoot = Path.Combine(cacheFull, "pipelines");
            string shadersRoot = Path.Combine(cacheFull, "shaders");
            string pipelinesPrefix = pipelinesRoot + "\\";
            string shadersPrefix = shadersRoot + "\\";

            List<string> dirs = new List<string>();
            HashSet<string> seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int done = 0;
            foreach (string candidate in scan.StaleFiles)
            {
                done++;
                string full;
                try { full = Path.GetFullPath(candidate); }
                catch { result.Skipped++; continue; }

                bool inPipelines = full.StartsWith(pipelinesPrefix, StringComparison.OrdinalIgnoreCase);
                bool inShaders = full.StartsWith(shadersPrefix, StringComparison.OrdinalIgnoreCase);
                string fileDir;
                try { fileDir = Path.GetDirectoryName(full); }
                catch { result.Skipped++; continue; }
                if ((!inPipelines && !inShaders) || fileDir == null ||
                    string.Equals(fileDir, pipelinesRoot, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(fileDir, shadersRoot, StringComparison.OrdinalIgnoreCase))
                {
                    result.Skipped++;
                    continue;
                }

                try
                {
                    if (!File.Exists(full)) { result.Skipped++; continue; }
                    FileAttributes attrs = File.GetAttributes(full);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) { result.Skipped++; continue; }
                    if (scan.Cutoff != DateTime.MinValue && File.GetLastWriteTime(full) >= scan.Cutoff)
                    {
                        result.Skipped++;
                        continue;
                    }
                    long length = new FileInfo(full).Length;
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(full, attrs & ~FileAttributes.ReadOnly);
                    File.Delete(full);
                    result.FilesDeleted++;
                    result.BytesFreed += length;
                    if (seenDirs.Add(fileDir)) dirs.Add(fileDir);
                }
                catch
                {
                    result.Errors++;
                }

                if (progress != null && done % 5000 == 0)
                    progress("Cleaning stale cache... " + result.FilesDeleted +
                        " files (" + FileUtil.FormatBytes(result.BytesFreed) + ") freed so far.");
            }

            // Prune folders the deletions emptied, deepest first, walking up
            // parent by parent but never removing a class root.
            dirs.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
            HashSet<string> tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string start in dirs)
            {
                string dir = start;
                while (!string.IsNullOrEmpty(dir) &&
                       !string.Equals(dir, pipelinesRoot, StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(dir, shadersRoot, StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(dir, cacheFull, StringComparison.OrdinalIgnoreCase) &&
                       tried.Add(dir))
                {
                    try
                    {
                        if (!Directory.Exists(dir)) break;
                        if (Junction.IsJunction(dir)) break;
                        if (Directory.GetFileSystemEntries(dir).Length > 0) break;
                        Directory.Delete(dir, false);
                    }
                    catch { break; }
                    try { dir = Path.GetDirectoryName(dir); }
                    catch { break; }
                }
            }
            return result;
        }
    }
}
