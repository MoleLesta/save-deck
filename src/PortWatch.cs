// SaveDeck - PortWatch status feed and runner-source probes.
// PortWatch is an external status page, not an update source: SaveDeck only reads
// its public tracker summary and shows links, never modifying profiles or runners.
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SaveDeck
{
    public sealed class PortWatchReport
    {
        public bool TrackerOk;
        public string TrackerError = "";
        public string Updated = "";
        public int Efforts = -1;
        public int News = -1;
        public int Removals = -1;
        public string InstalledSource = "NOT CHECKED";
        public string InstalledSourceDetail = "";
        public string VodkaSource = "NOT CHECKED";
        public bool VodkaInstalled;
        public bool TakedownReported;
    }

    public static class PortWatchProbe
    {
        public const string TrackerUrl = "https://portwatch-vi.xyz/data/tracker.json";
        public const string VodkaSlug = "skuza-oss/vodka";
        public const string VodkaReleasesUrl = "https://github.com/skuza-oss/vodka/releases";

        /// <summary>Fetches the public tracker summary and checks the current runner's
        /// release source plus VODKA's source. Safe to call on a background thread.</summary>
        public static PortWatchReport Load(RunnerInfo info, bool vodkaInstalled)
        {
            PortWatchReport r = new PortWatchReport();
            r.VodkaInstalled = vodkaInstalled;

            try
            {
                string json = Fetch(TrackerUrl, 7000);
                r.TrackerOk = !string.IsNullOrEmpty(json);
                if (r.TrackerOk)
                {
                    Match u = Regex.Match(json, @"""updated""\s*:\s*""([^""]+)""");
                    if (u.Success) r.Updated = u.Groups[1].Value;
                    r.Efforts = CountArrayItems(json, "efforts");
                    r.News = CountArrayItems(json, "news");
                    r.Removals = CountArrayItems(json, "nukedBuilds");
                    r.TakedownReported = Regex.IsMatch(json, "larpcity", RegexOptions.IgnoreCase) &&
                                         Regex.IsMatch(json, "takedown", RegexOptions.IgnoreCase);
                }
            }
            catch (Exception ex)
            {
                r.TrackerError = ShortError(ex);
            }

            string slug = info != null ? info.RepoSlug : "";
            if (slug.Length == 0)
            {
                r.InstalledSource = "NO SOURCE";
                r.InstalledSourceDetail = "No release repository is recorded for the installed runner.";
            }
            else
            {
                int code;
                string body = TryFetch("https://api.github.com/repos/" + slug, 5000, out code);
                if (code == 200)
                    r.InstalledSource = "LIVE";
                else if (code == 451)
                    r.InstalledSource = "BLOCKED";
                else if (code == 404)
                    r.InstalledSource = "NOT FOUND";
                else if (code > 0)
                    r.InstalledSource = "HTTP " + code;
                else
                    r.InstalledSource = "UNREACHABLE";
                r.InstalledSourceDetail = code == 200
                    ? "https://github.com/" + slug
                    : DescribeStatus(code);
            }

            int vodkaCode;
            string vodkaJson = TryFetch("https://api.github.com/repos/" + VodkaSlug + "/releases/latest", 5000, out vodkaCode);
            if (vodkaCode == 200)
            {
                Match tag = Regex.Match(vodkaJson ?? "", @"""tag_name""\s*:\s*""([^""]+)""");
                r.VodkaSource = tag.Success ? "LIVE " + tag.Groups[1].Value : "LIVE";
            }
            else if (vodkaCode == 451 || vodkaCode == 404)
                r.VodkaSource = "UNAVAILABLE";
            else if (vodkaCode > 0)
                r.VodkaSource = "HTTP " + vodkaCode;
            else
                r.VodkaSource = "UNREACHABLE";

            return r;
        }

        /// <summary>Human-readable reason for a GitHub HTTP status (or 0 for network failure).</summary>
        public static string DescribeStatus(int code)
        {
            if (code == 451) return "The repository is access-blocked (HTTP 451).";
            if (code == 404) return "The repository was not found (HTTP 404).";
            if (code == 403) return "GitHub rate-limited or refused the request (HTTP 403).";
            if (code > 0) return "The remote server returned HTTP " + code + ".";
            return "The remote server could not be reached.";
        }

        /// <summary>Counts the objects in a named top-level JSON array (e.g. "efforts").</summary>
        public static int CountArrayItems(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key)) return -1;
            Match m = Regex.Match(json, @"""" + Regex.Escape(key) + @"""\s*:\s*\[");
            if (!m.Success) return -1;
            int i = m.Index + m.Length - 1;
            int depth = 0;
            int objDepth = 0;
            int count = 0;
            bool inString = false;
            bool escaped = false;
            for (; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') { inString = true; continue; }
                if (c == '[') depth++;
                else if (c == ']')
                {
                    depth--;
                    if (depth == 0) break;
                }
                else if (c == '{')
                {
                    if (depth == 1 && objDepth == 0) count++;
                    objDepth++;
                }
                else if (c == '}') objDepth--;
            }
            return count;
        }

        internal static string Fetch(string url, int timeoutMs)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; }
            catch { }

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "SaveDeck/" + AppPaths.AppVersion;
            req.Accept = "application/json";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }

        private static string TryFetch(string url, int timeoutMs, out int statusCode)
        {
            statusCode = 0;
            try
            {
                string body = Fetch(url, timeoutMs);
                statusCode = 200;
                return body;
            }
            catch (WebException wex)
            {
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    statusCode = (int)resp.StatusCode;
                    try
                    {
                        using (StreamReader reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                            return reader.ReadToEnd();
                    }
                    catch { }
                }
                return "";
            }
            catch { return ""; }
        }

        private static string ShortError(Exception ex)
        {
            WebException wex = ex as WebException;
            if (wex != null)
            {
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null) return "HTTP " + (int)resp.StatusCode + ".";
                return "Could not reach PortWatch.";
            }
            return ex.Message ?? "Could not read PortWatch.";
        }
    }
}
