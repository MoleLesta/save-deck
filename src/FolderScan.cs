// SaveDeck - fast, non-recursive folder previews for the folder picker.
using System;
using System.Collections.Generic;
using System.IO;

namespace SaveDeck
{
    internal sealed class FolderPreview
    {
        public string Directory = "";
        public string TitleFolder = "";
        public bool SaveFound;
        public bool HasSaves;
        public bool HasStorage;
        public bool SavesHaveFiles;
        public bool StorageHaveFiles;
        public bool SavesBroken;
        public bool StorageBroken;
        public string TitleLinkTarget = "";
        public string SavesLinkTarget = "";
        public string StorageLinkTarget = "";
        public long Bytes;
        public bool IsRunner;
        public bool HasRunnerExe;
        public string Note = "";
    }

    internal static class FolderScan
    {
        // Quick look near the selected folder only, so the picker never hangs on C:\.
        public static FolderPreview ForImport(string dir, string titleId)
        {
            FolderPreview p = new FolderPreview();
            p.Directory = dir;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { p.Note = "Folder not found."; return p; }

            string title = FindNearbyTitle(dir, titleId);
            if (title == null) return p;

            p.SaveFound = true;
            p.TitleFolder = title;
            p.SavesBroken = FileUtil.IsBrokenLink(Path.Combine(title, "saves"));
            p.StorageBroken = FileUtil.IsBrokenLink(Path.Combine(title, "storage"));
            p.HasSaves = Directory.Exists(Path.Combine(title, "saves")) && !p.SavesBroken;
            p.HasStorage = Directory.Exists(Path.Combine(title, "storage")) && !p.StorageBroken;
            p.SavesHaveFiles = p.HasSaves && FileUtil.ContainsFile(Path.Combine(title, "saves"));
            p.StorageHaveFiles = p.HasStorage && FileUtil.ContainsFile(Path.Combine(title, "storage"));
            p.TitleLinkTarget = NullToEmpty(FileUtil.LinkTarget(title));
            p.SavesLinkTarget = NullToEmpty(FileUtil.LinkTarget(Path.Combine(title, "saves")));
            p.StorageLinkTarget = NullToEmpty(FileUtil.LinkTarget(Path.Combine(title, "storage")));
            try
            {
                p.Bytes = FileUtil.DirectorySize(Path.Combine(title, "saves")) +
                          FileUtil.DirectorySize(Path.Combine(title, "storage"));
            }
            catch { }
            return p;
        }

        private static string FindNearbyTitle(string dir, string titleId)
        {
            if (HasSave(dir)) return dir;

            string direct = Path.Combine(dir, titleId);
            if (Directory.Exists(direct) && HasSave(direct)) return direct;

            bool root = false;
            try { root = string.Equals(Path.GetPathRoot(dir).TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
            catch { }
            if (root) return null;

            string[] children;
            try { children = Directory.GetDirectories(dir); }
            catch { return null; }
            int seen = 0;
            foreach (string child in children)
            {
                if (++seen > 250) break;
                string name = Path.GetFileName(child);
                if (string.Equals(name, titleId, StringComparison.OrdinalIgnoreCase) && HasSave(child)) return child;
                if (HasSave(child) && !Junction.IsJunction(child)) return child;
                if (Junction.IsJunction(child)) continue;
                try
                {
                    string grand = Path.Combine(child, titleId);
                    if (Directory.Exists(grand) && HasSave(grand)) return grand;
                }
                catch { }
            }
            return null;
        }

        public static FolderPreview ForRunner(string dir)
        {
            FolderPreview p = new FolderPreview();
            p.Directory = dir;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { p.Note = "Folder not found."; return p; }
            p.HasRunnerExe = File.Exists(Path.Combine(dir, "bin", "larp.exe"));
            p.IsRunner = p.HasRunnerExe;
            return p;
        }

        public static bool HasSave(string dir)
        {
            try
            {
                return Directory.Exists(Path.Combine(dir, "saves")) ||
                       Directory.Exists(Path.Combine(dir, "storage"));
            }
            catch { return false; }
        }

        private static string NullToEmpty(string value)
        {
            return value == null ? "" : value;
        }
    }
}
