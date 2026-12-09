// SaveDeck - Runner version detection, GitHub release checks and update assets.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SaveDeck
{
    public sealed class RunnerInfo
    {
        public bool Found;
        public string Version = "";
        public string Channel = "";
        public string Branch = "";
        public string Commit = "";
        public string RepoUrl = "";
        public string RepoSlug = "";
        public string Flavor = "";
        public string FlavorLabel = "";
        public string ExePath = "";
        public DateTime ExeTime = DateTime.MinValue;

        public string DisplayVersion
        {
            get { return Version.Length == 0 ? "" : "v" + Version; }
        }
    }

    public sealed class RunnerAsset
    {
        public string Name = "";
        public string Url = "";
        public string Kind = "";
        public string Flavor = "";
        public string Sha256 = "";
        public long Size;

        public string DisplaySize
        {
            get { return Size > 0 ? FileUtil.FormatBytes(Size) : "unknown size"; }
        }
    }

    public sealed class RunnerUpdate
    {
        public bool Checked;
        public bool Failed;
        public bool IsNewer;
        public string LocalVersion = "";
        public string LatestTag = "";
        public string LatestVersion = "";
        public string ReleaseName = "";
        public string ReleaseUrl = "";
        public string Notes = "";
        public string BaseVersion = "";
        public string Error = "";
        public string PackageNote = "";
        public RunnerAsset FullAsset;
        public RunnerAsset UpdateAsset;
        public RunnerAsset InstallAsset;
        public List<RunnerAsset> Assets = new List<RunnerAsset>();

        public bool UsingUpdatePackage
        {
            get { return InstallAsset != null && InstallAsset.Kind == "UPDATE"; }
        }

        public string PackageLabel
        {
            get
            {
                if (InstallAsset == null) return "no Windows package";
                return InstallAsset.Kind + " - " + InstallAsset.DisplaySize;
            }
        }
    }

    /// <summary>
    /// Reads the version out of the runner's BUILD.txt (or README.txt), then compares it with
    /// the latest GitHub release. Network work happens on a background thread; callers pass the
    /// result back to the UI themselves.
    /// </summary>
    public static class RunnerUpdates
    {
        // No hard-coded update source: checks use only the repository URL declared in the
        // runner's own local version files (BUILD.txt / README.txt in the runner folder).

        public static RunnerInfo Detect(string runnerDir)
        {
            RunnerInfo info = new RunnerInfo();
            if (!string.IsNullOrEmpty(runnerDir))
            {
                info.ExePath = Path.Combine(runnerDir, "bin", "larp.exe");
                try
                {
                    if (File.Exists(info.ExePath)) info.ExeTime = File.GetLastWriteTime(info.ExePath);
                }
                catch { }
            }

            string build = string.IsNullOrEmpty(runnerDir) ? "" : Path.Combine(runnerDir, "BUILD.txt");
            string readme = string.IsNullOrEmpty(runnerDir) ? "" : Path.Combine(runnerDir, "README.txt");
            try
            {
                if (build.Length > 0 && File.Exists(build)) ParseText(info, File.ReadAllLines(build), true);
            }
            catch { }
            try
            {
                if ((info.Version.Length == 0 || info.RepoUrl.Length == 0) && readme.Length > 0 && File.Exists(readme))
                    ParseText(info, File.ReadAllLines(readme), false);
            }
            catch { }

            info.RepoSlug = ParseSlug(info.RepoUrl);
            info.Found = info.Version.Length > 0 || File.Exists(info.ExePath);
            return info;
        }

        /// <summary>Reads the larp.exe SHA-256 advertised by a BUILD.txt, or "" if absent.</summary>
        public static string ReadExeSha(string runnerDir)
        {
            if (string.IsNullOrEmpty(runnerDir)) return "";
            string build = Path.Combine(runnerDir, "BUILD.txt");
            if (!File.Exists(build)) return "";
            try
            {
                foreach (string line in File.ReadAllLines(build))
                {
                    Match m = Regex.Match(line, @"larp\.exe\s+SHA-256:\s*([A-Fa-f0-9]{64})", RegexOptions.IgnoreCase);
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            catch { }
            return "";
        }

        private static void ParseText(RunnerInfo info, string[] lines, bool full)
        {
            if (lines == null || lines.Length == 0) return;
            string first = lines[0] == null ? "" : lines[0];

            if (info.Version.Length == 0)
            {
                Match v = Regex.Match(first, @"\bv?(\d+(?:\.\d+){1,3})\b", RegexOptions.IgnoreCase);
                if (v.Success) info.Version = v.Groups[1].Value;
            }
            if (info.Channel.Length == 0)
            {
                Match ch = Regex.Match(first, @"\[([^\]]+)\]");
                if (!ch.Success)
                {
                    // Newer BUILD.txt files use "(FULL - Windows NVIDIA (main))" as a build
                    // description rather than a channel; only accept a known channel name.
                    ch = Regex.Match(first, @"\(\s*([A-Za-z]+)\s*\)\s*$");
                }
                if (ch.Success && Regex.IsMatch(ch.Groups[1].Value.Trim(),
                    @"^(Stable|Beta|Test|Experimental|Nightly|Dev|Canary)$", RegexOptions.IgnoreCase))
                    info.Channel = ch.Groups[1].Value.Trim();
            }
            if (info.Flavor.Length == 0)
            {
                if (Regex.IsMatch(first, @"\bAMD\b", RegexOptions.IgnoreCase))
                {
                    info.Flavor = "amd";
                    info.FlavorLabel = "AMD";
                }
                else if (Regex.IsMatch(first, @"\bNVIDIA\b", RegexOptions.IgnoreCase))
                {
                    info.Flavor = "windows";
                    info.FlavorLabel = "NVIDIA";
                }
                else if (Regex.IsMatch(first, @"\bLinux\b", RegexOptions.IgnoreCase))
                {
                    info.Flavor = "linux";
                    info.FlavorLabel = "Linux";
                }
            }

            foreach (string line in lines)
            {
                if (line == null) continue;
                if (full)
                {
                    if (info.Branch.Length == 0)
                    {
                        Match b = Regex.Match(line, @"^\s*Branch:\s*(\S+)(?:\s*@\s*(\S+))?\s*$",
                            RegexOptions.IgnoreCase);
                        if (b.Success)
                        {
                            info.Branch = b.Groups[1].Value;
                            if (info.Commit.Length == 0 && b.Groups[2].Success)
                                info.Commit = b.Groups[2].Value;
                        }
                    }
                    if (info.Commit.Length == 0)
                    {
                        Match c = Regex.Match(line, @"^\s*Commit:\s*(\S+)", RegexOptions.IgnoreCase);
                        if (c.Success) info.Commit = c.Groups[1].Value;
                    }
                }
                if (info.RepoUrl.Length == 0)
                {
                    Match r = Regex.Match(line,
                        @"https?://(?:www\.)?github\.com/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+",
                        RegexOptions.IgnoreCase);
                    if (r.Success) info.RepoUrl = r.Value.TrimEnd('.', ',', ')', ';');
                }
            }
        }

        private static string ParseSlug(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            Match m = Regex.Match(url, @"github\.com/([^/\s]+)/([^/\s#?]+)", RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            string repo = m.Groups[2].Value;
            if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                repo = repo.Substring(0, repo.Length - 4);
            return m.Groups[1].Value + "/" + repo;
        }

        public static RunnerUpdate Check(RunnerInfo info)
        {
            RunnerUpdate u = new RunnerUpdate();
            u.Checked = true;
            if (info == null || info.Version.Length == 0)
            {
                u.Failed = true;
                u.Error = "The local runner version is unknown.";
                return u;
            }
            u.LocalVersion = info.Version;
            string slug = info.RepoSlug.Length > 0 ? info.RepoSlug : "";
            if (slug.Length == 0)
            {
                u.Failed = true;
                u.Error = "No update source is configured for this runner.";
                return u;
            }
            try
            {
                // .NET 4.0 defaults to SSL3/TLS1.0, which GitHub no longer accepts.
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; }
                catch { }

                string url = "https://api.github.com/repos/" + slug + "/releases/latest";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "SaveDeck/" + AppPaths.AppVersion;
                req.Accept = "application/vnd.github+json";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string json = reader.ReadToEnd();
                    RunnerUpdate parsed = ParseRelease(info, json);
                    parsed.Checked = true;
                    return parsed;
                }
            }
            catch (Exception ex)
            {
                u.Failed = true;
                u.Error = ex.Message;
            }
            return u;
        }

        /// <summary>Parses a GitHub release JSON payload without using a network connection.</summary>
        public static RunnerUpdate ParseRelease(RunnerInfo info, string json)
        {
            RunnerUpdate u = new RunnerUpdate();
            u.Checked = true;
            u.LocalVersion = info == null ? "" : info.Version;
            if (string.IsNullOrEmpty(json))
            {
                u.Failed = true;
                u.Error = "GitHub returned an empty response.";
                return u;
            }

            u.LatestTag = JsonString(json, "tag_name");
            u.ReleaseName = JsonString(json, "name");
            u.ReleaseUrl = JsonString(json, "html_url");
            u.Notes = JsonString(json, "body");
            u.LatestVersion = NormalizeVersion(u.LatestTag);
            if (u.LatestVersion.Length == 0)
            {
                u.Failed = true;
                u.Error = "GitHub did not return a release version.";
                return u;
            }

            u.BaseVersion = ParseBaseVersion(u.Notes);
            ParseAssets(json, u);
            if (info != null)
                u.IsNewer = CompareVersions(info.Version, u.LatestVersion) < 0;

            string flavor = info != null && info.Flavor.Length > 0 ? info.Flavor : "windows";
            u.FullAsset = FindAsset(u, flavor, "FULL");
            u.UpdateAsset = FindAsset(u, flavor, "UPDATE");
            if (u.FullAsset == null && flavor != "linux") u.FullAsset = FindAsset(u, "windows", "FULL");
            if (u.UpdateAsset == null && flavor != "linux") u.UpdateAsset = FindAsset(u, "windows", "UPDATE");

            bool canUseUpdate = u.UpdateAsset != null && u.BaseVersion.Length > 0 && info != null &&
                                CompareVersions(info.Version, u.BaseVersion) == 0;
            u.InstallAsset = u.IsNewer ? (canUseUpdate ? u.UpdateAsset : u.FullAsset) : null;

            if (!u.IsNewer)
                u.PackageNote = "The installed runner is already the latest release.";
            else if (u.InstallAsset == null)
                u.PackageNote = "No matching Windows package was found in this release.";
            else if (canUseUpdate)
                u.PackageNote = "Small UPDATE package (applies over v" + u.BaseVersion + ").";
            else if (u.BaseVersion.Length > 0)
                u.PackageNote = "FULL package (UPDATE packages only apply over v" + u.BaseVersion + ").";
            else
                u.PackageNote = "FULL package.";
            return u;
        }

        private static string ParseBaseVersion(string body)
        {
            if (string.IsNullOrEmpty(body)) return "";
            Match m = Regex.Match(body, @"Shader Cache Impact vs\s+`?v?(\d+(?:\.\d+){1,3})`?",
                RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
        }

        private static void ParseAssets(string json, RunnerUpdate u)
        {
            // Asset objects contain a nested "uploader" object, so walk each browser_download_url
            // and read the "name"/"size" fields from the text immediately before it.
            MatchCollection urls = Regex.Matches(json,
                "\"browser_download_url\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            int cursor = 0;
            foreach (Match m in urls)
            {
                string prefix = json.Substring(cursor, m.Index - cursor);
                string name = LastJsonString(prefix, "name");
                long size = LastJsonLong(prefix, "size");
                string url = m.Groups[1].Value;
                cursor = m.Index + m.Length;

                string kind;
                string flavor;
                ClassifyAsset(name, out kind, out flavor);
                if (kind.Length == 0) continue;

                RunnerAsset a = new RunnerAsset();
                a.Name = name;
                a.Url = url;
                a.Size = size;
                a.Kind = kind;
                a.Flavor = flavor;
                a.Sha256 = AssetSha(u.Notes, name);
                u.Assets.Add(a);
            }
        }

        private static void ClassifyAsset(string name, out string kind, out string flavor)
        {
            kind = "";
            flavor = "";
            if (string.IsNullOrEmpty(name)) return;
            string lower = name.ToLowerInvariant();
            if (!lower.StartsWith("larp-")) return;
            if (lower.IndexOf("-windows-amd-", StringComparison.Ordinal) >= 0) flavor = "amd";
            else if (lower.IndexOf("-windows-", StringComparison.Ordinal) >= 0) flavor = "windows";
            else if (lower.IndexOf("-linux-", StringComparison.Ordinal) >= 0) flavor = "linux";
            else return;

            if (lower.EndsWith("-full.zip", StringComparison.Ordinal)) kind = "FULL";
            else if (lower.EndsWith("-update.zip", StringComparison.Ordinal)) kind = "UPDATE";
        }

        private static RunnerAsset FindAsset(RunnerUpdate u, string flavor, string kind)
        {
            foreach (RunnerAsset a in u.Assets)
                if (string.Equals(a.Flavor, flavor, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(a.Kind, kind, StringComparison.OrdinalIgnoreCase))
                    return a;
            return null;
        }

        private static string AssetSha(string body, string assetName)
        {
            if (string.IsNullOrEmpty(body) || string.IsNullOrEmpty(assetName)) return "";
            Match m = Regex.Match(body,
                "\\|\\s*`?" + Regex.Escape(assetName) + "`?\\s*\\|[^|\\r\\n]*\\|\\s*`?([A-Fa-f0-9]{64})`?");
            return m.Success ? m.Groups[1].Value : "";
        }

        private static string LastJsonString(string text, string key)
        {
            int at = text.LastIndexOf("\"" + key + "\"", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return "";
            Match m = Regex.Match(text.Substring(at),
                "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            if (!m.Success) return "";
            return UnescapeJson(m.Groups[1].Value);
        }

        private static long LastJsonLong(string text, string key)
        {
            int at = text.LastIndexOf("\"" + key + "\"", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return 0;
            Match m = Regex.Match(text.Substring(at),
                "\"" + Regex.Escape(key) + "\"\\s*:\\s*(\\d+)");
            long value;
            if (m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out value)) return value;
            return 0;
        }

        private static string JsonString(string json, string key)
        {
            Match m = Regex.Match(json,
                "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            if (!m.Success) return "";
            return UnescapeJson(m.Groups[1].Value);
        }

        private static string UnescapeJson(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('\\') < 0) return s;
            return s.Replace("\\\"", "\"").Replace("\\/", "/").Replace("\\\\", "\\")
                    .Replace("\\n", " ").Replace("\\r", " ").Replace("\\t", " ");
        }

        public static string NormalizeVersion(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return "";
            string s = tag.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            Match m = Regex.Match(s, @"^\d+(?:\.\d+){0,3}");
            return m.Success ? m.Value : "";
        }

        /// <summary>Numeric comparison: 1.10 &gt; 1.9, and a leading "v" is ignored.</summary>
        public static int CompareVersions(string a, string b)
        {
            int[] av = VersionParts(a);
            int[] bv = VersionParts(b);
            int n = Math.Max(av.Length, bv.Length);
            for (int i = 0; i < n; i++)
            {
                int x = i < av.Length ? av[i] : 0;
                int y = i < bv.Length ? bv[i] : 0;
                if (x != y) return x < y ? -1 : 1;
            }
            return 0;
        }

        private static int[] VersionParts(string value)
        {
            string s = NormalizeVersion(value);
            if (s.Length == 0) return new int[0];
            string[] pieces = s.Split('.');
            List<int> parts = new List<int>();
            foreach (string piece in pieces)
            {
                int n;
                if (int.TryParse(piece, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) parts.Add(n);
                else parts.Add(0);
            }
            return parts.ToArray();
        }
    }
}
