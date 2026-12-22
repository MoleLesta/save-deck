// SaveDeck - Runner version detection, GitHub release checks and update assets.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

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
        public string PreviousVersion = "";
        public string ChosenFlavor = "";
        public string HardwareFlavor = "";
        public string HardwareAdapter = "";
        public string ShaFileUrl = "";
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

        /// <summary>Reads the runner exe SHA-256 advertised by a BUILD.txt, or "" if absent.</summary>
        public static string ReadExeSha(string runnerDir)
        {
            if (string.IsNullOrEmpty(runnerDir)) return "";
            string build = Path.Combine(runnerDir, "BUILD.txt");
            if (!File.Exists(build)) return "";
            try
            {
                foreach (string line in File.ReadAllLines(build))
                {
                    Match m = Regex.Match(line, @"(?:larp|vodka)\.exe\s+SHA-256:\s*([A-Fa-f0-9]{64})", RegexOptions.IgnoreCase);
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            catch { }
            return "";
        }

        /// <summary>Display flavor label for an internal flavor id.</summary>
        public static string FlavorLabelFor(string flavor)
        {
            if (string.Equals(flavor, "amd", StringComparison.OrdinalIgnoreCase)) return "AMD";
            if (string.Equals(flavor, "arc", StringComparison.OrdinalIgnoreCase)) return "Intel Arc";
            if (string.Equals(flavor, "linux", StringComparison.OrdinalIgnoreCase)) return "Linux";
            if (string.Equals(flavor, "windows", StringComparison.OrdinalIgnoreCase)) return "NVIDIA";
            return "";
        }

        /// <summary>
        /// Detects the physical GPU vendor from the display adapters in the registry
        /// (DriverDesc + hardware id + VRAM), ignoring virtual monitors. Returns the
        /// package flavor ("windows" = NVIDIA, "amd", "arc") or "" when no physical
        /// adapter could be identified. The deciding adapter name goes to adapterName.
        /// </summary>
        public static string DetectHardwareFlavor(out string adapterName)
        {
            adapterName = "";
            List<string> names = new List<string>();
            List<ulong> ram = new List<ulong>();
            List<string> devices = new List<string>();
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (root == null) return "";
                    foreach (string subName in root.GetSubKeyNames())
                    {
                        int index;
                        if (!int.TryParse(subName, NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
                            continue;
                        using (RegistryKey sub = root.OpenSubKey(subName))
                        {
                            if (sub == null) continue;
                            string desc = sub.GetValue("DriverDesc") as string;
                            if (string.IsNullOrEmpty(desc)) continue;
                            string device = (sub.GetValue("MatchingDeviceId") as string) ?? "";
                            string provider = (sub.GetValue("ProviderName") as string) ?? "";
                            ulong memory = 0;
                            object raw = sub.GetValue("HardwareInformation.qwMemorySize");
                            if (raw is byte[])
                            {
                                byte[] bytes = (byte[])raw;
                                if (bytes.Length >= 8) memory = BitConverter.ToUInt64(bytes, 0);
                                else if (bytes.Length > 0)
                                {
                                    byte[] padded = new byte[8];
                                    Array.Copy(bytes, padded, bytes.Length);
                                    memory = BitConverter.ToUInt64(padded, 0);
                                }
                            }
                            else if (raw is long) memory = (ulong)(long)raw;
                            else if (raw is int) memory = (ulong)(int)raw;
                            names.Add(desc);
                            devices.Add(device + " " + provider);
                            ram.Add(memory);
                        }
                    }
                }
            }
            catch { }
            string chosen;
            string flavor = PickHardwareFlavor(names.ToArray(), ram.ToArray(),
                devices.ToArray(), out chosen);
            adapterName = chosen;
            return flavor;
        }

        /// <summary>
        /// Chooses the package flavor from adapter descriptions (pure, testable).
        /// Virtual/remote displays are skipped; discrete cards outrank integrated
        /// graphics; VRAM breaks remaining ties.
        /// </summary>
        public static string PickHardwareFlavor(string[] names, ulong[] ramBytes,
            string[] deviceIds, out string chosenName)
        {
            chosenName = "";
            if (names == null) return "";
            string bestFlavor = "";
            string bestName = "";
            long bestScore = -1;
            ulong bestRam = 0;
            for (int i = 0; i < names.Length; i++)
            {
                string name = names[i] ?? "";
                string device = (deviceIds != null && i < deviceIds.Length && deviceIds[i] != null)
                    ? deviceIds[i] : "";
                ulong ram = (ramBytes != null && i < ramBytes.Length) ? ramBytes[i] : 0;
                string flavor;
                long score;
                if (!ScoreAdapter(name, device, ram, out flavor, out score)) continue;
                if (score > bestScore || (score == bestScore && ram > bestRam))
                {
                    bestScore = score;
                    bestRam = ram;
                    bestFlavor = flavor;
                    bestName = name;
                }
            }
            chosenName = bestName;
            return bestFlavor;
        }

        private static bool ScoreAdapter(string name, string device, ulong ram,
            out string flavor, out long score)
        {
            flavor = "";
            score = 0;
            string n = (name ?? "").ToLowerInvariant();
            string d = (device ?? "").ToLowerInvariant();
            // Virtual, indirect and remote displays are not the rendering GPU.
            if (ContainsAny(n + " " + d, "virtual", "meta ", "basic display", "basic render",
                    "indirect", "parsec", "sunshine", "remote display", "iddsample", "hyper-v"))
                return false;

            long ramBonus = (long)Math.Min(20UL, ram / (1024UL * 1024UL * 1024UL));
            if (d.Contains("ven_10de") || ContainsAny(n + " " + d,
                    "nvidia", "geforce", "quadro"))
            {
                flavor = "windows";
                score = 100 + ramBonus;
                return true;
            }
            if (d.Contains("ven_1002") || ContainsAny(n + " " + d, "radeon", "amd", "ati "))
            {
                flavor = "amd";
                // Discrete Radeon RX/Pro cards outrank integrated Radeon graphics.
                score = (ContainsAny(n, "rx ", "rx-", "firepro") || n.Contains("radeon pro"))
                    ? 95 + ramBonus
                    : n.Contains("graphics") ? 45 + ramBonus : 80 + ramBonus;
                return true;
            }
            if (d.Contains("ven_8086") || ContainsAny(n + " " + d, "intel"))
            {
                flavor = "arc";
                // Discrete Arc cards outrank integrated UHD/Iris graphics.
                score = n.Contains("arc") ? 95 + ramBonus : 35 + ramBonus;
                return true;
            }
            return false;
        }

        private static bool ContainsAny(string text, params string[] needles)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (string needle in needles)
                if (text.IndexOf(needle, StringComparison.Ordinal) >= 0) return true;
            return false;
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
                else if (Regex.IsMatch(first, @"\bArc\b", RegexOptions.IgnoreCase) ||
                         Regex.IsMatch(first, @"\bIntel\b", RegexOptions.IgnoreCase))
                {
                    info.Flavor = "arc";
                    info.FlavorLabel = "Intel Arc";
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
                u.Error = "No update source is configured for this runner. Check the PortWatch page in SaveDeck for current runners.";
                return u;
            }
            try
            {
                string url = "https://api.github.com/repos/" + slug + "/releases/latest";
                string json = GetText(url);
                if (json == null) json = "";

                // The package must match the physical graphics card, detected here;
                // the installed build's flavor is only a fallback (older signature,
                // virtual-only adapters, registry unavailable).
                string adapterName;
                string hardwareFlavor = DetectHardwareFlavor(out adapterName);

                // First pass only learns the latest version, so the releases list
                // can name the version right before it (the UPDATE package's base).
                RunnerUpdate probe = ParseRelease(info, json, "", "");
                string previous = "";
                try
                {
                    string listJson = GetText(
                        "https://api.github.com/repos/" + slug + "/releases?per_page=50");
                    previous = PreviousReleaseVersion(ParseReleaseTags(listJson),
                        probe.LatestVersion);
                }
                catch { }

                RunnerUpdate parsed = ParseRelease(info, json, hardwareFlavor, previous);
                parsed.HardwareAdapter = adapterName;
                parsed.Checked = true;

                // Newer releases carry checksums in a SHA256SUMS.txt asset instead
                // of the notes; fill any gaps from that small text file.
                bool missingSha = false;
                foreach (RunnerAsset a in parsed.Assets)
                    if (a.Sha256.Length == 0) { missingSha = true; break; }
                if (missingSha && parsed.ShaFileUrl.Length > 0)
                {
                    try
                    {
                        string sums = GetText(parsed.ShaFileUrl);
                        if (sums != null)
                            foreach (RunnerAsset a in parsed.Assets)
                                if (a.Sha256.Length == 0)
                                    a.Sha256 = AssetShaFromText(sums, a.Name);
                    }
                    catch { }
                }
                return parsed;
            }
            catch (WebException wex)
            {
                u.Failed = true;
                string msg = wex.Message ?? "Network error.";
                try
                {
                    HttpWebResponse resp = wex.Response as HttpWebResponse;
                    if (resp != null)
                        msg = "The runner's source: " + PortWatchProbe.DescribeStatus((int)resp.StatusCode);
                }
                catch { }
                u.Error = msg + " Check the PortWatch page in SaveDeck for current runner status.";
            }
            catch (Exception ex)
            {
                u.Failed = true;
                u.Error = ex.Message + " Check the PortWatch page in SaveDeck for current runner status.";
            }
            return u;
        }

        internal static string GetText(string url)
        {
            // .NET 4.0 defaults to SSL3/TLS1.0, which GitHub no longer accepts.
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; }
            catch { }

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "SaveDeck/" + AppPaths.AppVersion;
            req.Accept = "application/vnd.github+json";
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }

        /// <summary>Parses a GitHub release JSON payload without using a network connection.
        /// The installed build's flavor decides the package (deterministic for tests).</summary>
        public static RunnerUpdate ParseRelease(RunnerInfo info, string json)
        {
            return ParseRelease(info, json, "", "");
        }

        /// <summary>Like ParseRelease, but a detected hardware flavor (when given)
        /// decides the package, and previousVersion names the release right before
        /// the latest (the UPDATE package's base; "" falls back to the notes).</summary>
        public static RunnerUpdate ParseRelease(RunnerInfo info, string json,
            string hardwareFlavor, string previousVersion)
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

            u.PreviousVersion = previousVersion ?? "";
            u.BaseVersion = u.PreviousVersion.Length > 0
                ? u.PreviousVersion
                : ParseBaseVersion(u.Notes);
            ParseAssets(json, u);
            if (info != null)
                u.IsNewer = CompareVersions(info.Version, u.LatestVersion) < 0;

            u.HardwareFlavor = hardwareFlavor ?? "";
            string flavor = u.HardwareFlavor.Length > 0
                ? u.HardwareFlavor
                : (info != null && info.Flavor.Length > 0 ? info.Flavor : "windows");
            u.ChosenFlavor = flavor;
            // No cross-vendor fallback: a package for another vendor's GPU must
            // never be offered just because the matching one is missing.
            u.FullAsset = FindAsset(u, flavor, "FULL");
            u.UpdateAsset = FindAsset(u, flavor, "UPDATE");

            string kind = u.IsNewer
                ? ChooseInstallKind(u.LocalVersion, u.LatestVersion, u.PreviousVersion,
                    u.BaseVersion, u.UpdateAsset != null, u.FullAsset != null)
                : "";
            u.InstallAsset = kind == "UPDATE" ? u.UpdateAsset
                : kind == "FULL" ? u.FullAsset : null;

            if (!u.IsNewer)
                u.PackageNote = "The installed runner is already the latest release.";
            else if (u.InstallAsset == null)
                u.PackageNote = "No matching Windows package was found in this release.";
            else if (kind == "UPDATE")
                u.PackageNote = "Small UPDATE package (applies over v" + u.BaseVersion + ").";
            else if (u.BaseVersion.Length > 0)
                u.PackageNote = "FULL package (UPDATE packages only apply over v" + u.BaseVersion + ").";
            else
                u.PackageNote = "FULL package.";
            return u;
        }

        /// <summary>The version an UPDATE package applies over, read from release
        /// notes in either the old ("Shader Cache Impact vs vX") or the new
        /// ("Coming from vX or older") wording. "" when the notes do not say.</summary>
        public static string ParseBaseVersion(string body)
        {
            if (string.IsNullOrEmpty(body)) return "";
            string[] patterns = new string[]
            {
                @"Shader Cache Impact vs\s+`?v?(\d+(?:\.\d+){1,3})`?",
                @"applies over\s+`?v?(\d+(?:\.\d+){1,3})`?",
                @"only apply over\s+`?v?(\d+(?:\.\d+){1,3})`?",
                @"Coming from\s+`?v?(\d+(?:\.\d+){1,3})`?\s+or older"
            };
            foreach (string pattern in patterns)
            {
                Match m = Regex.Match(body, pattern, RegexOptions.IgnoreCase);
                if (m.Success) return NormalizeVersion(m.Groups[1].Value);
            }
            return "";
        }

        /// <summary>Stable versions from a releases-list JSON payload, newest first
        /// (release candidates and other suffixed tags excluded).</summary>
        public static List<string> ParseReleaseTags(string json)
        {
            List<string> versions = new List<string>();
            if (string.IsNullOrEmpty(json)) return versions;
            foreach (Match m in Regex.Matches(json,
                "\"tag_name\"\\s*:\\s*\"([^\"]+)\""))
            {
                string tag = UnescapeJson(m.Groups[1].Value).Trim();
                if (!Regex.IsMatch(tag, @"^v?\d+(?:\.\d+){1,3}$", RegexOptions.IgnoreCase))
                    continue;
                string version = NormalizeVersion(tag);
                bool seen = false;
                foreach (string existing in versions)
                    if (CompareVersions(existing, version) == 0) { seen = true; break; }
                if (!seen) versions.Add(version);
            }
            versions.Sort(delegate(string a, string b)
            {
                return CompareVersions(b, a);
            });
            return versions;
        }

        /// <summary>The stable release right before latestVersion in the chain, or "".</summary>
        public static string PreviousReleaseVersion(List<string> sortedDescStable,
            string latestVersion)
        {
            if (sortedDescStable == null || sortedDescStable.Count == 0 ||
                string.IsNullOrEmpty(latestVersion)) return "";
            for (int i = 0; i < sortedDescStable.Count; i++)
            {
                int cmp = CompareVersions(sortedDescStable[i], latestVersion);
                if (cmp == 0) return i + 1 < sortedDescStable.Count ? sortedDescStable[i + 1] : "";
                if (cmp < 0) return sortedDescStable[i];
            }
            return "";
        }

        /// <summary>
        /// Package kind for upgrading installedVersion to latestVersion: UPDATE only
        /// when the installed version is exactly the one before the latest (the
        /// release-chain predecessor, or the notes' apply-over base when the chain
        /// is unavailable); FULL for anything older; "" when up to date/ahead or
        /// when no usable package exists.
        /// </summary>
        public static string ChooseInstallKind(string installedVersion, string latestVersion,
            string previousVersion, string baseVersion, bool hasUpdate, bool hasFull)
        {
            if (string.IsNullOrEmpty(installedVersion) || string.IsNullOrEmpty(latestVersion))
                return "";
            if (CompareVersions(installedVersion, latestVersion) >= 0) return "";
            bool oneBehind = false;
            if (!string.IsNullOrEmpty(previousVersion) &&
                CompareVersions(installedVersion, previousVersion) == 0)
                oneBehind = true;
            if (!oneBehind && !string.IsNullOrEmpty(baseVersion) &&
                CompareVersions(installedVersion, baseVersion) == 0)
                oneBehind = true;
            if (oneBehind && hasUpdate) return "UPDATE";
            if (hasFull) return "FULL";
            return "";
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

                if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                {
                    u.ShaFileUrl = UnescapeJson(url);
                    continue;
                }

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

        /// <summary>Classifies a release asset filename by dash-separated tokens.
        /// Vendor tokens (amd/arc) appear alongside "windows" in the newer names
        /// (…-amd-windows-amd-…, …-arc-windows-arc-…), so they must win over the
        /// generic windows token — the old substring check filed Arc under NVIDIA.</summary>
        public static void ClassifyAsset(string name, out string kind, out string flavor)
        {
            kind = "";
            flavor = "";
            if (string.IsNullOrEmpty(name)) return;
            string lower = name.ToLowerInvariant();
            if (!lower.StartsWith("larp-")) return;

            bool hasAmd = false, hasArc = false, hasLinux = false, hasWindows = false;
            foreach (string token in lower.Split('-'))
            {
                if (token == "amd") hasAmd = true;
                else if (token == "arc") hasArc = true;
                else if (token == "linux") hasLinux = true;
                else if (token == "windows") hasWindows = true;
            }
            if (hasLinux && !hasWindows) flavor = "linux";
            else if (hasAmd) flavor = "amd";
            else if (hasArc) flavor = "arc";
            else if (hasWindows) flavor = "windows";
            else if (hasLinux) flavor = "linux";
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
            return AssetShaFromText(body, assetName);
        }

        /// <summary>Finds an asset's SHA-256 in text using any of the formats upstream
        /// has used: the old markdown table, plain "filename  HASH" lines (current
        /// notes), or standard sha256sum "HASH  filename" lines (SHA256SUMS.txt).</summary>
        public static string AssetShaFromText(string text, string assetName)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(assetName)) return "";
            string esc = Regex.Escape(assetName);
            Match m = Regex.Match(text,
                "\\|\\s*`?" + esc + "`?\\s*\\|[^|\\r\\n]*\\|\\s*`?([A-Fa-f0-9]{64})`?");
            if (m.Success) return m.Groups[1].Value;
            m = Regex.Match(text,
                "(?<![A-Za-z0-9._\\-])`?" + esc + "`?\\s+\\*?`?([A-Fa-f0-9]{64})\\b");
            if (m.Success) return m.Groups[1].Value;
            m = Regex.Match(text,
                "\\b([A-Fa-f0-9]{64})`?\\s+\\*?`?" + esc + "`?(?:\\s|$)");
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
