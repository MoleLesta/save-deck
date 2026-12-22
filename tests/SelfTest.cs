// Sandbox self-test for SaveDeck core logic. Not part of the shipped app.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;

namespace SaveDeck
{
    internal static class SelfTest
    {
        private static int passed = 0;
        private static int failed = 0;

        private static void Check(bool ok, string what)
        {
            if (ok) { passed++; Console.WriteLine("  ok   " + what); }
            else { failed++; Console.WriteLine("  FAIL " + what); }
        }

        private static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        private static void Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "cnf-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Run(root);
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("  EXCEPTION " + ex);
            }
            finally
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
            Console.WriteLine();
            Console.WriteLine(passed + " passed, " + failed + " failed");
            Environment.Exit(failed == 0 ? 0 : 1);
        }

        private static void Run(string root)
        {
            string runner = Path.Combine(root, "runner");
            string profiles = Path.Combine(runner, "profiles");
            string data = Path.Combine(runner, "data");
            string id = "7952987A";

            Write(Path.Combine(runner, "bin", "larp.exe"), "stub");
            Write(Path.Combine(runner, "options.ini"), "frame_rate = 60\nstream_budget = default\n");
            Write(Path.Combine(runner, "game-dir.txt"), Path.Combine(root, "game"));
            Write(Path.Combine(root, "game", "game_scarlett_master.exe"), "stub");

            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "alpha-save");
            Write(Path.Combine(profiles, "Alpha", id, "storage", "blob.dat"), "alpha-storage");
            Write(Path.Combine(profiles, "Alpha", id, "settings.ini"), "shared-settings-v1");
            Write(Path.Combine(profiles, "Beta", id, "saves", "slot1", "save.dat"), "beta-save");
            Write(Path.Combine(profiles, "Beta", id, "storage", "blob.dat"), "beta-storage");

            Junction.Create(data, Path.Combine(profiles, "Alpha"));

            AppConfig cfg = new AppConfig();
            cfg.RunnerDir = runner;
            cfg.TitleId = id;
            Manager m = new Manager(cfg);

            Console.WriteLine("Detection and listing");
            Check(m.IsReady, "runner detected (bin/larp.exe)");
            Check(m.TitleId == id, "title id kept as " + id);
            Check(m.ActiveProfile() == "Alpha", "active profile read from junction = Alpha");
            List<ProfileInfo> list = m.ListProfiles();
            Check(list.Count == 2, "two profiles listed");
            Check(list[0].Name == "Alpha" && list[1].Name == "Beta",
                "profiles keep a stable name order (activation does not reorder the list)");
            Check(list[0].HasSaves && list[0].HasStorage, "profile contents detected");

            Console.WriteLine("Newest save reporting");
            string alphaSaves = Path.Combine(profiles, "Alpha", id, "saves");
            string sarcDir = Path.Combine(alphaSaves, "slot1", "guid", "SARC0015~deadbeef", "v1961");
            string playerDir = Path.Combine(alphaSaves, "slot1", "guid", "Player~cafe", "v3");
            Write(Path.Combine(sarcDir, "0"), "sarc");
            Write(Path.Combine(playerDir, "0"), "player");
            File.SetLastWriteTime(Path.Combine(sarcDir, "0"), new DateTime(2026, 12, 6, 22, 35, 41));
            DateTime playerTime = DateTime.Now.AddMinutes(5);
            File.SetLastWriteTime(Path.Combine(playerDir, "0"), playerTime);
            ProfileInfo alphaInfo = m.GetProfile("Alpha");
            Check(alphaInfo.NewestSaveName == "Player" && alphaInfo.NewestSaveVersion == "v3",
                "newest save picks the most recently written container and strips its hash");
            Check(Math.Abs((alphaInfo.NewestSaveTime - playerTime).TotalSeconds) < 2,
                "newest save reports the exact write time");
            Check(alphaInfo.NewestStoryName == "SARC0015" && alphaInfo.NewestStoryVersion == "v1961",
                "newest story save is tracked separately from the newer Player write");
            Check(alphaInfo.NewestPlayerName == "Player" && alphaInfo.NewestPlayerVersion == "v3",
                "newest player write is tracked separately from story progress");
            // Remove the synthetic save tree so later file-count checks stay exact.
            try { Directory.Delete(Path.Combine(alphaSaves, "slot1", "guid"), true); } catch { }

            string deletedRunner = Path.Combine(root, "deleted-runner");
            Check(Runners.Detect(deletedRunner) == deletedRunner,
                "configured runner path is kept after its folder is deleted");
            Check(Runners.Detect("") != "",
                "an empty setting still auto-detects a runner");
            Check(Array.IndexOf(Runners.Candidates(),
                    Path.Combine(AppPaths.LocalAppData, "CNF-Larp-AMD")) >= 0,
                "runner detection includes the CNF-Larp-AMD install folder");

            Console.WriteLine("Switching");
            m.SetActive("Beta");
            Check(m.ActiveProfile() == "Beta", "data junction now points at Beta");
            Check(File.ReadAllText(Path.Combine(data, id, "saves", "slot1", "save.dat")) == "beta-save",
                "reading through data returns Beta's save");
            Check(Directory.Exists(Path.Combine(profiles, "Alpha", id, "saves", "slot1")),
                "switching did not delete the old profile");
            Check(File.Exists(Path.Combine(profiles, "Beta", id, "settings.ini")) &&
                  File.ReadAllText(Path.Combine(profiles, "Beta", id, "settings.ini")) == "shared-settings-v1",
                "settings.ini carried into the newly activated profile");

            File.WriteAllText(Path.Combine(profiles, "Beta", id, "settings.ini"), "shared-settings-v2");
            m.SetActive("Alpha");
            Check(File.ReadAllText(Path.Combine(profiles, "Alpha", id, "settings.ini")) == "shared-settings-v2",
                "latest settings.ini carried back, so graphics settings stay shared");
            m.SetActive("Beta");

            Console.WriteLine("Import (with junctioned storage, settings.ini and temp)");
            string realStorage = Path.Combine(root, "real-storage");
            Write(Path.Combine(realStorage, "cloud", "data.bin"), "cloud-data");
            string srcTitle = Path.Combine(root, "src", id);
            Write(Path.Combine(srcTitle, "saves", "0009000000000001", "player.bin"), "imported-save");
            Junction.Create(Path.Combine(srcTitle, "storage"), realStorage);
            Write(Path.Combine(srcTitle, "settings.ini"), "must-not-copy");
            Write(Path.Combine(srcTitle, "temp", "junk.tmp"), "must-not-copy");
            Write(Path.Combine(srcTitle, "crashes.log"), "must-not-copy");

            string found = Manager.FindImportTitle(Path.Combine(root, "src"), id);
            Check(found == srcTitle, "import source found from parent folder");

            ImportResult imp = m.Import(Path.Combine(root, "src"), "Imported", null);
            string impTitle = Path.Combine(profiles, "Imported", id);
            Check(File.ReadAllText(Path.Combine(impTitle, "saves", "0009000000000001", "player.bin")) == "imported-save",
                "saves merged");
            Check(File.ReadAllText(Path.Combine(impTitle, "storage", "cloud", "data.bin")) == "cloud-data",
                "junctioned storage followed and copied");
            Check(!File.Exists(Path.Combine(impTitle, "settings.ini")), "settings.ini not imported");
            Check(!Directory.Exists(Path.Combine(impTitle, "temp")), "temp not imported");
            Check(!File.Exists(Path.Combine(impTitle, "crashes.log")), "crashes.log not imported");
            Check(!Directory.Exists(Path.Combine(impTitle, id, id)), "no nested title folder");
            Check(imp.HadSettings && imp.HadTemp, "result reports ignored files");
            Check(imp.Bytes > 0, "bytes copied reported");

            Console.WriteLine("Duplicate, rename, delete");
            long dup = m.DuplicateProfile("Imported", "Imported copy", null);
            Check(dup > 0 && File.Exists(Path.Combine(profiles, "Imported copy", id, "saves", "0009000000000001", "player.bin")),
                "duplicate copied the save");
            m.RenameProfile("Imported copy", "Gamma");
            Check(Directory.Exists(Path.Combine(profiles, "Gamma")) && !Directory.Exists(Path.Combine(profiles, "Imported copy")),
                "rename moved the folder");

            m.DeleteProfile("Gamma");
            Check(!Directory.Exists(Path.Combine(profiles, "Gamma")),
                "delete permanently removes the profile folder");
            Check(!m.ListProfiles().Exists(delegate(ProfileInfo p) { return p.Name == "Gamma"; }),
                "deleted profile is gone from the list");

            Write(Path.Combine(profiles, "_backup_Old", id, "saves", "x.dat"), "x");
            List<ProfileInfo> withBackup = m.ListProfiles();
            Check(withBackup.Exists(delegate(ProfileInfo p) { return p.Name == "_backup_Old" && p.IsBackup; }),
                "_backup_ profiles are still listed (as backups)");

            Console.WriteLine("Delete safety");
            string external = Path.Combine(root, "external-store");
            Write(Path.Combine(external, "saves", "keep.dat"), "keep-me");
            string linkedProfile = Path.Combine(profiles, "Linked");
            Directory.CreateDirectory(linkedProfile);
            Junction.Create(Path.Combine(linkedProfile, id), external);
            m.DeleteProfile("Linked");
            Check(!Directory.Exists(linkedProfile), "delete removed a profile containing a junction");
            Check(File.Exists(Path.Combine(external, "saves", "keep.dat")),
                "delete did not touch the junction target");

            string oldDeletedName = "_deleted_Old_20200101-000000";
            Write(Path.Combine(profiles, oldDeletedName, id, "saves", "old.dat"), "old");
            Check(!m.ListProfiles().Exists(delegate(ProfileInfo p) { return p.Name == oldDeletedName; }),
                "legacy _deleted_ folders stay hidden from the list");
            int purged = m.PurgeRetired();
            Check(purged == 1 && !Directory.Exists(Path.Combine(profiles, oldDeletedName)),
                "purge permanently removes hidden deleted folders");
            Check(Directory.Exists(Path.Combine(profiles, "_backup_Old")),
                "purge leaves visible _backup_ profiles alone");

            bool refused = false;
            try { m.DeleteProfile("Beta"); } catch (InvalidOperationException) { refused = true; }
            Check(refused, "refuses to delete the active profile");

            Console.WriteLine("Profile state safety");
            string emptyProfile = Path.Combine(profiles, "Empty");
            string emptyTitle = Path.Combine(emptyProfile, id);
            Write(Path.Combine(emptyTitle, "temp", "crash.dmp"), new string('x', 4096));
            Write(Path.Combine(emptyTitle, "settings.ini"), "do-not-import");
            Directory.CreateDirectory(Path.Combine(emptyTitle, "saves"));
            Directory.CreateDirectory(Path.Combine(emptyTitle, "storage"));
            ProfileInfo empty = m.GetProfile("Empty");
            Check(empty != null && empty.HasTitle && empty.HasSaves && empty.HasStorage,
                "empty profile still reports its folders");
            Check(empty.SavesEmpty && !empty.SaveReady && !empty.SavesHaveFiles,
                "an empty saves folder is NOT reported as ready");
            Check(empty.StorageEmpty && !empty.StorageHaveFiles,
                "an empty storage folder is not reported as ready");

            ImportResult emptyImport = m.Import(emptyProfile, "ImportedEmpty", null);
            Check(emptyImport.Bytes == 0 && emptyImport.EmptySaves && emptyImport.EmptyStorage,
                "import reports an empty save source instead of pretending it worked");
            Check(!File.Exists(Path.Combine(profiles, "ImportedEmpty", id, "settings.ini")),
                "empty import still skips settings.ini");

            string gone = Path.Combine(root, "gone-store");
            Directory.CreateDirectory(gone);
            Junction.Create(Path.Combine(profiles, "Broken", id, "saves"), gone);
            Directory.Delete(gone, true);
            Write(Path.Combine(profiles, "Broken", id, "storage", "blob.dat"), "blob");
            ProfileInfo broken = m.GetProfile("Broken");
            Check(broken.SavesBroken && !broken.HasSaves && !broken.SaveReady,
                "a saves junction with a missing target is reported as broken");
            Check(FileUtil.IsBrokenLink(Path.Combine(profiles, "Broken", id, "saves")),
                "broken link helper detects the missing target");

            string externalTitle = Path.Combine(root, "external-title");
            Write(Path.Combine(externalTitle, "saves", "slot1", "save.dat"), "linked-save");
            Write(Path.Combine(externalTitle, "storage", "blob.dat"), "linked-blob");
            string linkedTitleProfile = Path.Combine(profiles, "LinkedTitle");
            Directory.CreateDirectory(linkedTitleProfile);
            Junction.Create(Path.Combine(linkedTitleProfile, id), externalTitle);
            ProfileInfo linkedProfileInfo = m.GetProfile("LinkedTitle");
            Check(linkedProfileInfo.HasTitle && linkedProfileInfo.SavesHaveFiles &&
                  linkedProfileInfo.StorageHaveFiles && linkedProfileInfo.SaveReady,
                "a profile whose title folder is a junction is read correctly");
            Check(FileUtil.DirectorySize(Path.Combine(linkedTitleProfile, id, "saves")) > 0,
                "profile size follows the junction");

            Console.WriteLine("Nested layout repair");
            string nestedProfile = Path.Combine(profiles, "Nested");
            string nestedTitle = Path.Combine(nestedProfile, "data", id);
            Write(Path.Combine(nestedTitle, "saves", "slot1", "save.dat"), "nested-save");
            Write(Path.Combine(nestedTitle, "storage", "blob.dat"), "nested-blob");
            Write(Path.Combine(nestedProfile, "data", ".lastplayed"), "123");
            ProfileInfo nested = m.GetProfile("Nested");
            Check(nested != null && nested.HasTitle && nested.SavesHaveFiles,
                "a nested data\\title folder is detected before activation");
            m.SetActive("Nested");
            Check(Directory.Exists(Path.Combine(profiles, "Nested", id, "saves", "slot1")),
                "nested title folder was promoted to the profile root");
            Check(!Directory.Exists(Path.Combine(profiles, "Nested", "data", id)),
                "the promoted nested title folder was removed");
            Check(File.ReadAllText(Path.Combine(data, id, "saves", "slot1", "save.dat")) == "nested-save",
                "the game's data junction now reads the nested save");
            Check(m.ActiveProfile() == "Nested", "nested profile became active");

            string doubleProfile = Path.Combine(profiles, "Double");
            string doubleTitle = Path.Combine(doubleProfile, "Double", id);
            Write(Path.Combine(doubleTitle, "saves", "slot1", "save.dat"), "double-save");
            Write(Path.Combine(doubleTitle, "storage", "blob.dat"), "double-blob");
            m.SetActive("Double");
            Check(File.Exists(Path.Combine(profiles, "Double", id, "saves", "slot1", "save.dat")),
                "a profile\\name\\title copy is promoted too");
            Check(File.ReadAllText(Path.Combine(data, id, "saves", "slot1", "save.dat")) == "double-save",
                "double-nested profile swaps to its real save");

            string contentsProfile = Path.Combine(profiles, "Contents");
            Write(Path.Combine(contentsProfile, "saves", "slot1", "save.dat"), "contents-save");
            Write(Path.Combine(contentsProfile, "storage", "blob.dat"), "contents-blob");
            ProfileInfo contents = m.GetProfile("Contents");
            Check(contents != null && contents.HasTitle && contents.SavesHaveFiles,
                "saves/storage copied directly into the profile are detected");
            m.SetActive("Contents");
            Check(File.Exists(Path.Combine(profiles, "Contents", id, "saves", "slot1", "save.dat")),
                "direct profile contents are promoted under the title folder");
            Check(File.ReadAllText(Path.Combine(data, id, "saves", "slot1", "save.dat")) == "contents-save",
                "direct-copy profile swaps to its real save");
            m.SetActive("Beta");

            Console.WriteLine("Linked alias import (Mhmd-style)");
            string mothStore = Path.Combine(root, "players", "Moth", id);
            Write(Path.Combine(mothStore, "saves", "slot1", "save.dat"), "moth-save");
            Write(Path.Combine(mothStore, "storage", "blob.dat"), "moth-blob");

            // An existing profile whose title folder is a junction into the other tool's store.
            string mothProfile = Path.Combine(profiles, "MothProfile");
            Directory.CreateDirectory(mothProfile);
            Junction.Create(Path.Combine(mothProfile, id), mothStore);

            // An alias player folder whose saves/storage junctions point at the same store.
            string aliasTitle = Path.Combine(root, "players", "Mhmd", id);
            Directory.CreateDirectory(aliasTitle);
            Junction.Create(Path.Combine(aliasTitle, "saves"), Path.Combine(mothStore, "saves"));
            Junction.Create(Path.Combine(aliasTitle, "storage"), Path.Combine(mothStore, "storage"));

            ProfileInfo mothInfo = m.GetProfile("MothProfile");
            Check(mothInfo != null && mothInfo.IsLinked && mothInfo.TitleLinked,
                "profile linked through a title junction is flagged Linked");
            Check(mothInfo.LinkedTarget != null &&
                  string.Equals(mothInfo.LinkedTarget.TrimEnd('\\'), mothStore.TrimEnd('\\'),
                      StringComparison.OrdinalIgnoreCase),
                "linked target resolves through the junction chain");
            Check(FileUtil.ResolveFinal(Path.Combine(aliasTitle, "saves")) != null,
                "junction resolver follows the alias saves folder");
            Check(FileUtil.CountReparsePoints(aliasTitle) == 2,
                "test source really contains two junctions");

            string sharing = m.FindProfileSharingTitle(aliasTitle);
            Check(sharing == "MothProfile",
                "alias source is recognised as the same data as an existing profile");

            ImportResult alias = m.Import(aliasTitle, "MhmdImport", null);
            Check(alias.IsLinked && alias.LinkedSavesTo.Length > 0 && alias.LinkedStorageTo.Length > 0,
                "import reports the source junctions");
            Check(alias.SameAsProfile == "MothProfile", "import reports the shared profile");
            Check(File.ReadAllText(Path.Combine(profiles, "MhmdImport", id, "saves", "slot1", "save.dat")) == "moth-save" &&
                  File.ReadAllText(Path.Combine(profiles, "MhmdImport", id, "storage", "blob.dat")) == "moth-blob",
                "linked source files were copied into the import");
            Check(FileUtil.CountReparsePoints(Path.Combine(profiles, "MhmdImport")) == 0 &&
                  alias.DestinationLinks == 0,
                "imported alias is a private tree with zero junctions");

            long mothSize = FileUtil.DirectorySize(Path.Combine(mothStore, "saves")) +
                            FileUtil.DirectorySize(Path.Combine(mothStore, "storage"));
            long aliasSize = FileUtil.DirectorySize(Path.Combine(profiles, "MhmdImport", id, "saves")) +
                             FileUtil.DirectorySize(Path.Combine(profiles, "MhmdImport", id, "storage"));
            Check(mothSize == aliasSize && aliasSize > 0,
                "alias import has the same size as the source (identical bytes)");

            Console.WriteLine("Switching isolation");
            m.SetActive("MhmdImport");
            File.WriteAllText(Path.Combine(data, id, "saves", "slot1", "save.dat"), "mhmd-progress");
            m.SetActive("MothProfile");
            Check(File.ReadAllText(Path.Combine(mothStore, "saves", "slot1", "save.dat")) == "moth-save",
                "playing the import did not write into the linked store");
            m.SetActive("MhmdImport");
            Check(File.ReadAllText(Path.Combine(data, id, "saves", "slot1", "save.dat")) == "mhmd-progress",
                "imported profile kept its own newer save");
            m.SetActive("MothProfile");
            File.WriteAllText(Path.Combine(data, id, "saves", "slot1", "save.dat"), "moth-progress");
            m.SetActive("MhmdImport");
            Check(File.ReadAllText(Path.Combine(data, id, "saves", "slot1", "save.dat")) == "mhmd-progress",
                "switching back and forth does not overwrite the imported save");

            m.SetActive("Beta");

            Console.WriteLine("Adopting a plain data folder");
            string runner2 = Path.Combine(root, "runner2");
            Write(Path.Combine(runner2, "bin", "larp.exe"), "stub");
            Write(Path.Combine(runner2, "data", id, "saves", "slot1", "save.dat"), "plain-data");
            Write(Path.Combine(runner2, "profiles", "Existing", id, "saves", "x.dat"), "x");
            AppConfig cfg2 = new AppConfig();
            cfg2.RunnerDir = runner2;
            cfg2.TitleId = id;
            Manager m2 = new Manager(cfg2);
            Check(m2.ActiveProfile() == null, "plain data folder reports no active profile");
            m2.SetActive("Existing");
            Check(Junction.IsJunction(Path.Combine(runner2, "data")), "plain data folder replaced by a junction");
            string adopted = Path.Combine(runner2, "profiles", "Imported");
            Check(File.Exists(Path.Combine(adopted, id, "saves", "slot1", "save.dat")),
                "old plain data was adopted into a profile, not deleted");
            Check(m2.ActiveProfile() == "Existing", "adopting then switched to the requested profile");

            Console.WriteLine("Runner version and update check");
            string versionRunner = Path.Combine(root, "runner-version");
            Write(Path.Combine(versionRunner, "bin", "larp.exe"), "stub");
            Write(Path.Combine(versionRunner, "BUILD.txt"),
                "LARP v1.2.3 - Windows (NVIDIA) [Stable]\n" +
                "Branch: main @ abcdef1234567890\n" +
                "Repo: https://github.com/example/runner\n");
            RunnerInfo versionInfo = RunnerUpdates.Detect(versionRunner);
            Check(versionInfo.Found && versionInfo.Version == "1.2.3", "runner version read from BUILD.txt");
            Check(versionInfo.Channel == "Stable" && versionInfo.Branch == "main" &&
                  versionInfo.Commit.StartsWith("abcdef"), "runner channel, branch and commit read");
            Check(versionInfo.RepoSlug == "example/runner", "runner GitHub repo read from BUILD.txt");

            string readmeRunner = Path.Combine(root, "runner-readme");
            Write(Path.Combine(readmeRunner, "bin", "larp.exe"), "stub");
            Write(Path.Combine(readmeRunner, "README.txt"), "larp v1.1.6 - Community Enhanced Fork\n");
            Check(RunnerUpdates.Detect(readmeRunner).Version == "1.1.6", "runner version falls back to README.txt");

            Check(RunnerUpdates.CompareVersions("1.1.11", "1.2.0") < 0, "newer runner version compares higher");
            Check(RunnerUpdates.CompareVersions("v1.2.0", "1.2.0") == 0, "leading v does not change version order");
            Check(RunnerUpdates.CompareVersions("1.10.0", "1.9.9") > 0, "versions compare numerically, not as text");

            Console.WriteLine("Runner update packages");
            string newBuildRunner = Path.Combine(root, "runner-new-build");
            string newBuildExe = Path.Combine(newBuildRunner, "bin", "larp.exe");
            Write(newBuildExe, "new-runner-stub");
            string newBuildSha = FileUtil.Sha256(newBuildExe);
            Write(Path.Combine(newBuildRunner, "BUILD.txt"),
                "LARP v1.2.0 (FULL - Windows NVIDIA (main))\n" +
                "Branch: main\n" +
                "Commit: e23da0ae27cf804464fc89789bd8dec8e0ba6374\n" +
                "Shader Cache Impact vs v1.1.12: FULL\n" +
                "larp.exe SHA-256: " + newBuildSha + "\n");
            RunnerInfo newBuildInfo = RunnerUpdates.Detect(newBuildRunner);
            Check(newBuildInfo.Version == "1.2.0" && newBuildInfo.Flavor == "windows" &&
                  newBuildInfo.FlavorLabel == "NVIDIA", "new BUILD.txt version and GPU flavour read");
            Check(newBuildInfo.Branch == "main" && newBuildInfo.Commit.StartsWith("e23da0a"),
                "new BUILD.txt branch and commit read");
            Check(newBuildInfo.Channel.Length == 0,
                "build descriptor is not mistaken for a channel");
            Check(RunnerUpdates.ReadExeSha(newBuildRunner) == newBuildSha,
                "runner exe SHA-256 read from BUILD.txt");

            string releaseJson = @"
{
  ""tag_name"": ""v1.2.0"",
  ""name"": ""LARP v1.2.0"",
  ""html_url"": ""https://github.com/example/runner/releases/tag/v1.2.0"",
  ""body"": ""## LARP v1.2.0\n> **Shader Cache Impact vs `v1.1.12`: FULL.**\n| File | Size | SHA-256 |\n| `larp-v1.2.0-windows-FULL.zip` | 127.17 MB | `07B2714965BA22CD8380D6C37F1D84743DE2919976A6185D3BE79D4A0A95BFD2` |\n| `larp-v1.2.0-windows-UPDATE.zip` | 16.65 MB | `CF42BEE6D19A7D09AE12636C96C152EC1D8A649B054B2CC01B9E2DCA6BD31516` |\n| `larp-v1.2.0-windows-amd-FULL.zip` | 127.71 MB | `5BCC72F036E68CCFC40F09EAD3B54F66CEE15918C176E16853772429097F498D` |\n| `larp-v1.2.0-windows-amd-UPDATE.zip` | 17.19 MB | `E65E5FAB36F8B91EEE92E719FE3BAFB429289E961B257C3522834883BEF02611` |"",
  ""assets"": [
    { ""url"": ""https://api.github.com/repos/x/releases/assets/1"", ""id"": 1, ""name"": ""larp-v1.2.0-linux-FULL.zip"", ""size"": 133386263, ""browser_download_url"": ""https://github.com/x/larp-v1.2.0-linux-FULL.zip"" },
    { ""url"": ""https://api.github.com/repos/x/releases/assets/2"", ""id"": 2, ""name"": ""larp-v1.2.0-windows-amd-UPDATE.zip"", ""size"": 18030001, ""browser_download_url"": ""https://github.com/x/larp-v1.2.0-windows-amd-UPDATE.zip"" },
    { ""url"": ""https://api.github.com/repos/x/releases/assets/3"", ""id"": 3, ""name"": ""larp-v1.2.0-windows-UPDATE.zip"", ""size"": 17460131, ""browser_download_url"": ""https://github.com/x/larp-v1.2.0-windows-UPDATE.zip"" },
    { ""url"": ""https://api.github.com/repos/x/releases/assets/4"", ""id"": 4, ""name"": ""larp-v1.2.0-windows-amd-FULL.zip"", ""size"": 133914613, ""browser_download_url"": ""https://github.com/x/larp-v1.2.0-windows-amd-FULL.zip"" },
    { ""url"": ""https://api.github.com/repos/x/releases/assets/5"", ""id"": 5, ""name"": ""larp-v1.2.0-windows-FULL.zip"", ""size"": 133344743, ""browser_download_url"": ""https://github.com/x/larp-v1.2.0-windows-FULL.zip"" }
  ]
}";

            RunnerInfo nv11 = new RunnerInfo();
            nv11.Version = "1.1.11";
            nv11.Flavor = "windows";
            RunnerUpdate nvUpdate = RunnerUpdates.ParseRelease(nv11, releaseJson);
            Check(nvUpdate.LatestVersion == "1.2.0" && nvUpdate.BaseVersion == "1.1.12" &&
                  nvUpdate.IsNewer, "release version and update base read from GitHub JSON");
            Check(nvUpdate.FullAsset != null && nvUpdate.FullAsset.Name == "larp-v1.2.0-windows-FULL.zip" &&
                  nvUpdate.FullAsset.Sha256.StartsWith("07B27149"),
                "NVIDIA FULL package and its SHA-256 selected");
            Check(nvUpdate.InstallAsset != null && nvUpdate.InstallAsset.Kind == "FULL",
                "v1.1.11 gets the FULL package, not the v1.1.12 UPDATE");

            RunnerInfo nv12 = new RunnerInfo();
            nv12.Version = "1.1.12";
            nv12.Flavor = "windows";
            Check(RunnerUpdates.ParseRelease(nv12, releaseJson).InstallAsset.Kind == "UPDATE",
                "v1.1.12 gets the smaller NVIDIA UPDATE package");

            RunnerInfo amd11 = new RunnerInfo();
            amd11.Version = "1.1.11";
            amd11.Flavor = "amd";
            RunnerUpdate amdUpdate = RunnerUpdates.ParseRelease(amd11, releaseJson);
            Check(amdUpdate.InstallAsset != null &&
                  amdUpdate.InstallAsset.Name == "larp-v1.2.0-windows-amd-FULL.zip",
                "AMD runner gets the AMD package");

            RunnerInfo current = new RunnerInfo();
            current.Version = "1.2.0";
            current.Flavor = "windows";
            RunnerUpdate currentUpdate = RunnerUpdates.ParseRelease(current, releaseJson);
            Check(!currentUpdate.IsNewer && currentUpdate.InstallAsset == null,
                "up-to-date runner has nothing to install");

            // --- v1.3.1-style release: new asset names, plain checksum lines,
            // hardware flavor must win, distance decides FULL vs UPDATE.
            Console.WriteLine("Runner hardware and distance selection");
            string arcRunner = Path.Combine(root, "runner-arc");
            Write(Path.Combine(arcRunner, "bin", "larp.exe"), "stub");
            Write(Path.Combine(arcRunner, "BUILD.txt"),
                "LarpCity v1.3.1 - Windows Intel Arc (FULL)\n");
            RunnerInfo arcInfo = RunnerUpdates.Detect(arcRunner);
            Check(arcInfo.Flavor == "arc" && arcInfo.FlavorLabel == "Intel Arc",
                "Intel Arc BUILD.txt flavor read");

            string ak, af;
            RunnerUpdates.ClassifyAsset("larp-v1.3.1-arc-windows-arc-FULL.zip", out ak, out af);
            Check(ak == "FULL" && af == "arc", "Arc asset classified as arc, not windows");
            RunnerUpdates.ClassifyAsset("larp-v1.3.1-amd-windows-amd-UPDATE.zip", out ak, out af);
            Check(ak == "UPDATE" && af == "amd", "AMD asset classified as amd");
            RunnerUpdates.ClassifyAsset("larp-v1.3.1-windows-FULL.zip", out ak, out af);
            Check(ak == "FULL" && af == "windows", "generic Windows asset classified as windows");

            Check(RunnerUpdates.AssetShaFromText(
                    "larp-v1.3.1-windows-FULL.zip 646510D49837CAD8B7EFC6ADB5B48A7E1ABCAD36DA95A07BEE05CDE66E6DD7A8",
                    "larp-v1.3.1-windows-FULL.zip") == "646510D49837CAD8B7EFC6ADB5B48A7E1ABCAD36DA95A07BEE05CDE66E6DD7A8",
                "plain filename-then-hash checksum line parsed");
            Check(RunnerUpdates.AssetShaFromText(
                    "48BAB3736681E32BF7BF2C4271A26DBAA7C0C32B3FC109EE647C818C0AC2B67B  larp-v1.3.1-windows-UPDATE.zip",
                    "larp-v1.3.1-windows-UPDATE.zip") == "48BAB3736681E32BF7BF2C4271A26DBAA7C0C32B3FC109EE647C818C0AC2B67B",
                "sha256sum hash-then-filename line parsed");
            Check(RunnerUpdates.ParseBaseVersion(
                    "Coming from v1.3.1-rc.4 (any platform): NONE. Coming from v1.3.0 or older: FULL, once.") == "1.3.0",
                "new notes wording yields the apply-over base version");

            List<string> tags = RunnerUpdates.ParseReleaseTags(
                "[{\"tag_name\":\"v1.3.1\"},{\"tag_name\":\"v1.3.1-rc.4\"}," +
                "{\"tag_name\":\"v1.3.0\"},{\"tag_name\":\"v1.2.6\"}]");
            Check(tags.Count == 3 && RunnerUpdates.PreviousReleaseVersion(tags, "1.3.1") == "1.3.0",
                "release chain predecessor is the previous stable version");
            Check(RunnerUpdates.ChooseInstallKind("1.3.0", "1.3.1", "1.3.0", "1.3.0", true, true) == "UPDATE" &&
                  RunnerUpdates.ChooseInstallKind("1.2.6", "1.3.1", "1.3.0", "1.3.0", true, true) == "FULL" &&
                  RunnerUpdates.ChooseInstallKind("1.3.1", "1.3.1", "1.3.0", "1.3.0", true, true) == "" &&
                  RunnerUpdates.ChooseInstallKind("1.3.0", "1.3.1", "", "1.3.0", true, true) == "UPDATE" &&
                  RunnerUpdates.ChooseInstallKind("1.2.6", "1.3.1", "", "1.3.0", true, false) == "" &&
                  RunnerUpdates.ChooseInstallKind("1.3.0", "1.3.1", "1.3.0", "", false, true) == "FULL",
                "one version behind gets UPDATE, further behind gets FULL");

            string picked;
            ulong gb = 1024UL * 1024UL * 1024UL;
            Check(RunnerUpdates.PickHardwareFlavor(
                    new string[] { "Meta Virtual Monitor", "Intel(R) UHD Graphics 770", "NVIDIA GeForce RTX 5090 Laptop GPU" },
                    new ulong[] { 0, 0, 24 * gb },
                    new string[] { "", "", "pci\\ven_10de&dev_2c58" }, out picked) == "windows" &&
                  picked.Contains("NVIDIA"),
                "physical NVIDIA adapter wins over virtual monitor and integrated Intel");
            Check(RunnerUpdates.PickHardwareFlavor(
                    new string[] { "Intel Arc A770", "AMD Radeon RX 7900 XTX" },
                    new ulong[] { 16 * gb, 24 * gb },
                    new string[] { "pci\\ven_8086", "pci\\ven_1002" }, out picked) == "amd",
                "bigger discrete AMD card wins over discrete Arc");
            Check(RunnerUpdates.PickHardwareFlavor(
                    new string[] { "AMD Radeon(TM) Graphics", "NVIDIA GeForce GTX 1650" },
                    new ulong[] { 16 * gb, 4 * gb },
                    new string[] { "pci\\ven_1002", "pci\\ven_10de" }, out picked) == "windows",
                "discrete NVIDIA wins over integrated AMD graphics");
            Check(RunnerUpdates.PickHardwareFlavor(
                    new string[] { "Intel(R) UHD Graphics" },
                    new ulong[] { 0 }, new string[] { "pci\\ven_8086" }, out picked) == "arc" &&
                  RunnerUpdates.PickHardwareFlavor(
                    new string[] { "Meta Virtual Monitor" },
                    new ulong[] { 0 }, new string[] { "" }, out picked) == "",
                "Intel-only machine is arc, virtual-only machine has no flavor");

            string release131 = @"
{
  ""tag_name"": ""v1.3.1"",
  ""name"": ""LARP v1.3.1"",
  ""html_url"": ""https://github.com/example/runner/releases/tag/v1.3.1"",
  ""body"": ""## v1.3.1\nComing from v1.3.0 or older: FULL, once.\n### Checksums (SHA-256)\nlarp-v1.3.1-windows-FULL.zip 646510D49837CAD8B7EFC6ADB5B48A7E1ABCAD36DA95A07BEE05CDE66E6DD7A8\nlarp-v1.3.1-windows-UPDATE.zip 48BAB3736681E32BF7BF2C4271A26DBAA7C0C32B3FC109EE647C818C0AC2B67B\nlarp-v1.3.1-amd-windows-amd-FULL.zip CC0A6FC2A5E7551D432A38A36B60C4F24F2ACA9F9630CE2B7064AAB55F50FA50\nlarp-v1.3.1-amd-windows-amd-UPDATE.zip 6F8BA3566C6250C236971159FBF3D913C2168178D2738FC8F3DC2D092F31C996\nlarp-v1.3.1-arc-windows-arc-FULL.zip 165A771190C5693CEB1F7D63743F861CF1EE8E04FFA4935EBC94BC4F14E17E2B\nlarp-v1.3.1-arc-windows-arc-UPDATE.zip 9261F0902AD991A871EA4375DD60F124C421F1578B18D68F6C45F0F63DCF5E43"",
  ""assets"": [
    { ""id"": 1, ""name"": ""larp-v1.3.1-amd-windows-amd-FULL.zip"", ""size"": 134476888, ""browser_download_url"": ""https://github.com/x/larp-v1.3.1-amd-windows-amd-FULL.zip"" },
    { ""id"": 2, ""name"": ""larp-v1.3.1-amd-windows-amd-UPDATE.zip"", ""size"": 18588424, ""browser_download_url"": ""https://github.com/x/larp-v1.3.1-amd-windows-amd-UPDATE.zip"" },
    { ""id"": 3, ""name"": ""larp-v1.3.1-arc-windows-arc-FULL.zip"", ""size"": 135903790, ""browser_download_url"": ""https://github.com/x/larp-v1.3.1-arc-windows-arc-FULL.zip"" },
    { ""id"": 4, ""name"": ""larp-v1.3.1-arc-windows-arc-UPDATE.zip"", ""size"": 20015327, ""browser_download_url"": ""https://github.com/x/larp-v1.3.1-arc-windows-arc-UPDATE.zip"" },
    { ""id"": 5, ""name"": ""larp-v1.3.1-windows-FULL.zip"", ""size"": 133940605, ""browser_download_url"": ""https://github.com/x/larp-v1.3.1-windows-FULL.zip"" },
    { ""id"": 6, ""name"": ""larp-v1.3.1-windows-UPDATE.zip"", ""size"": 18052269, ""browser_download_url"": ""https://github.com/x/larp-v1.3.1-windows-UPDATE.zip"" },
    { ""id"": 7, ""name"": ""SHA256SUMS.txt"", ""size"": 1174, ""browser_download_url"": ""https://github.com/x/SHA256SUMS.txt"" }
  ]
}";

            RunnerInfo nv130 = new RunnerInfo();
            nv130.Version = "1.3.0";
            nv130.Flavor = "amd"; // stale installed flavor: hardware must override it
            RunnerUpdate hwUpdate = RunnerUpdates.ParseRelease(nv130, release131, "windows", "1.3.0");
            Check(hwUpdate.FullAsset != null &&
                  hwUpdate.FullAsset.Name == "larp-v1.3.1-windows-FULL.zip" &&
                  hwUpdate.FullAsset.Sha256.StartsWith("646510D4"),
                "hardware NVIDIA picks the generic Windows FULL (not Arc) with its checksum");
            Check(hwUpdate.InstallAsset != null &&
                  hwUpdate.InstallAsset.Name == "larp-v1.3.1-windows-UPDATE.zip" &&
                  hwUpdate.InstallAsset.Sha256.StartsWith("48BAB373") &&
                  hwUpdate.ShaFileUrl.EndsWith("SHA256SUMS.txt"),
                "one version behind on matching hardware gets the NVIDIA UPDATE with checksum");

            RunnerInfo oldNv = new RunnerInfo();
            oldNv.Version = "1.2.6";
            oldNv.Flavor = "windows";
            RunnerUpdate oldUpdate = RunnerUpdates.ParseRelease(oldNv, release131, "windows", "1.3.0");
            Check(oldUpdate.InstallAsset != null && oldUpdate.InstallAsset.Kind == "FULL" &&
                  oldUpdate.InstallAsset.Name == "larp-v1.3.1-windows-FULL.zip",
                "more than one version behind gets the FULL package");

            RunnerUpdate arcUpdate = RunnerUpdates.ParseRelease(nv130, release131, "arc", "1.3.0");
            Check(arcUpdate.InstallAsset != null &&
                  arcUpdate.InstallAsset.Name == "larp-v1.3.1-arc-windows-arc-UPDATE.zip",
                "hardware Intel Arc picks the Arc UPDATE package");

            RunnerUpdate legacyAmd = RunnerUpdates.ParseRelease(nv130, release131);
            Check(legacyAmd.BaseVersion == "1.3.0" && legacyAmd.InstallAsset != null &&
                  legacyAmd.InstallAsset.Name == "larp-v1.3.1-amd-windows-amd-UPDATE.zip",
                "without hardware detection the installed flavor and notes base decide");

            Console.WriteLine("Runner install and rollback");
            string installRunner = Path.Combine(root, "runner-install");
            Write(Path.Combine(installRunner, "bin", "larp.exe"), "old-runner-exe");
            Write(Path.Combine(installRunner, "BUILD.txt"), "LARP v1.0.0 (FULL - Windows NVIDIA (main))\n");
            Write(Path.Combine(installRunner, "series-x.cmd"), "old-series-x");
            Write(Path.Combine(installRunner, "options.ini"), "frame_rate = 30\n");
            Write(Path.Combine(installRunner, "game-dir.txt"), "C:\\Game\n");
            Write(Path.Combine(installRunner, "profiles", "Alpha", "save.dat"), "alpha-save");
            Write(Path.Combine(installRunner, "data", "save.dat"), "active-save");

            string package = Path.Combine(root, "runner-package");
            string packageExe = Path.Combine(package, "bin", "larp.exe");
            Write(packageExe, "new-runner-exe");
            Write(Path.Combine(package, "BUILD.txt"),
                "LARP v9.9.9 (FULL - Windows NVIDIA (main))\n" +
                "larp.exe SHA-256: " + FileUtil.Sha256(packageExe) + "\n");
            Write(Path.Combine(package, "series-x.cmd"), "new-series-x");
            Write(Path.Combine(package, "options.ini"), "frame_rate = 999\n");
            Write(Path.Combine(package, "README.txt"), "new readme");

            string backupBase = Path.Combine(root, "runner-backups");
            RunnerInstallResult installResult = RunnerInstaller.InstallFromPackage(installRunner,
                package, "9.9.9", "1.0.0", null, backupBase);
            Check(installResult.Ok && installResult.NewVersion == "9.9.9" &&
                  installResult.BackupPath.Length > 0, "runner package installed and backed up");
            Check(File.ReadAllText(Path.Combine(installRunner, "bin", "larp.exe")) == "new-runner-exe",
                "runner the runner executable was replaced");
            Check(File.ReadAllText(Path.Combine(installRunner, "BUILD.txt")).Contains("v9.9.9"),
                "runner BUILD.txt was updated");
            Check(File.ReadAllText(Path.Combine(installRunner, "series-x.cmd")) == "new-series-x",
                "launch script was updated");
            Check(File.ReadAllText(Path.Combine(installRunner, "options.ini")) == "frame_rate = 30\n",
                "user options.ini was preserved");
            Check(File.ReadAllText(Path.Combine(installRunner, "game-dir.txt")) == "C:\\Game\n",
                "game-dir.txt was preserved");
            Check(File.ReadAllText(Path.Combine(installRunner, "profiles", "Alpha", "save.dat")) == "alpha-save" &&
                  File.ReadAllText(Path.Combine(installRunner, "data", "save.dat")) == "active-save",
                "profiles and data were not touched");
            Check(File.Exists(Path.Combine(installResult.BackupPath, "bin", "larp.exe")) &&
                  File.ReadAllText(Path.Combine(installResult.BackupPath, "bin", "larp.exe")) == "old-runner-exe",
                "backup holds the previous runner files");
            Check(Directory.GetDirectories(installRunner, ".cnf-old-*").Length == 0,
                "successful install leaves no temporary folders");

            string badPackage = Path.Combine(root, "runner-bad-package");
            Write(Path.Combine(badPackage, "bin", "larp.exe"), "bad-new-exe");
            Write(Path.Combine(badPackage, "BUILD.txt"),
                "LARP v9.9.9 (FULL - Windows NVIDIA (main))\n" +
                "larp.exe SHA-256: 0000000000000000000000000000000000000000000000000000000000000000\n");
            Write(Path.Combine(badPackage, "series-x.cmd"), "bad-series-x");
            Write(Path.Combine(badPackage, "CHANGELOG.txt"), "new notes");
            bool rolledBack = false;
            try
            {
                RunnerInstaller.InstallFromPackage(installRunner, badPackage, "9.9.9", "9.9.9",
                    null, backupBase);
            }
            catch (RunnerInstallException ex)
            {
                rolledBack = ex.RolledBack;
            }
            Check(rolledBack, "bad package reports that it rolled back");
            Check(File.ReadAllText(Path.Combine(installRunner, "bin", "larp.exe")) == "new-runner-exe",
                "rollback restored the previous the runner executable");
            Check(File.ReadAllText(Path.Combine(installRunner, "series-x.cmd")) == "new-series-x",
                "rollback restored the previous launch script");
            Check(File.ReadAllText(Path.Combine(installRunner, "options.ini")) == "frame_rate = 30\n",
                "rollback left the user options.ini alone");
            Check(!File.Exists(Path.Combine(installRunner, "CHANGELOG.txt")),
                "rollback removed a newly added root file");
            Check(Directory.GetDirectories(installRunner, ".cnf-old-*").Length == 0,
                "rollback leaves no temporary folders");

            // Interrupted-update recovery: a stale staging folder (the exact
            // failure a killed download leaves) no longer blocks the install.
            string recoveryPackage = Path.Combine(root, "runner-recovery-package");
            string recoveryPackageExe = Path.Combine(recoveryPackage, "bin", "larp.exe");
            Write(recoveryPackageExe, "new-runner-exe");
            Write(Path.Combine(recoveryPackage, "BUILD.txt"),
                "LARP v9.9.9 (FULL - Windows NVIDIA (main))\n" +
                "larp.exe SHA-256: " + FileUtil.Sha256(recoveryPackageExe) + "\n");
            Write(Path.Combine(recoveryPackage, "series-x.cmd"), "new-series-x");
            string staleStaging = Path.Combine(installRunner, ".cnf-staging-537955527f77414792dacc5a6a04a6da");
            Write(Path.Combine(staleStaging, "extract", "bin", "larp.exe"), "stale-extract-exe");
            RunnerInstallResult recoverStaging = RunnerInstaller.InstallFromPackage(
                installRunner, recoveryPackage, "9.9.9", "9.9.9", null, backupBase);
            Check(recoverStaging.Ok && !Directory.Exists(staleStaging) &&
                  File.ReadAllText(Path.Combine(installRunner, "bin", "larp.exe")) == "new-runner-exe",
                "stale staging folder from an interrupted update is cleaned and install proceeds");

            // Inconsistent runner (bin gone mid-swap): the old bin and root files
            // are restored from the leftovers first, then the update proceeds and
            // the recovered previous version ends up in the runner backup.
            string recoverRunner = Path.Combine(root, "runner-recover");
            string recoverOldFiles = Path.Combine(recoverRunner, ".cnf-old-files-0123456789abcdef0123456789abcdef");
            string recoverOldBin = Path.Combine(recoverRunner, ".cnf-old-bin-0123456789abcdef0123456789abcdef");
            // Real installer layout: runner\bin is MOVED onto .cnf-old-bin-*, so
            // the previous executable sits directly inside it (not in a bin\).
            string recoverOldExe = Path.Combine(recoverOldBin, "larp.exe");
            Write(recoverOldExe, "old-exe-recover");
            string recoverBuild = "LARP v1.0.0 (FULL - Windows NVIDIA (main))\n" +
                "larp.exe SHA-256: " + FileUtil.Sha256(recoverOldExe) + "\n";
            Write(Path.Combine(recoverOldFiles, "BUILD.txt"), recoverBuild);
            Write(Path.Combine(recoverOldFiles, "series-x.cmd"), "old-series-recover");
            Write(Path.Combine(recoverRunner, "BUILD.txt"),
                "LARP v9.9.9 (FULL - Windows NVIDIA (main))\n");
            Write(Path.Combine(recoverRunner, "series-x.cmd"), "broken-partial-series");
            Write(Path.Combine(recoverRunner, ".cnf-staging-fedcba9876543210fedcba9876543210", "junk.txt"), "junk");
            Write(recoveryPackageExe, "new-runner-exe"); // previous install moved the package bin
            RunnerInstallResult recovered = RunnerInstaller.InstallFromPackage(
                recoverRunner, recoveryPackage, "9.9.9", "1.0.0", null, backupBase);
            Check(recovered.Ok && recovered.NewVersion == "9.9.9" &&
                  File.ReadAllText(Path.Combine(recovered.BackupPath, "bin", "larp.exe")) == "old-exe-recover" &&
                  RunnerInstaller.FindInstallTemps(recoverRunner).Length == 0,
                "interrupted swap is rolled back from leftovers, then updated cleanly");

            // Truly inconsistent (no bin anywhere, BUILD sha matches nothing):
            // still refused, but the scratch staging is cleaned first.
            string brokenRunner = Path.Combine(root, "runner-broken");
            Write(Path.Combine(brokenRunner, "BUILD.txt"),
                "LARP v1.0.0 (FULL - Windows NVIDIA (main))\n" +
                "larp.exe SHA-256: 1111111111111111111111111111111111111111111111111111111111111111\n");
            string brokenStaging = Path.Combine(brokenRunner, ".cnf-staging-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
            Write(Path.Combine(brokenStaging, "junk.txt"), "junk");
            bool refusedBroken = false;
            Write(recoveryPackageExe, "new-runner-exe"); // previous install moved the package bin
            try
            {
                RunnerInstaller.InstallFromPackage(brokenRunner, recoveryPackage, "9.9.9", "1.0.0",
                    null, backupBase);
            }
            catch (RunnerInstallException) { refusedBroken = true; }
            Check(refusedBroken && !Directory.Exists(brokenStaging),
                "unrecoverable inconsistent runner is refused after staging cleanup");

            // The live install extracts its package into a .cnf-staging folder
            // INSIDE the runner folder; recovery must never delete that active
            // staging area (it deleted the live package's BUILD.txt, making the
            // package report no version), while stale staging is still cleaned.
            string liveRunner = Path.Combine(root, "runner-live-staging");
            string liveOldExe = Path.Combine(liveRunner, "bin", "larp.exe");
            Write(liveOldExe, "live-old-exe");
            Write(Path.Combine(liveRunner, "BUILD.txt"),
                "LARP v1.0.0 (FULL - Windows NVIDIA (main))\n" +
                "larp.exe SHA-256: " + FileUtil.Sha256(liveOldExe) + "\n");
            string liveStaging = Path.Combine(liveRunner,
                ".cnf-staging-bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
            string livePackage = Path.Combine(liveStaging, "extract", "Larp");
            string liveNewExe = Path.Combine(livePackage, "bin", "larp.exe");
            Write(liveNewExe, "live-new-exe");
            Write(Path.Combine(livePackage, "BUILD.txt"),
                "LarpCity v9.9.9 - Windows NVIDIA (UPDATE)\n" +
                "larp.exe SHA-256: " + FileUtil.Sha256(liveNewExe) + "\n");
            Write(Path.Combine(livePackage, "series-x.cmd"), "live-new-series");
            string deadStaging = Path.Combine(liveRunner,
                ".cnf-staging-cccccccccccccccccccccccccccccccc");
            Write(Path.Combine(deadStaging, "junk.txt"), "junk");
            RunnerInstallResult liveResult = RunnerInstaller.InstallFromPackage(
                liveRunner, livePackage, "9.9.9", "1.0.0", null, backupBase);
            Check(liveResult.Ok &&
                  File.ReadAllText(liveOldExe) == "live-new-exe" &&
                  Directory.Exists(liveStaging) && !Directory.Exists(deadStaging),
                "recovery preserves the active staging folder while cleaning stale ones");

            // UPDATE-package overlay: files the package does not carry (the
            // bin\dlss / bin\fsr / bin\D3D12 components) survive the install.
            Console.WriteLine("Runner component preservation and repair");
            string overlayRunner = Path.Combine(root, "runner-overlay");
            Write(Path.Combine(overlayRunner, "bin", "larp.exe"), "overlay-old-exe");
            Write(Path.Combine(overlayRunner, "bin", "dlss", "nvngx_dlss.dll"), "keep-dlss");
            Write(Path.Combine(overlayRunner, "bin", "dlss", "nvngx_dlssg.dll"), "keep-dlssg");
            Write(Path.Combine(overlayRunner, "bin", "fsr", "amd_fidelityfx_upscaler_dx12.dll"), "keep-fsr");
            Write(Path.Combine(overlayRunner, "bin", "D3D12", "D3D12Core.dll"), "keep-d3d12");
            Write(Path.Combine(overlayRunner, "bin", "custom.txt"), "keep-custom");
            Write(Path.Combine(overlayRunner, "BUILD.txt"), "LARP v1.0.0 (FULL - Windows NVIDIA (main))\n");
            Write(Path.Combine(overlayRunner, "series-x.cmd"), "old-series-overlay");
            string overlayPackage = Path.Combine(root, "runner-overlay-package");
            string overlayExe = Path.Combine(overlayPackage, "bin", "larp.exe");
            Write(overlayExe, "overlay-new-exe");
            Write(Path.Combine(overlayPackage, "bin", "shader-replace", "new.dat"), "shader");
            Write(Path.Combine(overlayPackage, "BUILD.txt"),
                "LarpCity v9.9.9 - Windows NVIDIA (UPDATE)\n" +
                "larp.exe SHA-256: " + FileUtil.Sha256(overlayExe) + "\n");
            Write(Path.Combine(overlayPackage, "series-x.cmd"), "new-series-overlay");
            string overlayBackupBase = Path.Combine(root, "runner-overlay-backups");
            RunnerInstallResult overlayResult = RunnerInstaller.InstallFromPackage(
                overlayRunner, overlayPackage, "9.9.9", "1.0.0", null, overlayBackupBase, true);
            Check(overlayResult.Ok &&
                  File.ReadAllText(Path.Combine(overlayRunner, "bin", "larp.exe")) == "overlay-new-exe" &&
                  File.ReadAllText(Path.Combine(overlayRunner, "bin", "dlss", "nvngx_dlssg.dll")) == "keep-dlssg" &&
                  File.ReadAllText(Path.Combine(overlayRunner, "bin", "fsr", "amd_fidelityfx_upscaler_dx12.dll")) == "keep-fsr" &&
                  File.ReadAllText(Path.Combine(overlayRunner, "bin", "D3D12", "D3D12Core.dll")) == "keep-d3d12" &&
                  File.ReadAllText(Path.Combine(overlayRunner, "bin", "custom.txt")) == "keep-custom",
                "UPDATE overlay installs new files and keeps components the package omits");
            Check(File.ReadAllText(Path.Combine(overlayResult.BackupPath, "bin", "larp.exe")) == "overlay-old-exe" &&
                  File.Exists(Path.Combine(overlayResult.BackupPath, "bin", "dlss", "nvngx_dlss.dll")),
                "overlay backup still holds the complete previous bin");

            string badOverlay = Path.Combine(root, "runner-bad-overlay-package");
            Write(Path.Combine(badOverlay, "bin", "larp.exe"), "bad-overlay-exe");
            Write(Path.Combine(badOverlay, "bin", "bad-only.dat"), "bad");
            Write(Path.Combine(badOverlay, "BUILD.txt"),
                "LarpCity v9.9.9 - Windows NVIDIA (UPDATE)\n" +
                "larp.exe SHA-256: 0000000000000000000000000000000000000000000000000000000000000000\n");
            Write(Path.Combine(badOverlay, "series-x.cmd"), "bad-series-overlay");
            bool overlayRolledBack = false;
            try
            {
                RunnerInstaller.InstallFromPackage(overlayRunner, badOverlay, "9.9.9", "9.9.9",
                    null, overlayBackupBase, true);
            }
            catch (RunnerInstallException ex) { overlayRolledBack = ex.RolledBack; }
            Check(overlayRolledBack &&
                  File.ReadAllText(Path.Combine(overlayRunner, "bin", "larp.exe")) == "overlay-new-exe" &&
                  File.ReadAllText(Path.Combine(overlayRunner, "bin", "dlss", "nvngx_dlss.dll")) == "keep-dlss" &&
                  File.ReadAllText(Path.Combine(overlayRunner, "series-x.cmd")) == "new-series-overlay" &&
                  !File.Exists(Path.Combine(overlayRunner, "bin", "bad-only.dat")),
                "failed UPDATE overlay rolls back completely, components included");

            // Install-time heal: the runner was ALREADY missing components before
            // the update, so the overlay had nothing to preserve; the finished
            // install restores them from an older runner backup immediately.
            string healRunner = Path.Combine(root, "runner-heal-on-install");
            Write(Path.Combine(healRunner, "bin", "larp.exe"), "heal-old-exe");
            Write(Path.Combine(healRunner, "BUILD.txt"), "LARP v1.0.0 (FULL - Windows NVIDIA (main))\n");
            Write(Path.Combine(healRunner, "series-x.cmd"), "heal-old-series");
            string healBackupBase = Path.Combine(root, "runner-heal-backups");
            string healBackupBin = Path.Combine(healBackupBase, "v0.9.0-20260101-000000-abcdef", "bin");
            Write(Path.Combine(healBackupBin, "dlss", "nvngx_dlss.dll"), "heal-dlss");
            Write(Path.Combine(healBackupBin, "dlss", "nvngx_dlssg.dll"), "heal-dlssg");
            Write(Path.Combine(healBackupBin, "fsr", "amd_fidelityfx_framegeneration_dx12.dll"), "heal-fsr-fg");
            Write(Path.Combine(healBackupBin, "fsr", "amd_fidelityfx_loader_dx12.dll"), "heal-fsr-loader");
            Write(Path.Combine(healBackupBin, "fsr", "amd_fidelityfx_upscaler_dx12.dll"), "heal-fsr-upscaler");
            Write(Path.Combine(healBackupBin, "D3D12", "D3D12Core.dll"), "heal-d3d12");
            string healPackage = Path.Combine(root, "runner-heal-package");
            string healExe = Path.Combine(healPackage, "bin", "larp.exe");
            Write(healExe, "heal-new-exe");
            Write(Path.Combine(healPackage, "BUILD.txt"),
                "LarpCity v9.9.9 - Windows NVIDIA (UPDATE)\n" +
                "larp.exe SHA-256: " + FileUtil.Sha256(healExe) + "\n");
            Write(Path.Combine(healPackage, "series-x.cmd"), "heal-new-series");
            RunnerInstallResult healResult = RunnerInstaller.InstallFromPackage(
                healRunner, healPackage, "9.9.9", "1.0.0", null, healBackupBase, true);
            Check(healResult.Ok &&
                  File.ReadAllText(Path.Combine(healRunner, "bin", "larp.exe")) == "heal-new-exe" &&
                  File.ReadAllText(Path.Combine(healRunner, "bin", "dlss", "nvngx_dlssg.dll")) == "heal-dlssg" &&
                  File.ReadAllText(Path.Combine(healRunner, "bin", "D3D12", "D3D12Core.dll")) == "heal-d3d12" &&
                  RunnerInstaller.MissingRunnerComponents(healRunner).Count == 0,
                "installing an UPDATE onto a component-broken runner heals components from the older backup");

            // Missing-component repair from the previous-runner backup: only
            // missing files are copied, existing ones are never overwritten.
            string repairRunner = Path.Combine(root, "runner-repair");
            Write(Path.Combine(repairRunner, "bin", "larp.exe"), "repair-exe");
            Write(Path.Combine(repairRunner, "bin", "dlss", "nvngx_dlss.dll"), "keep-existing-dlss");
            Write(Path.Combine(repairRunner, "BUILD.txt"), "LarpCity v1.3.1 - Windows NVIDIA (UPDATE)\n");
            string repairBackup = Path.Combine(root, "runner-repair-backups", "v1.3.0-token", "bin");
            Write(Path.Combine(repairBackup, "dlss", "nvngx_dlss.dll"), "backup-dlss");
            Write(Path.Combine(repairBackup, "dlss", "nvngx_dlssg.dll"), "backup-dlssg");
            Write(Path.Combine(repairBackup, "dlss", "nvngx_dlssd.dll"), "backup-dlssd");
            Write(Path.Combine(repairBackup, "fsr", "amd_fidelityfx_framegeneration_dx12.dll"), "backup-fsr-fg");
            Write(Path.Combine(repairBackup, "fsr", "amd_fidelityfx_loader_dx12.dll"), "backup-fsr-loader");
            Write(Path.Combine(repairBackup, "fsr", "amd_fidelityfx_upscaler_dx12.dll"), "backup-fsr-upscaler");
            Write(Path.Combine(repairBackup, "D3D12", "D3D12Core.dll"), "backup-d3d12");
            Write(Path.Combine(repairBackup, "D3D12", "d3d12SDKLayers.dll"), "backup-layers");
            Check(RunnerInstaller.MissingRunnerComponents(repairRunner).Count == 3,
                "missing DLSS, FSR and D3D12 components are all detected");
            RunnerInfo repairInfo = new RunnerInfo();
            repairInfo.Version = "1.3.1";
            ComponentRepairResult repaired = RunnerInstaller.RepairMissingComponents(
                repairRunner, repairInfo, null, Path.Combine(root, "runner-repair-backups"));
            Check(repaired.Ok && repaired.Source.Contains("backup") && repaired.FilesCopied == 7 &&
                  File.ReadAllText(Path.Combine(repairRunner, "bin", "dlss", "nvngx_dlss.dll")) == "keep-existing-dlss" &&
                  File.ReadAllText(Path.Combine(repairRunner, "bin", "dlss", "nvngx_dlssg.dll")) == "backup-dlssg" &&
                  File.ReadAllText(Path.Combine(repairRunner, "bin", "fsr", "amd_fidelityfx_upscaler_dx12.dll")) == "backup-fsr-upscaler" &&
                  File.ReadAllText(Path.Combine(repairRunner, "bin", "D3D12", "D3D12Core.dll")) == "backup-d3d12" &&
                  RunnerInstaller.MissingRunnerComponents(repairRunner).Count == 0,
                "repair restores only the missing files from the previous runner backup");

            // Silent startup healing: backup-only repair never downloads and
            // reports Ok=false (no throw) when no backup can supply the files;
            // with a suitable backup it heals without version info at all.
            string silentRunner = Path.Combine(root, "runner-silent-repair");
            Write(Path.Combine(silentRunner, "bin", "larp.exe"), "silent-exe");
            ComponentRepairResult silentMissed = RunnerInstaller.RepairMissingComponentsFromBackup(
                silentRunner, null, Path.Combine(root, "runner-silent-backups-empty"));
            Check(!silentMissed.Ok && silentMissed.FilesCopied == 0 &&
                  RunnerInstaller.MissingRunnerComponents(silentRunner).Count == 3,
                "backup-only repair without a backup downloads nothing and changes nothing");
            Write(Path.Combine(repairBackup, "msvcp140.dll"), "backup-msvcp");
            ComponentRepairResult silentHealed = RunnerInstaller.RepairMissingComponentsFromBackup(
                silentRunner, null, Path.Combine(root, "runner-repair-backups"));
            Check(silentHealed.Ok && silentHealed.FilesCopied == 9 &&
                  File.ReadAllText(Path.Combine(silentRunner, "bin", "msvcp140.dll")) == "backup-msvcp" &&
                  RunnerInstaller.MissingRunnerComponents(silentRunner).Count == 0,
                "backup-only repair heals missing components silently at startup");

            // Selective extraction (the FULL-package download path): only missing
            // component files are copied, traversal entries are refused.
            string extractRunner = Path.Combine(root, "runner-extract");
            Write(Path.Combine(extractRunner, "bin", "larp.exe"), "extract-existing-exe");
            Write(Path.Combine(extractRunner, "bin", "dlss", "nvngx_dlss.dll"), "extract-existing-dlss");
            Write(Path.Combine(extractRunner, "bin", "vcruntime140.dll"), "extract-existing-vcruntime");
            string extractZip = Path.Combine(root, "extract-test.zip");
            using (FileStream zipStream = new FileStream(extractZip, FileMode.Create))
            using (ZipArchive archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
            {
                string[][] entries = new string[][]
                {
                    new string[] { "Larp/bin/larp.exe", "zip-exe" },
                    new string[] { "Larp/bin/dlss/nvngx_dlss.dll", "zip-dlss-existing" },
                    new string[] { "Larp/bin/dlss/nvngx_dlssg.dll", "zip-dlssg" },
                    new string[] { "Larp/bin/fsr/amd_fidelityfx_upscaler_dx12.dll", "zip-fsr" },
                    new string[] { "Larp/bin/msvcp140.dll", "zip-msvcp" },
                    new string[] { "Larp/bin/vcruntime140.dll", "zip-vcruntime-existing" },
                    new string[] { "Larp/bin/dlss/../../evil.txt", "evil" }
                };
                foreach (string[] item in entries)
                {
                    ZipArchiveEntry entry = archive.CreateEntry(item[0]);
                    using (StreamWriter writer = new StreamWriter(entry.Open()))
                        writer.Write(item[1]);
                }
            }
            int extracted = RunnerInstaller.ExtractMissingComponents(extractZip, extractRunner,
                new List<string> { "bin\\dlss", "bin\\fsr" });
            Check(extracted == 2 &&
                  File.ReadAllText(Path.Combine(extractRunner, "bin", "larp.exe")) == "extract-existing-exe" &&
                  File.ReadAllText(Path.Combine(extractRunner, "bin", "dlss", "nvngx_dlss.dll")) == "extract-existing-dlss" &&
                  File.ReadAllText(Path.Combine(extractRunner, "bin", "dlss", "nvngx_dlssg.dll")) == "zip-dlssg" &&
                  File.ReadAllText(Path.Combine(extractRunner, "bin", "fsr", "amd_fidelityfx_upscaler_dx12.dll")) == "zip-fsr" &&
                  !File.Exists(Path.Combine(root, "evil.txt")) &&
                  !File.Exists(Path.Combine(extractRunner, "evil.txt")),
                "selective extraction copies only missing components and refuses traversal");
            int runtimeExtracted = RunnerInstaller.ExtractBinRuntimeFiles(extractZip, extractRunner);
            Check(runtimeExtracted == 1 &&
                  File.ReadAllText(Path.Combine(extractRunner, "bin", "msvcp140.dll")) == "zip-msvcp" &&
                  File.ReadAllText(Path.Combine(extractRunner, "bin", "vcruntime140.dll")) == "extract-existing-vcruntime",
                "bin runtime extraction copies only missing VC++ DLLs");

            Console.WriteLine("Display modes, overlays and launch configuration");
            Check(Manager.NormalizeDisplayMode("windowed") == "windowed", "windowed display mode kept");
            Check(Manager.NormalizeDisplayMode("fullscreen") == "fullscreen", "fullscreen display mode kept");
            Check(Manager.NormalizeDisplayMode("borderless") == "fullscreen", "legacy borderless maps to fullscreen");
            Check(Manager.NormalizeDisplayMode("exclusive") == "fullscreen", "legacy exclusive maps to fullscreen");
            Check(Manager.NormalizeDisplayMode("nonsense") == "windowed", "unknown display mode falls back to windowed");
            Check(Manager.NormalizeFrameGen("2") == "2x", "frame gen 2 normalizes");
            Check(Manager.NormalizeFrameGen("3x") == "3x", "frame gen 3x keeps");
            Check(Manager.NormalizeFrameGen("4") == "4x", "frame gen 4 normalizes");
            Check(Manager.NormalizeFrameGen("bad") == "off", "frame gen invalid defaults off");
            Check(Manager.FrameGenIndex("3x") == 2 && Manager.FrameGenFromIndex(3) == "4x",
                "frame gen index round-trips");
            Check(Manager.NormalizeFrameRateCap("default") == "default", "frame cap default kept");
            Check(Manager.NormalizeFrameRateCap("120") == "120", "frame cap numeric kept");
            Check(Manager.NormalizeFrameRateCap("0") == "default", "frame cap invalid falls back");
            Check(Manager.NormalizeFrameRateCap("2000") == "default", "frame cap out of range falls back");
            Check(Manager.NormalizeFrameRateCap("75") == "default", "frame cap outside the offered list falls back");

            string configPath = Path.Combine(root, "app-settings.ini");
            AppConfig round = new AppConfig();
            round.DisplayMode = "borderless";
            round.FpsOverlay = true;
            round.HideMapCursor = true;
            round.ControllerPrompts = true;
            round.FrameGen = "3x";
            round.FrameRateCap = "120";
            round.Save(configPath);
            AppConfig roundTrip = AppConfig.Load(configPath);
            Check(roundTrip.FpsOverlay && roundTrip.HideMapCursor && roundTrip.ControllerPrompts,
                "FPS counter, hide-map-cursor and controller-prompts settings survive a save/load round trip");
            // Legacy "mapmouse" meant "show the map cursor" (1 = shown). The new
            // "hidemapcursor" must invert it so existing settings keep their exact
            // in-game behaviour, and the new key must win when both are present.
            string legacyHidden = Path.Combine(root, "legacy-mapmouse-off.ini");
            Write(legacyHidden, "mapmouse=0\n");
            Check(AppConfig.Load(legacyHidden).HideMapCursor,
                "legacy mapmouse=0 (cursor hidden) migrates to HideMapCursor on");
            string legacyShown = Path.Combine(root, "legacy-mapmouse-on.ini");
            Write(legacyShown, "mapmouse=1\n");
            Check(!AppConfig.Load(legacyShown).HideMapCursor,
                "legacy mapmouse=1 (cursor shown) migrates to HideMapCursor off");
            string legacyBoth = Path.Combine(root, "legacy-mapmouse-both.ini");
            Write(legacyBoth, "mapmouse=1\nhidemapcursor=1\n");
            Check(AppConfig.Load(legacyBoth).HideMapCursor,
                "new hidemapcursor key wins over the legacy mapmouse key");
            Check(Manager.NormalizeFrameGen(roundTrip.FrameGen) == "3x",
                "frame gen setting survives a save/load round trip");
            Check(Manager.NormalizeFrameRateCap(roundTrip.FrameRateCap) == "120",
                "frame cap setting survives a save/load round trip");
            Check(Manager.NormalizeDisplayMode(roundTrip.DisplayMode) == "fullscreen",
                "saved legacy display mode still maps to fullscreen");

            Write(Path.Combine(runner, "options.ini"), "frame_rate = 40\nstream_budget = 2000\n");
            cfg.SeriesX = false;
            cfg.DisplayMode = "borderless";
            cfg.FpsOverlay = false;
            cfg.HideMapCursor = true;
            cfg.ControllerPrompts = false;
            cfg.FrameGen = "off";
            cfg.FrameRateCap = "default";
            Manager m3 = new Manager(cfg);
            string outLog, errLog;
            ProcessStartInfo psi = m3.BuildStartInfo(out outLog, out errLog);
            Check(psi.FileName == Path.Combine(runner, "bin", "larp.exe"), "launch runs bin/larp.exe");
            Check(psi.WorkingDirectory == runner, "launch working directory is the runner");
            Check(psi.Arguments.Contains("--execute") && psi.Arguments.Contains("game_scarlett_master.exe"),
                "launch asks larp.exe to run the game");
            Check(psi.Arguments.Contains("--console series-s"), "Series S passed through");
            Check(psi.Arguments.Contains("--stream-budget 2000"), "stream budget read from options.ini");
            Check(psi.Arguments.EndsWith("-- -skipToIIS"), "intro skipped like series-x.cmd");
            Check(psi.EnvironmentVariables["LARP_DISPLAY_MODE"] == "fullscreen",
                "legacy borderless setting launches in fullscreen");
            Check(psi.EnvironmentVariables["LARP_MAP_MOUSE"] == "0", "hide map cursor on is passed as LARP_MAP_MOUSE=0");
            Check(psi.EnvironmentVariables["LARP_PROMPTS"] == "auto", "controller prompts off leaves LARP_PROMPTS=auto");
            Check(!psi.EnvironmentVariables.ContainsKey("LARP_PERF_OVERLAY"),
                "FPS counter is not enabled unless selected");
            Check(!psi.EnvironmentVariables.ContainsKey("LARP_FRAME_GENERATION"),
                "frame gen is not forced when off");
            Check(psi.EnvironmentVariables["LARP_DATA_DIR"] == data, "game data dir is the profile junction");
            Check(psi.EnvironmentVariables["LARP_FRAME_RATE"] == "40", "frame rate read from options.ini when cap is default");
            Check(psi.EnvironmentVariables["LARP_CACHE_DIR"] == Path.Combine(runner, "cache"), "cache dir set");
            HashSet<string> allowed = new HashSet<string>();
            allowed.Add("LARP_CACHE_DIR"); allowed.Add("LARP_DATA_DIR"); allowed.Add("LARP_FRAME_RATE");
            allowed.Add("LARP_DLSS_PATH"); allowed.Add("LARP_FSR_PATH"); allowed.Add("LARP_DS_TRIGGERS");
            allowed.Add("LARP_PROMPTS"); allowed.Add("LARP_TRAINER"); allowed.Add("LARP_DISPLAY_MODE");
            allowed.Add("LARP_PERF_OVERLAY"); allowed.Add("LARP_MAP_MOUSE");
            allowed.Add("LARP_FRAME_GENERATION"); allowed.Add("LARP_FRAME_GENERATOR");
            allowed.Add("LARP_UPSCALER"); allowed.Add("LARP_REFLEX");
            bool unexpected = false;
            foreach (string key in psi.EnvironmentVariables.Keys)
                if (key.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase) && !allowed.Contains(key))
                    unexpected = true;
            Check(!unexpected, "no stray LARP_* variables leak in");
            Check(outLog.EndsWith("play.log") && errLog.EndsWith("play.log.err"), "console logs mirror launch.ps1");

            cfg.SeriesX = true;
            cfg.DisplayMode = "fullscreen";
            cfg.FpsOverlay = true;
            cfg.HideMapCursor = false;
            cfg.ControllerPrompts = true;
            cfg.FrameGen = "3x";
            cfg.FrameRateCap = "120";
            ProcessStartInfo psiX = new Manager(cfg).BuildStartInfo(out outLog, out errLog);
            Check(!psiX.Arguments.Contains("--console"), "Series X is the default (no --console)");
            Check(psiX.EnvironmentVariables["LARP_DISPLAY_MODE"] == "fullscreen", "fullscreen passed through");
            Check(psiX.EnvironmentVariables["LARP_PERF_OVERLAY"] == "mini",
                "FPS counter env var set to the one-line size");
            Check(!psiX.EnvironmentVariables.ContainsKey("LARP_MAP_MOUSE"),
                "hide map cursor off leaves LARP_MAP_MOUSE unset");
            Check(psiX.EnvironmentVariables["LARP_PROMPTS"] == "xbox",
                "controller prompts on forces LARP_PROMPTS=xbox");
            Check(psiX.EnvironmentVariables["LARP_FRAME_GENERATION"] == "3x",
                "frame gen multiplier passed through");
            Check(psiX.EnvironmentVariables["LARP_FRAME_GENERATOR"] == "dlss",
                "frame gen uses DLSS generator");
            Check(psiX.EnvironmentVariables["LARP_UPSCALER"] == "dlss",
                "frame gen forces DLSS upscaler");
            Check(psiX.EnvironmentVariables["LARP_REFLEX"] == "on",
                "frame gen enables Reflex");
            Check(psiX.EnvironmentVariables["LARP_FRAME_RATE"] == "120",
                "frame cap overrides options.ini frame rate");

            Console.WriteLine("Isolated save backups");
            cfg.BackupDir = Path.Combine(root, "save-backups");
            cfg.BackupsEnabled = true;
            cfg.BackupKeep = 3;
            Check(SaveBackups.IsIsolated(cfg.BackupDir, runner),
                "a backup folder outside the runner is allowed");
            Check(!SaveBackups.IsIsolated(Path.Combine(runner, "backups"), runner),
                "a backup folder inside the runner is refused");
            string fallbackRoot = SaveBackups.ResolveRoot(Path.Combine(runner, "backups"), runner);
            Check(SaveBackups.IsIsolated(fallbackRoot, runner),
                "an unsafe backup folder falls back outside the runner");

            m.SetActive("Alpha");
            BackupInfo firstBackup = m.BackupProfile("Alpha", "manual", null);
            Check(firstBackup != null && Directory.Exists(firstBackup.Dir),
                "manual backup created");
            Check(firstBackup.Files >= 3 && firstBackup.Bytes > 0 && firstBackup.HasSettings,
                "whole-profile backup copied saves, storage and preserved settings.ini");
            Check(File.ReadAllText(Path.Combine(firstBackup.Dir, "settings.ini")) == "shared-settings-v2",
                "backup preserved the profile settings content");
            Check(File.ReadAllText(Path.Combine(firstBackup.Dir, "saves", "slot1", "save.dat")) == "alpha-save",
                "backup holds the save bytes");
            Check(SaveBackups.Latest(cfg.BackupDir, "Alpha").Dir == firstBackup.Dir,
                "the newest backup is listed");

            BackupAttempt unchanged = m.AutoBackup("Alpha", "after game", null);
            Check(unchanged.Skipped && unchanged.Backup == null,
                "an unchanged save is not snapshotted twice");

            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "alpha-save-2");
            BackupAttempt changedBackup = m.AutoBackup("Alpha", "after game", null);
            Check(changedBackup.Backup != null, "a changed save triggers a new snapshot");

            for (int i = 0; i < 5; i++)
            {
                Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "alpha-run-" + i);
                m.BackupProfile("Alpha", "manual", null);
            }
            Check(m.ListBackups("Alpha").Count == 2 &&
                  m.ListBackups("Alpha")[0].IsLatest && m.ListBackups("Alpha")[1].IsPrevious,
                "rolling backups keep latest plus the previous generation per profile");
            Check(Directory.GetDirectories(SaveBackups.ProfileRoot(cfg.BackupDir, "Alpha")).Length == 2 &&
                  File.ReadAllText(Path.Combine(m.ListBackups("Alpha")[1].Dir, "saves", "slot1", "save.dat")) == "alpha-run-3",
                "previous holds the generation latest replaced");
            Check(changedBackup.Backup.Dir == firstBackup.Dir,
                "every backup updates the same rolling folder in place");
            Check(File.ReadAllText(Path.Combine(firstBackup.Dir, "saves", "slot1", "save.dat")) == "alpha-run-4",
                "the rolling snapshot holds the newest save");

            BackupInfo restorePoint = m.ListBackups("Alpha")[0];
            string targetContent = File.ReadAllText(Path.Combine(restorePoint.Dir, "saves", "slot1", "save.dat"));
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "state-to-replace");
            Write(Path.Combine(profiles, "Alpha", id, "settings.ini"), "keep-me");
            RestoreResult restored = m.RestoreBackup("Alpha", restorePoint, null);
            Check(restored != null && restored.Bytes > 0, "restore reports the copied bytes");
            Check(File.ReadAllText(Path.Combine(profiles, "Alpha", id, "settings.ini")) == "keep-me" &&
                  !restored.SettingsRestored,
                "restore never overwrites an existing profile's shared settings.ini");
            Check(File.ReadAllText(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat")) == targetContent,
                "restore replaced the saves with the snapshot");
            Check(m.ListBackups("Alpha").Exists(delegate(BackupInfo b) { return b.Kind == "before restore"; }),
                "restore wrote a safety snapshot first");

            BackupInfo deletedPoint = m.BackupProfile("Alpha", "manual", null);
            string deletedContent = File.ReadAllText(
                Path.Combine(deletedPoint.Dir, "saves", "slot1", "save.dat"));
            m.SetActive("Beta");
            m.DeleteProfile("Alpha");
            Check(!Directory.Exists(Path.Combine(profiles, "Alpha")), "deleted profile folder is gone");
            Check(m.ListBackups("Alpha").Count > 0, "backups remain after the profile is deleted");
            Check(m.ListBackupProfiles().Exists(delegate(string n) { return n == "Alpha"; }),
                "a deleted profile is still offered from its backups");
            RestoreResult recreated = m.RestoreBackup("Alpha", deletedPoint, null);
            Check(recreated != null && Directory.Exists(Path.Combine(profiles, "Alpha", id, "saves")),
                "restoring a deleted profile recreates its folder");
            Check(File.ReadAllText(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat")) == deletedContent,
                "restored deleted profile holds the snapshot's save");
            Check(File.Exists(Path.Combine(profiles, "Alpha", id, "settings.ini")) &&
                  File.ReadAllText(Path.Combine(profiles, "Alpha", id, "settings.ini")) == "keep-me" &&
                  recreated.SettingsRestored,
                "recreated profile gets its preserved settings.ini back (whole-profile restore)");

            BackupInfo forLinked = m.BackupProfile("Alpha", "manual", null);
            bool restoreRefused = false;
            try { m.RestoreBackup("LinkedTitle", forLinked, null); }
            catch (InvalidOperationException) { restoreRefused = true; }
            Check(restoreRefused, "restore refuses a linked profile");

            BackupInfo foreign = new BackupInfo();
            foreign.Dir = Path.Combine(root, "not-a-managed-backup");
            Directory.CreateDirectory(foreign.Dir);
            bool deleteRefused = false;
            try { m.DeleteBackup(foreign); }
            catch (InvalidOperationException) { deleteRefused = true; }
            Check(deleteRefused && Directory.Exists(foreign.Dir),
                "deleting a folder outside the managed snapshots is refused");
            Check(!SaveBackups.IsManagedSnapshot(cfg.BackupDir, foreign.Dir),
                "an unmanaged folder is not treated as a snapshot");

            BackupInfo betaBackup = m.BackupProfile("Beta", "manual", null);
            string betaTitleKeep = Path.Combine(root, "beta-title-keep");
            FileUtil.CopyTree(Path.Combine(profiles, "Beta", id), betaTitleKeep, null, "keep");
            // Beta is active here (junction); a permanent delete of its last backup
            // is refused while active, so switch away first (Alpha was recreated above).
            m.SetActive("Alpha");
            m.DeleteBackup(betaBackup);
            Check(m.ListBackups("Beta").Count == 0 &&
                  !Directory.Exists(SaveBackups.ProfileRoot(cfg.BackupDir, "Beta")) &&
                  m.GetProfile("Beta") == null && !Directory.Exists(Path.Combine(profiles, "Beta")),
                "deleting the last backup removes the backup entry and the profile itself");
            // Recreate the identical title folder so the tombstone checks below
            // exercise exactly the same save content that was deleted.
            FileUtil.CopyTree(betaTitleKeep, Path.Combine(profiles, "Beta", id), null, "restore");

            // Deleted-backup tombstone: automatic paths must not resurrect the exact
            // content the user just deleted (startup/idle/after-game sync), while a
            // real save change is protected again.
            BackupAttempt suppressed = m.AutoBackup("Beta", "auto sync", null);
            Check(suppressed.Backup == null && suppressed.Skipped &&
                  m.ListBackups("Beta").Count == 0 && !m.NeedsBackup("Beta"),
                "auto-backup does not recreate a deliberately deleted backup");
            Write(Path.Combine(profiles, "Beta", id, "saves", "slot1", "save.dat"), "beta-after-delete");
            BackupAttempt afterChange = m.AutoBackup("Beta", "auto sync", null);
            Check(afterChange.Backup != null && m.ListBackups("Beta").Count == 1 &&
                  SaveBackups.DeletedStamp(cfg.BackupDir, "Beta").Length == 0,
                "changed saves are backed up again after a deletion (tombstone lifted)");

            // Legacy backup-root migration: the old "CNF Save Backups" folder is
            // physically renamed to the current name; when both hold snapshots,
            // nothing is merged or deleted.
            string migParent = Path.Combine(root, "mig-roots");
            string migLegacy = Path.Combine(migParent, "CNF Save Backups");
            string migNew = Path.Combine(migParent, "SaveDeck Save Backups");
            Directory.CreateDirectory(Path.Combine(migLegacy, "snapshots", "Beta", "latest"));
            File.WriteAllText(Path.Combine(migLegacy, "snapshots", "Beta", "latest", "backup.ini"), "fake");
            Check(SaveBackups.MigrateLegacyRoot(migNew, migLegacy) &&
                  !Directory.Exists(migLegacy) &&
                  Directory.Exists(Path.Combine(migNew, "snapshots", "Beta", "latest")),
                "legacy CNF backup root is renamed to the current app name");
            Directory.CreateDirectory(Path.Combine(migLegacy, "snapshots", "Beta", "latest"));
            Check(!SaveBackups.MigrateLegacyRoot(migNew, migLegacy) &&
                  Directory.Exists(Path.Combine(migLegacy, "snapshots", "Beta", "latest")) &&
                  Directory.Exists(Path.Combine(migNew, "snapshots", "Beta", "latest")),
                "when both roots hold snapshots, migration leaves both untouched");

            // Migration: a pre-rolling profile (only timestamped snapshots) is cleaned on
            // first sight — newest becomes "latest", the rest are permanently deleted.
            BackupInfo betaLegacy = m.BackupProfile("Beta", "manual", null);
            string betaNewerDir = Path.Combine(SaveBackups.ProfileRoot(cfg.BackupDir, "Beta"), "20261202-222222-222");
            string betaOlderDir = Path.Combine(SaveBackups.ProfileRoot(cfg.BackupDir, "Beta"), "20261201-111111-111");
            FileUtil.CopyTree(betaLegacy.Dir, betaOlderDir, null, "backup");
            File.WriteAllText(Path.Combine(betaOlderDir, "saves", "slot1", "save.dat"), "beta-older");
            Directory.Move(betaLegacy.Dir, betaNewerDir);
            List<BackupInfo> betaMigrated = m.ListBackups("Beta");
            Check(betaMigrated.Count == 1 && betaMigrated[0].IsLatest &&
                  betaMigrated[0].Stamp == betaLegacy.Stamp &&
                  File.ReadAllText(Path.Combine(betaMigrated[0].Dir, "saves", "slot1", "save.dat")) != "beta-older" &&
                  !Directory.Exists(betaOlderDir) &&
                  Directory.GetDirectories(SaveBackups.ProfileRoot(cfg.BackupDir, "Beta")).Length == 1,
                "legacy snapshots migrate to one clean rolling latest");

            AppConfig cloudCfg = new AppConfig();
            Check(!cloudCfg.CloudEnabled && !CloudSync.IsSignedIn(cloudCfg),
                "cloud sync is off and signed out by default");
            string authUrl = CloudSync.BuildAuthUrl("client123", "http://127.0.0.1:53682/", "state42");
            Check(authUrl.IndexOf("drive.file") >= 0 && authUrl.IndexOf("state=state42") >= 0 &&
                  authUrl.IndexOf("access_type=offline") >= 0,
                "sign-in URL requests offline drive.file access");
            AppConfig effCfg = new AppConfig();
            effCfg.CloudClientId = "user-client";
            Check(CloudSync.EffectiveClientId(effCfg) == "user-client",
                "per-user client id overrides the built-in one");
            Check(CloudSync.EscapeDriveQuery("a'b\\c") == "a\\'b\\\\c",
                "drive query escaping handles quotes and backslashes");
            Check(CloudSync.JsonString("{\"access_token\":\"abc-123\",\"email\":\"a@b.com\"}", "email") == "a@b.com" &&
                  CloudSync.JsonLong("{\"expires_in\":3600}", "expires_in") == 3600,
                "token response fields parse correctly");
            bool uploadRefused = false;
            try { CloudSync.UploadAll(cloudCfg, cfg.BackupDir, null); }
            catch (CloudException) { uploadRefused = true; }
            Check(uploadRefused, "upload refuses to run while signed out");

            AppConfig secretCfg = new AppConfig();
            secretCfg.CloudClientSecret = "test-secret-value";
            secretCfg.CloudRefreshToken = "test-refresh-value";
            string secretCfgPath = Path.Combine(root, "cloud-settings.ini");
            secretCfg.Save(secretCfgPath);
            string savedSettings = File.ReadAllText(secretCfgPath);
            Check(savedSettings.IndexOf("test-secret-value") < 0 &&
                  savedSettings.IndexOf("test-refresh-value") < 0 &&
                  savedSettings.IndexOf("dpapi:") >= 0,
                "cloud secret and refresh token are encrypted at rest");
            AppConfig loadedCfg = AppConfig.Load(secretCfgPath);
            Check(loadedCfg.CloudClientSecret == "test-secret-value" &&
                  loadedCfg.CloudRefreshToken == "test-refresh-value",
                "encrypted cloud credentials round-trip");

            string driveFolder = CloudSync.FindGoogleDriveFolder();
            Check(driveFolder == null || Directory.Exists(driveFolder),
                "Drive folder detection is safe when Drive is absent");

            AppConfig mirrorCfg = new AppConfig();
            mirrorCfg.CloudEnabled = true;
            mirrorCfg.CloudDrivePath = Path.Combine(root, "cloud-mirror");
            BackupInfo mirrorInfo = new BackupInfo();
            mirrorInfo.Profile = "Alpha";
            mirrorInfo.Dir = m.ListBackups("Alpha")[0].Dir;
            int mirrored = CloudSync.UploadSnapshotLocal(mirrorCfg, mirrorInfo, null);
            Check(mirrored > 0 &&
                  File.Exists(Path.Combine(mirrorCfg.CloudDrivePath, "SaveDeck Backups", "Alpha",
                      Path.GetFileName(mirrorInfo.Dir), "backup.ini")),
                "folder mirror copies a whole snapshot into the Drive folder");
            Check(CloudSync.UploadSnapshotLocal(mirrorCfg, mirrorInfo, null) == 0,
                "folder mirror skips a snapshot already copied");

            // Rolling update: same folder name, new content and a file that disappears.
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "mirror-v2");
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "extra.dat"), "extra");
            BackupInfo mirrorUpdated = m.BackupProfile("Alpha", "manual", null);
            Check(mirrorUpdated.Dir == mirrorInfo.Dir && mirrorUpdated.IsLatest,
                "setup: the rolling folder is reused for the update");
            Check(CloudSync.UploadSnapshotLocal(mirrorCfg, mirrorUpdated, null) > 0 &&
                  File.Exists(Path.Combine(mirrorCfg.CloudDrivePath, "SaveDeck Backups", "Alpha",
                      "latest", "saves", "slot1", "extra.dat")),
                "folder mirror re-copies the rolling snapshot when it changes");
            File.Delete(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "extra.dat"));
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "mirror-v3");
            BackupInfo mirrorUpdated2 = m.BackupProfile("Alpha", "manual", null);
            CloudSync.UploadSnapshotLocal(mirrorCfg, mirrorUpdated2, null);
            Check(File.ReadAllText(Path.Combine(mirrorCfg.CloudDrivePath, "SaveDeck Backups", "Alpha",
                    "latest", "saves", "slot1", "save.dat")) == "mirror-v3" &&
                  !File.Exists(Path.Combine(mirrorCfg.CloudDrivePath, "SaveDeck Backups", "Alpha",
                      "latest", "saves", "slot1", "extra.dat")),
                "folder mirror drops files that disappeared from the rolling snapshot");

            // Cloud matching is by rolling name, not content stamp: a cloud copy made from
            // an older "latest" must still be found (and deleted) after "latest" updates,
            // otherwise the deleted backup resurrects from Drive.
            BackupInfo cloudMatchA = new BackupInfo();
            cloudMatchA.Profile = "Alpha"; cloudMatchA.CloudName = "latest"; cloudMatchA.Stamp = "1:10:100";
            BackupInfo cloudMatchB = new BackupInfo();
            cloudMatchB.Profile = "Alpha"; cloudMatchB.CloudName = "latest"; cloudMatchB.Stamp = "2:20:200";
            BackupInfo cloudMatchC = new BackupInfo();
            cloudMatchC.Profile = "Beta"; cloudMatchC.CloudName = "latest"; cloudMatchC.Stamp = "1:10:100";
            Check(CloudSync.SameCloudSnapshot(cloudMatchA, cloudMatchB) &&
                  !CloudSync.SameCloudSnapshot(cloudMatchA, cloudMatchC),
                "cloud copies match by profile + rolling snapshot name, not by stamp");

            for (int i = 1; i <= 3; i++)
            {
                string fake = Path.Combine(mirrorCfg.CloudDrivePath, "SaveDeck Backups", "Alpha",
                    "20200101-00000" + i + "-000");
                Directory.CreateDirectory(fake);
                File.WriteAllText(Path.Combine(fake, "backup.ini"), "fake");
            }
            CloudSync.PruneLocalSnapshots(mirrorCfg, "Alpha");
            Check(Directory.GetDirectories(Path.Combine(mirrorCfg.CloudDrivePath, "SaveDeck Backups", "Alpha")).Length == 1 &&
                  Directory.Exists(Path.Combine(mirrorCfg.CloudDrivePath, "SaveDeck Backups", "Alpha", "latest")) &&
                  !Directory.Exists(Path.Combine(mirrorCfg.CloudDrivePath, "SaveDeck Backups", "Alpha", "20200101-000001-000")),
                "cloud mirror keeps only the rolling latest snapshot");

            // Restore from cloud (folder mirror): the cloud copy alone must be enough.
            cfg.CloudEnabled = true;
            cfg.CloudDrivePath = mirrorCfg.CloudDrivePath;
            string cloudSnapName = Path.GetFileName(mirrorInfo.Dir.TrimEnd('\\'));
            List<BackupInfo> cloudList = m.ListCloudBackups();
            Check(cloudList.Exists(delegate(BackupInfo b)
                { return b.CloudOnly && b.Profile == "Alpha" && b.CloudName == cloudSnapName; }),
                "cloud listing finds the mirrored snapshot as cloud-held");
            BackupInfo cloudInfo = cloudList.Find(delegate(BackupInfo b) { return b.CloudName == cloudSnapName; });
            string cloudSaveContent = File.ReadAllText(Path.Combine(cloudInfo.CloudDir, "saves", "slot1", "save.dat"));
            string cloudSettingsPath = Path.Combine(cloudInfo.CloudDir, "settings.ini");
            string cloudSettingsContent = File.Exists(cloudSettingsPath) ? File.ReadAllText(cloudSettingsPath) : null;

            FileUtil.DeleteTreeSafe(mirrorInfo.Dir); // the local copy goes away: cloud-only now
            Check(m.ListBackups("Alpha").TrueForAll(delegate(BackupInfo b)
                { return Path.GetFileName(b.Dir.TrimEnd('\\')) != cloudSnapName; }),
                "local copy of the mirrored snapshot is gone");
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "before-cloud-restore");
            Write(Path.Combine(profiles, "Alpha", id, "settings.ini"), "keep-me");
            RestoreResult cloudRestored = m.RestoreFromCloud("Alpha", cloudInfo, null);
            Check(File.ReadAllText(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat")) == cloudSaveContent &&
                  File.ReadAllText(Path.Combine(profiles, "Alpha", id, "settings.ini")) == "keep-me" &&
                  !cloudRestored.SettingsRestored,
                "restore-from-cloud replaced the saves and kept the existing settings.ini");
            BackupInfo imported = m.ListBackups("Alpha").Find(delegate(BackupInfo b)
                { return !string.IsNullOrEmpty(cloudInfo.Stamp) && b.Stamp == cloudInfo.Stamp; });
            Check(imported != null && Directory.Exists(imported.Dir),
                "restore-from-cloud imported the snapshot into the local backups first");
            string importedDir = imported.Dir;
            BackupInfo importedAgain = CloudSync.ImportCloudSnapshot(cfg, cfg.BackupDir, cloudInfo, null);
            Check(importedAgain.Dir == importedDir &&
                  !Directory.Exists(Path.Combine(SaveBackups.ProfileRoot(cfg.BackupDir, "Alpha"), cloudSnapName + "-c2")),
                "importing the same cloud snapshot twice is idempotent");
            Check(CloudSync.IsSafeNameSegment("20261209-100000-000") &&
                  !CloudSync.IsSafeNameSegment("..\\evil") && !CloudSync.IsSafeNameSegment("") &&
                  !CloudSync.IsSafeNameSegment("a/b"),
                "cloud snapshot names are validated before import");

            // Deleted profile recreated from the cloud copy alone.
            FileUtil.DeleteTreeSafe(importedDir);
            // Alpha is the active profile here; DeleteProfile refuses the active
            // profile, so switch to Beta first (Beta is also needed inactive below).
            m.SetActive("Beta");
            m.DeleteProfile("Alpha");
            Check(!Directory.Exists(Path.Combine(profiles, "Alpha")), "profile deleted before cloud recreate");
            RestoreResult cloudRecreated = m.RestoreFromCloud("Alpha", cloudInfo, null);
            Check(cloudRecreated != null &&
                  File.ReadAllText(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat")) == cloudSaveContent,
                "deleted profile recreated from its cloud backup");
            Check(cloudSettingsContent == null ||
                  File.ReadAllText(Path.Combine(profiles, "Alpha", id, "settings.ini")) == cloudSettingsContent,
                "cloud-recreated profile gets its preserved settings.ini back");

            // Delete removes the local AND the cloud copy of a snapshot.
            BackupInfo localAgain = m.ListBackups("Alpha").Find(delegate(BackupInfo b)
                { return b.Stamp == cloudInfo.Stamp; });
            Check(localAgain != null && Directory.Exists(cloudInfo.CloudDir),
                "setup: recreated snapshot exists locally and in the cloud mirror");
            string localAgainDir = localAgain.Dir;
            string mirrorAgainDir = cloudInfo.CloudDir;
            // This is Alpha's last backup and Alpha is active: switch away first,
            // because the permanent delete also removes the profile itself.
            m.SetActive("Beta");
            m.DeleteBackup(localAgain);
            Check(!Directory.Exists(localAgainDir) && !Directory.Exists(mirrorAgainDir),
                "deleting a backup removes its local and cloud copies");
            // Recreate Alpha's saves for the cloud-only fixture below.
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "alpha-after-cloud-delete");
            Check(CloudSync.ListCloudBackupsLocal(cfg).TrueForAll(delegate(BackupInfo b)
                { return !(b.Profile == "Alpha" && b.CloudName == cloudSnapName); }),
                "deleted snapshot no longer listed from the cloud");

            // A cloud-only snapshot can be deleted too (cloud copy only). CloudEnabled is
            // off while creating fixtures so BackupProfile does not enqueue async mirrors.
            cfg.CloudEnabled = false;
            BackupInfo snapOnly = m.BackupProfile("Alpha", "manual", null);
            string snapOnlyName = Path.GetFileName(snapOnly.Dir.TrimEnd('\\'));
            CloudSync.UploadSnapshotLocal(cfg, snapOnly, null);
            string snapOnlyMirror = Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups", "Alpha", snapOnlyName);
            FileUtil.DeleteTreeSafe(snapOnly.Dir);
            BackupInfo cloudOnlyInfo = m.ListCloudBackups().Find(delegate(BackupInfo b)
                { return b.CloudOnly && b.CloudName == snapOnlyName; });
            Check(cloudOnlyInfo != null && Directory.Exists(snapOnlyMirror),
                "setup: snapshot is cloud-only after its local copy was removed");
            m.DeleteBackup(cloudOnlyInfo);
            Check(!Directory.Exists(snapOnlyMirror),
                "deleting a cloud-only backup removes the cloud copy");
            // Recreate Alpha so it can be made active again for the Beta fixture below.
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "alpha-recreated-2");

            // Permanent delete even when the cloud copy is stale: "latest" was updated
            // after the mirror copy was made (stamps differ) — deleting must still remove
            // the cloud copy so the backup can never come back.
            BackupInfo betaCloud = m.BackupProfile("Beta", "manual", null);
            CloudSync.UploadSnapshotLocal(cfg, betaCloud, null);
            string betaMirrorDir = Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups", "Beta", "latest");
            Write(Path.Combine(profiles, "Beta", id, "saves", "slot1", "save.dat"), "beta-after-mirror");
            BackupInfo betaUpdated = m.BackupProfile("Beta", "manual", null);
            Check(betaUpdated.Stamp != betaCloud.Stamp && Directory.Exists(betaMirrorDir),
                "setup: cloud copy holds the older rolling content");
            // Beta is active; its last-backup delete would also remove Beta, so switch to Alpha first.
            m.SetActive("Alpha");
            m.DeleteBackup(betaUpdated);
            Check(!Directory.Exists(betaMirrorDir) &&
                  CloudSync.ListCloudBackupsLocal(cfg).TrueForAll(delegate(BackupInfo b)
                      { return b.Profile != "Beta"; }) &&
                  m.GetProfile("Beta") != null &&
                  m.ListBackups("Beta").Count == 1 && m.ListBackups("Beta")[0].IsPrevious,
                "deleting an updated backup permanently removes its stale cloud copy too (the previous generation keeps the profile)");
            Write(Path.Combine(profiles, "Beta", id, "saves", "slot1", "save.dat"), "beta-recreated");

            // Deleting the rolling "latest" also purges same-profile legacy timestamped
            // folders in the cloud mirror, so no incarnation of the deleted backup can
            // resurrect as cloud-only entries.
            cfg.CloudEnabled = false;
            BackupInfo gammaSnap = m.BackupProfile("Beta", "manual", null);
            CloudSync.UploadSnapshotLocal(cfg, gammaSnap, null);
            string gammaMirrorProfile = Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups", "Beta");
            string gammaLegacy = Path.Combine(gammaMirrorProfile, "20261201-111111-111");
            FileUtil.CopyTree(Path.Combine(gammaMirrorProfile, "latest"), gammaLegacy, null, "backup");
            Check(Directory.Exists(gammaLegacy) && Directory.Exists(Path.Combine(gammaMirrorProfile, "latest")),
                "setup: legacy cloud folder sits beside the rolling latest in the mirror");
            m.DeleteBackup(gammaSnap);
            Check(!Directory.Exists(gammaMirrorProfile) &&
                  CloudSync.ListCloudBackupsLocal(cfg).TrueForAll(delegate(BackupInfo b)
                      { return b.Profile != "Beta"; }) &&
                  m.GetProfile("Beta") != null &&
                  m.ListBackups("Beta").Count == 1 && m.ListBackups("Beta")[0].IsPrevious,
                "deleting latest also purges legacy cloud folders of the same profile (previous generation keeps the profile)");

            // Cloud-only profile with no rolling copy anywhere: mirror prune keeps only
            // its newest legacy snapshot (a lone cloud backup is never auto-deleted).
            string orphanMirror = Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups", "Orphan");
            for (int i = 1; i <= 3; i++)
            {
                string fake = Path.Combine(orphanMirror, "20200102-00000" + i + "-000");
                Directory.CreateDirectory(fake);
                File.WriteAllText(Path.Combine(fake, "backup.ini"), "fake");
            }
            CloudSync.PruneLocalSnapshots(cfg, "Orphan");
            string[] orphanLeft = Directory.GetDirectories(orphanMirror);
            Check(orphanLeft.Length == 1 &&
                  Path.GetFileName(orphanLeft[0]) == "20200102-000003-000",
                "mirror prune keeps only the newest legacy snapshot for a cloud-only profile");

            // An empty profile folder in the mirror (residue of a deleted profile) is
            // garbage-collected by the listing itself: deleting a profile's backups
            // deletes the profile folder too, leaving nothing behind.
            string ghostMirror = Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups", "Ghost");
            Directory.CreateDirectory(ghostMirror);
            CloudSync.ListCloudBackupsLocal(cfg);
            Check(!Directory.Exists(ghostMirror),
                "listing removes an empty cloud profile folder left by a deleted profile");

            // Delete-all for a profile: every local + cloud copy goes, and the
            // profile itself with them (permanent delete from Backups is final).
            if (!Directory.Exists(Path.Combine(profiles, "Alpha", id, "saves")))
                Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "alpha-recreated");
            BackupInfo keep1 = m.BackupProfile("Alpha", "manual", null);
            CloudSync.UploadSnapshotLocal(cfg, keep1, null);
            BackupInfo keep2 = m.BackupProfile("Alpha", "manual", null);
            CloudSync.UploadSnapshotLocal(cfg, keep2, null);
            cfg.CloudEnabled = true;
            string alphaSaveBefore = File.ReadAllText(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"));
            // Delete-all also removes the profile, and Alpha is active: recreate
            // Beta and switch to it first (also the active profile for what follows).
            Write(Path.Combine(profiles, "Beta", id, "saves", "slot1", "save.dat"), "beta-for-deleteall");
            m.SetActive("Beta");
            int removedAll = m.DeleteAllBackups("Alpha");
            Check(removedAll >= 2 && m.ListBackups("Alpha").Count == 0 &&
                  CloudSync.ListCloudBackupsLocal(cfg).TrueForAll(delegate(BackupInfo b)
                      { return b.Profile != "Alpha"; }) &&
                  !Directory.Exists(Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups", "Alpha")) &&
                  m.GetProfile("Alpha") == null &&
                  !Directory.Exists(Path.Combine(profiles, "Alpha")),
                "delete-all removes every local and cloud backup and the profile itself");
            // Recreate Alpha's saves folder (identical content) for the
            // external-mirror tests that follow.
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), alphaSaveBefore);

            // External-drive mirror: a second folder copy of the local backups.
            cfg.CloudEnabled = false; // no async Drive-folder mirror while creating fixtures
            BackupInfo extSnap1 = m.BackupProfile("Alpha", "manual", null);
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "ext-v2");
            BackupInfo extSnap2 = m.BackupProfile("Alpha", "manual", null);
            cfg.CloudEnabled = true;
            string extMirror = Path.Combine(root, "usb", "SaveDeck Backups");
            Directory.CreateDirectory(Path.Combine(extMirror, "snapshots"));
            cfg.ExternalMirrorPath = extMirror;
            Check(CloudSync.ExternalMirrorConnected(cfg, cfg.BackupDir),
                "external mirror folder is recognised as connected");
            Check(extSnap1.Dir == extSnap2.Dir && extSnap2.IsLatest,
                "repeated backups update the same rolling latest folder");
            ExternalSyncResult sync1 = CloudSync.SyncExternalMirror(cfg, cfg.BackupDir, null);
            Check(sync1.Copied == sync1.Total && sync1.Total == CloudSync.CountLocalSnapshots(cfg.BackupDir) &&
                  CloudSync.CountExternalSnapshots(cfg) == sync1.Total,
                "external sync copies every local snapshot (rolling latest + previous)");
            string extSnap1Name = Path.GetFileName(extSnap1.Dir.TrimEnd('\\'));
            Check(File.Exists(Path.Combine(extMirror, "snapshots", "Alpha", extSnap1Name, "backup.ini")) &&
                  File.ReadAllText(Path.Combine(extMirror, "snapshots", "Alpha", extSnap1Name, "saves", "slot1", "save.dat")) == "ext-v2",
                "external copy contains the snapshot files");
            ExternalSyncResult sync2 = CloudSync.SyncExternalMirror(cfg, cfg.BackupDir, null);
            Check(sync2.Copied == 0 && sync2.Removed == 0,
                "external sync is idempotent when already up to date");
            cfg.CloudEnabled = false; // no async Drive-folder mirror while creating the fixture
            string extPathSaved = cfg.ExternalMirrorPath;
            cfg.ExternalMirrorPath = ""; // ... and no async external sync either (would race the counts below)
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "ext-v3");
            m.BackupProfile("Alpha", "manual", null);
            cfg.ExternalMirrorPath = extPathSaved;
            cfg.CloudEnabled = true;
            ExternalSyncResult syncUpdate = CloudSync.SyncExternalMirror(cfg, cfg.BackupDir, null);
            Check(syncUpdate.Copied == 2 &&
                  File.ReadAllText(Path.Combine(extMirror, "snapshots", "Alpha", extSnap1Name, "saves", "slot1", "save.dat")) == "ext-v3" &&
                  File.ReadAllText(Path.Combine(extMirror, "snapshots", "Alpha", SaveBackups.PreviousName, "saves", "slot1", "save.dat")) == "ext-v2",
                "external sync re-copies the rolling snapshots (latest + previous) when their content changes");
            ExternalSyncResult syncAgain = CloudSync.SyncExternalMirror(cfg, cfg.BackupDir, null);
            Check(syncAgain.Copied == 0 && syncAgain.Removed == 0,
                "external sync is idempotent after a rolling update");
            string staleDir = Path.Combine(extMirror, "snapshots", "Alpha", "19990101-000000-000");
            Directory.CreateDirectory(staleDir);
            File.WriteAllText(Path.Combine(staleDir, "backup.ini"), "stale");
            ExternalSyncResult sync3 = CloudSync.SyncExternalMirror(cfg, cfg.BackupDir, null);
            Check(sync3.Removed == 1 && !Directory.Exists(staleDir),
                "external sync removes mirror-only snapshots");
            BackupInfo extLocal = m.ListBackups("Alpha").Find(delegate(BackupInfo b)
                { return Path.GetFileName(b.Dir.TrimEnd('\\')) == extSnap1Name; });
            string extLocalMirrorDir = Path.Combine(extMirror, "snapshots", "Alpha", extSnap1Name);
            Check(extLocal != null && Directory.Exists(extLocalMirrorDir),
                "setup: snapshot exists locally and on the external mirror");
            m.DeleteBackup(extLocal);
            Check(!Directory.Exists(extLocalMirrorDir) && m.GetProfile("Alpha") != null &&
                  m.ListBackups("Alpha").Exists(delegate(BackupInfo b) { return b.IsPrevious; }),
                "deleting a backup also removes its external copy (the previous generation keeps the profile)");
            // Recreate Alpha's saves for the integrity / duplicate fixtures that follow.
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "ext-v3");
            Write(Path.Combine(profiles, "Alpha", id, "settings.ini"), "alpha-settings");
            List<ExternalDriveInfo> extDrives = CloudSync.DetectExternalDrives(cfg.BackupDir);
            string sysRoot = Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\');
            Check(extDrives.TrueForAll(delegate(ExternalDriveInfo d)
                { return !string.Equals(d.Root.TrimEnd('\\'), sysRoot, StringComparison.OrdinalIgnoreCase); }),
                "external drive detection excludes the system drive");
            Check(CloudSync.ExternalSpaceNeeded(cfg.BackupDir) >= CloudSync.LocalBackupsBytes(cfg.BackupDir),
                "external space estimate covers the local backups");
            cfg.ExternalMirrorPath = "";

            Console.WriteLine("Profile separation (no shared aliases)");
            string nameError;
            Check(!Manager.IsValidProfileName(".hidden", out nameError) &&
                  !Manager.IsValidProfileName("_deleted_x", out nameError) &&
                  !Manager.IsValidProfileName("a%TEMP%b", out nameError) &&
                  !Manager.IsValidProfileName("CON", out nameError),
                "reserved/hidden/percent/device profile names are rejected");

            BackupInfo migratedPoint = m.BackupProfile("Alpha", "manual", null);
            string migratedContent = File.ReadAllText(
                Path.Combine(migratedPoint.Dir, "saves", "slot1", "save.dat"));
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "changed-since-backup");
            BackupInfo wrongTitle = new BackupInfo();
            wrongTitle.Dir = migratedPoint.Dir;
            wrongTitle.Profile = "Alpha";
            wrongTitle.TitleId = "DEADBEEF";
            wrongTitle.Stamp = migratedPoint.Stamp;
            RestoreResult migrated = m.RestoreBackup("Alpha", wrongTitle, null);
            Check(migrated.TitleMigrated && migrated.FromTitleId == "DEADBEEF" &&
                  File.ReadAllText(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat")) == migratedContent,
                "a snapshot taken under an old title id (runner key upgrade) restores into the current title");

            int alphaBackupCount = m.ListBackups("Alpha").Count;
            m.DuplicateProfile("Alpha", "AlphaCopy", null);
            ProfileInfo copyInfo = m.GetProfile("AlphaCopy");
            Check(copyInfo != null && !copyInfo.IsShared,
                "an identical private copy is independent, not shared");
            Check(File.Exists(Path.Combine(profiles, "AlphaCopy", id, "settings.ini")),
                "duplicate carries the source profile settings.ini");
            Check(FileUtil.CountReparsePoints(Path.Combine(profiles, "AlphaCopy")) == 0,
                "duplicate contains no links into the source profile");
            // Independence covers backups too: the duplicate follows the normal
            // lifecycle under its OWN name only — its first backup is made from its
            // own folder (nothing copied from the source's backup store), the source
            // profile's backups are untouched, and later divergence updates only it.
            BackupAttempt copyBirth = m.AutoBackup("AlphaCopy", "auto sync", null);
            BackupInfo copyLatestBirth = copyBirth.Backup;
            Check(copyLatestBirth != null && copyLatestBirth.Profile == "AlphaCopy" &&
                  m.ListBackups("AlphaCopy").Count == 1 &&
                  m.ListBackups("Alpha").Count == alphaBackupCount,
                "duplicate gets its own first backup under its own name, source untouched");
            Write(Path.Combine(profiles, "AlphaCopy", id, "saves", "slot1", "save.dat"), "copy-diverged");
            BackupAttempt copyOwn = m.AutoBackup("AlphaCopy", "auto sync", null);
            Check(copyOwn.Backup != null && m.ListBackups("AlphaCopy").Count == 2 &&
                  m.ListBackups("AlphaCopy")[0].IsLatest && m.ListBackups("AlphaCopy")[1].IsPrevious &&
                  File.ReadAllText(Path.Combine(m.ListBackups("AlphaCopy")[1].Dir, "saves", "slot1", "save.dat")) == "ext-v3" &&
                  m.ListBackups("Alpha").Count == alphaBackupCount,
                "duplicate backs up its own changed saves independently (birth generation rotated to previous)");
            // Deleting the duplicate's last backup tombstones it like any other
            // profile — and removes the duplicate profile itself. Restore its
            // identical title folder afterwards (external recreation) so the
            // tombstone check below exercises exactly the deleted content.
            string copyTitleKeep = Path.Combine(root, "alphacopy-title-keep");
            FileUtil.CopyTree(Path.Combine(profiles, "AlphaCopy", id), copyTitleKeep, null, "keep");
            m.DeleteAllBackups("AlphaCopy");
            Check(m.GetProfile("AlphaCopy") == null,
                "deleting the duplicate's backups (latest + previous) removes the duplicate profile too");
            FileUtil.CopyTree(copyTitleKeep, Path.Combine(profiles, "AlphaCopy", id), null, "restore");
            BackupAttempt copyDeleted = m.AutoBackup("AlphaCopy", "auto sync", null);
            Check(copyDeleted.Backup == null && copyDeleted.Skipped &&
                  m.ListBackups("AlphaCopy").Count == 0,
                "deleted duplicate backup is not recreated by auto-backup");

            // Rename is an identity migration everywhere: local root, Drive-folder
            // mirror and external mirror all move to the new name (metadata too),
            // the journal records it, and mirror residue under the old name is
            // healed by the next listing instead of forking a second profile.
            cfg.CloudEnabled = false; // no async mirror races around the fixture
            BackupInfo copyManual = m.BackupProfile("AlphaCopy", "manual", null);
            if (string.IsNullOrEmpty(cfg.CloudDrivePath))
                cfg.CloudDrivePath = Path.Combine(root, "gdrive");
            CloudSync.UploadSnapshotLocal(cfg, copyManual, null);
            string mirrorSnaps = Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups");
            string extSnaps = Path.Combine(extMirror, "snapshots");
            FileUtil.CopyTree(copyManual.Dir, Path.Combine(extSnaps, "AlphaCopy", "latest"), null, "backup");
            string extPathBeforeRename = cfg.ExternalMirrorPath;
            cfg.ExternalMirrorPath = extMirror;
            m.RenameProfile("AlphaCopy", "AlphaRenamed");
            cfg.ExternalMirrorPath = extPathBeforeRename;
            BackupInfo renamedLocal = SaveBackups.Latest(cfg.BackupDir, "AlphaRenamed");
            Check(m.ListBackups("AlphaCopy").Count == 0 && renamedLocal != null &&
                  renamedLocal.Profile == "AlphaRenamed",
                "rename moves the local backup identity to the new name");
            Check(Directory.Exists(Path.Combine(mirrorSnaps, "AlphaRenamed", "latest")) &&
                  !Directory.Exists(Path.Combine(mirrorSnaps, "AlphaCopy")) &&
                  SaveBackups.Read(Path.Combine(mirrorSnaps, "AlphaRenamed", "latest")).Profile == "AlphaRenamed" &&
                  Directory.Exists(Path.Combine(extSnaps, "AlphaRenamed", "latest")) &&
                  !Directory.Exists(Path.Combine(extSnaps, "AlphaCopy")) &&
                  SaveBackups.Read(Path.Combine(extSnaps, "AlphaRenamed", "latest")).Profile == "AlphaRenamed",
                "rename moves mirror and external identities to the new name");
            string journalTarget;
            Check(SaveBackups.RenameMap(cfg.BackupDir).TryGetValue("AlphaCopy", out journalTarget) &&
                  journalTarget == "AlphaRenamed",
                "rename is recorded in the rename journal");
            string residueDir = Path.Combine(mirrorSnaps, "AlphaCopy", "latest");
            FileUtil.CopyTree(Path.Combine(mirrorSnaps, "AlphaRenamed", "latest"), residueDir, null, "backup");
            string residueIni = Path.Combine(residueDir, "backup.ini");
            File.WriteAllText(residueIni,
                File.ReadAllText(residueIni).Replace("profile=AlphaRenamed", "profile=AlphaCopy"));
            List<BackupInfo> healedListing = CloudSync.ListCloudBackupsLocal(cfg, cfg.BackupDir);
            Check(!Directory.Exists(Path.Combine(mirrorSnaps, "AlphaCopy")) &&
                  healedListing.TrueForAll(delegate(BackupInfo b) { return b.Profile != "AlphaCopy"; }) &&
                  healedListing.Exists(delegate(BackupInfo b) { return b.Profile == "AlphaRenamed"; }),
                "listing heals old-name mirror residue instead of showing a forked profile");

            // --- Longevity: integrity manifest, legacy format, pre-update snapshot ---
            BackupInfo integrityPoint = m.BackupProfile("Alpha", "manual", null);
            string integritySave = Path.Combine(integrityPoint.Dir, "saves", "slot1", "save.dat");
            string integrityOriginal = File.ReadAllText(integritySave);
            Check(integrityPoint.FormatVersion == SaveBackups.CurrentFormat &&
                  File.Exists(Path.Combine(integrityPoint.Dir, SaveBackups.ManifestName)) &&
                  SaveBackups.VerifyIntegrity(integrityPoint.Dir),
                "new backups carry a valid SHA-256 integrity manifest");
            Write(integritySave, integrityOriginal + "-tampered");
            string integrityError;
            bool integrityOk = SaveBackups.VerifyIntegrity(integrityPoint.Dir, out integrityError);
            bool corruptRefused = false;
            try { m.RestoreBackup("Alpha", integrityPoint, null); }
            catch (InvalidDataException) { corruptRefused = true; }
            Check(!integrityOk && corruptRefused &&
                  File.ReadAllText(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat")) == integrityOriginal,
                "a corrupted snapshot is refused before anything in the profile changes");
            Write(integritySave, integrityOriginal);
            Check(SaveBackups.VerifyIntegrity(integrityPoint.Dir),
                "the repaired snapshot verifies again");

            // Legacy format 1: strip the manifest and the format/app meta lines.
            string metaPath = Path.Combine(integrityPoint.Dir, SaveBackups.MetaName);
            List<string> keptLines = new List<string>();
            foreach (string metaLine in File.ReadAllLines(metaPath))
            {
                if (metaLine.StartsWith("format=", StringComparison.OrdinalIgnoreCase) ||
                    metaLine.StartsWith("app=", StringComparison.OrdinalIgnoreCase)) continue;
                keptLines.Add(metaLine);
            }
            File.WriteAllLines(metaPath, keptLines.ToArray());
            File.Delete(Path.Combine(integrityPoint.Dir, SaveBackups.ManifestName));
            BackupInfo legacyInfo = SaveBackups.Read(integrityPoint.Dir);
            RestoreResult legacyRestored = m.RestoreBackup("Alpha", legacyInfo, null);
            Check(legacyInfo.FormatVersion == 1 && legacyRestored.Bytes > 0 &&
                  File.ReadAllText(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat")) == integrityOriginal,
                "legacy format-1 snapshots (no manifest) still restore");
            m.AutoBackup("Alpha", "auto sync", null);
            BackupInfo upgraded = SaveBackups.Latest(cfg.BackupDir, "Alpha");
            Check(upgraded != null && upgraded.IsLatest && upgraded.FormatVersion == SaveBackups.CurrentFormat &&
                  SaveBackups.VerifyIntegrity(upgraded.Dir),
                "auto-backup upgrades a legacy-format snapshot to the current format");

            // Pre-update gate: a deliberately deleted backup stays deleted, changed
            // saves are backed up, and a second run leaves everything untouched.
            m.DeleteBackup(SaveBackups.Latest(cfg.BackupDir, "Alpha"));
            m.SnapshotAllProfiles("before runner update", null);
            Check(m.ListBackups("Alpha").TrueForAll(delegate(BackupInfo b) { return !b.IsLatest; }),
                "pre-update snapshot does not resurrect a deliberately deleted backup");
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "pre-update-change");
            m.SnapshotAllProfiles("before runner update", null);
            BackupInfo preAfter = SaveBackups.Latest(cfg.BackupDir, "Alpha");
            Check(preAfter != null && preAfter.IsLatest && preAfter.FormatVersion == SaveBackups.CurrentFormat &&
                  File.ReadAllText(Path.Combine(preAfter.Dir, "saves", "slot1", "save.dat")) == "pre-update-change",
                "pre-update snapshot backs up changed saves in the current format");
            DateTime preCreated = preAfter.Created;
            m.SnapshotAllProfiles("before runner update", null);
            Check(SaveBackups.Latest(cfg.BackupDir, "Alpha").Created == preCreated,
                "pre-update snapshot leaves an up-to-date snapshot untouched");

            // --- Complete capture: the whole title folder, not just saves/storage ---
            Write(Path.Combine(profiles, "Alpha", id, "extras", "notes.txt"), "parity-data");
            Write(Path.Combine(profiles, "Alpha", id, "extras", "deep", "nested.dat"), "nested-bytes");
            Write(Path.Combine(profiles, "Alpha", id, "temp", "telemetrycache.dat"), "volatile-cache");
            Write(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat"), "complete-capture-saves");
            BackupInfo completePoint = m.BackupProfile("Alpha", "manual", null);
            Check(File.ReadAllText(Path.Combine(completePoint.Dir, "extras", "notes.txt")) == "parity-data" &&
                  File.ReadAllText(Path.Combine(completePoint.Dir, "extras", "deep", "nested.dat")) == "nested-bytes" &&
                  !Directory.Exists(Path.Combine(completePoint.Dir, "temp")),
                "snapshot captures every non-volatile title entry exactly (extras included, temp excluded)");
            string completeError;
            Check(SaveBackups.VerifyIntegrity(completePoint.Dir, out completeError) &&
                  completePoint.FormatVersion == SaveBackups.CurrentFormat,
                "integrity manifest covers every captured entry, not just saves/storage");
            // Damage the live profile's extras and the volatile cache, then restore.
            File.Delete(Path.Combine(profiles, "Alpha", id, "extras", "notes.txt"));
            Write(Path.Combine(profiles, "Alpha", id, "extras", "deep", "nested.dat"), "damaged");
            Write(Path.Combine(profiles, "Alpha", id, "temp", "telemetrycache.dat"), "cache-changed");
            RestoreResult completeRestored = m.RestoreBackup("Alpha", completePoint, null);
            Check(File.ReadAllText(Path.Combine(profiles, "Alpha", id, "extras", "notes.txt")) == "parity-data" &&
                  File.ReadAllText(Path.Combine(profiles, "Alpha", id, "extras", "deep", "nested.dat")) == "nested-bytes" &&
                  File.ReadAllText(Path.Combine(profiles, "Alpha", id, "saves", "slot1", "save.dat")) == "complete-capture-saves" &&
                  File.ReadAllText(Path.Combine(profiles, "Alpha", id, "temp", "telemetrycache.dat")) == "cache-changed" &&
                  completeRestored.Files >= 3,
                "restore brings back every captured entry and leaves the volatile temp cache untouched");

            // --- Permanent-delete finality (Backups tab) + duplicate cloud regression ---
            Console.WriteLine("Permanent delete finality");
            cfg.CloudEnabled = false; // fixtures only: no async mirror races
            Write(Path.Combine(profiles, "SoloFinal", id, "saves", "slot1", "save.dat"), "solo-final-save");
            Write(Path.Combine(profiles, "SoloFinal", id, "storage", "blob.dat"), "solo-final-storage");
            m.SetActive("SoloFinal");
            BackupInfo soloB = m.BackupProfile("SoloFinal", "manual", null);
            bool soloRefused = false;
            try { m.DeleteBackup(soloB); }
            catch (InvalidOperationException) { soloRefused = true; }
            Check(soloRefused && Directory.Exists(soloB.Dir) && m.GetProfile("SoloFinal") != null,
                "permanent delete of the active profile's last backup is refused with the backup intact");
            bool soloAllRefused = false;
            try { m.DeleteAllBackups("SoloFinal"); }
            catch (InvalidOperationException) { soloAllRefused = true; }
            Check(soloAllRefused && m.ListBackups("SoloFinal").Count == 1 && m.GetProfile("SoloFinal") != null,
                "delete-all of the active profile is refused with its backups intact");
            m.SetActive("Alpha");
            m.DeleteBackup(soloB);
            Check(m.GetProfile("SoloFinal") == null &&
                  !Directory.Exists(Path.Combine(profiles, "SoloFinal")) &&
                  m.ListBackups("SoloFinal").Count == 0,
                "deleting the last backup (once inactive) removes the profile itself");

            Write(Path.Combine(profiles, "Keeper", id, "saves", "slot1", "save.dat"), "keeper-v1");
            BackupInfo keeper1 = m.BackupProfile("Keeper", "manual", null);
            Write(Path.Combine(profiles, "Keeper", id, "saves", "slot1", "save.dat"), "keeper-v2");
            m.BackupProfile("Keeper", "manual", null);
            m.RestoreBackup("Keeper", keeper1, null); // writes the before-restore safety copy
            Check(m.ListBackups("Keeper").Exists(delegate(BackupInfo b) { return b.IsBeforeRestore; }) &&
                  SaveBackups.Latest(cfg.BackupDir, "Keeper") != null,
                "setup: Keeper holds both latest and a before-restore safety copy");
            m.DeleteBackup(SaveBackups.Latest(cfg.BackupDir, "Keeper"));
            Check(m.GetProfile("Keeper") != null &&
                  m.ListBackups("Keeper").Exists(delegate(BackupInfo b) { return b.IsBeforeRestore; }) &&
                  !m.ListBackups("Keeper").Exists(delegate(BackupInfo b) { return b.IsLatest; }),
                "deleting latest keeps the profile while a before-restore safety copy remains");
            m.DeleteBackup(m.ListBackups("Keeper").Find(delegate(BackupInfo b) { return b.IsBeforeRestore; }));
            Check(m.GetProfile("Keeper") != null &&
                  m.ListBackups("Keeper").Count == 1 && m.ListBackups("Keeper")[0].IsPrevious,
                "deleting latest and the safety copy keeps the profile while the previous generation remains");
            m.DeleteBackup(m.ListBackups("Keeper")[0]);
            Check(m.GetProfile("Keeper") == null,
                "deleting the previous generation too (the last backup) removes the profile");

            Write(Path.Combine(profiles, "TempDel", id, "saves", "slot1", "save.dat"), "tempdel-save");
            BackupInfo tempB = m.BackupProfile("TempDel", "manual", null);
            m.DeleteProfile("TempDel");
            Check(m.GetProfile("TempDel") == null && m.ListBackups("TempDel").Count > 0,
                "deleting a profile from the Profiles tab keeps its backups (temporary, restorable)");
            RestoreResult tempRecreated = m.RestoreBackup("TempDel", tempB, null);
            Check(tempRecreated != null &&
                  File.ReadAllText(Path.Combine(profiles, "TempDel", id, "saves", "slot1", "save.dat")) == "tempdel-save",
                "profile deleted from the Profiles tab is restorable from its kept backup");
            m.DeleteAllBackups("TempDel");

            // Duplicate regression: a retained copy of a deleted original must keep
            // reaching the cloud under its OWN name — the original's tombstone and
            // cloud delete are keyed by profile, never shared with the copy.
            Write(Path.Combine(profiles, "OrigDup", id, "saves", "slot1", "save.dat"), "dup-shared-content");
            Write(Path.Combine(profiles, "OrigDup", id, "storage", "blob.dat"), "dup-storage");
            Write(Path.Combine(profiles, "OrigDup", id, "settings.ini"), "dup-settings");
            BackupInfo origB = m.BackupProfile("OrigDup", "manual", null);
            CloudSync.UploadSnapshotLocal(cfg, origB, null);
            m.DuplicateProfile("OrigDup", "DupCopy", null);
            BackupInfo copyB = m.BackupProfile("DupCopy", "manual", null);
            Check(copyB != null && copyB.Profile == "DupCopy" && copyB.Stamp == origB.Stamp,
                "duplicate's first backup is under its own name with the same content stamp");
            CloudSync.UploadSnapshotLocal(cfg, copyB, null);
            string dupMirror = Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups", "DupCopy", "latest");
            Check(File.ReadAllText(Path.Combine(dupMirror, "saves", "slot1", "save.dat")) == "dup-shared-content",
                "duplicate's backup reaches the cloud mirror under its own name");
            m.DeleteBackup(origB); // removes OrigDup's backups + profile, tombstones OrigDup only
            Check(m.GetProfile("OrigDup") == null && m.GetProfile("DupCopy") != null &&
                  Directory.Exists(dupMirror) &&
                  !SaveBackups.IsDeletedSuppressed(cfg.BackupDir, "DupCopy", copyB.Stamp),
                "deleting the original's backup does not touch the retained duplicate or its cloud copy");
            Write(Path.Combine(profiles, "DupCopy", id, "saves", "slot1", "save.dat"), "dup-diverged");
            BackupAttempt dupAuto = m.AutoBackup("DupCopy", "auto sync", null);
            Check(dupAuto.Backup != null,
                "retained duplicate backs up its own changed saves after the original was deleted");
            CloudSync.UploadSnapshotLocal(cfg, dupAuto.Backup, null);
            Check(File.ReadAllText(Path.Combine(dupMirror, "saves", "slot1", "save.dat")) == "dup-diverged",
                "retained duplicate's new backup syncs to the cloud under its own name");
            m.DeleteAllBackups("DupCopy");
            Check(m.GetProfile("DupCopy") == null &&
                  !Directory.Exists(Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups", "DupCopy")),
                "delete-all removes the duplicate profile and its cloud folder");

            // --- Backup damage gate (v1.0.12 hardening): a suspicious automatic
            // candidate is quarantined locally instead of replacing the good
            // latest/previous, and the previous generation rotates into place
            // only on a validated, changed promotion. ---
            Console.WriteLine("Backup damage gate");
            cfg.CloudEnabled = false; // fixtures only: no async mirror races
            Write(Path.Combine(profiles, "GateKeep", id, "saves", "a", "save.dat"), "gate-a-v1");
            Write(Path.Combine(profiles, "GateKeep", id, "saves", "b", "save.dat"), "gate-b-v1");
            Write(Path.Combine(profiles, "GateKeep", id, "saves", "c", "save.dat"), "gate-c-v1");
            Write(Path.Combine(profiles, "GateKeep", id, "saves", "d", "save.dat"), "gate-d-v1");
            m.BackupProfile("GateKeep", "manual", null);
            // Normal growth (a new save file) passes silently and rotates v1 to previous.
            Write(Path.Combine(profiles, "GateKeep", id, "saves", "e", "save.dat"), "gate-e-v1");
            BackupAttempt gateGrow = m.AutoBackup("GateKeep", "auto sync", null);
            BackupInfo gatePrevV1 = SaveBackups.Slot(cfg.BackupDir, "GateKeep", SaveBackups.PreviousName);
            Check(gateGrow.Backup != null && !gateGrow.Blocked &&
                  SaveBackups.Slot(cfg.BackupDir, "GateKeep", SaveBackups.QuarantineName) == null &&
                  gatePrevV1 != null &&
                  File.ReadAllText(Path.Combine(gatePrevV1.Dir, "saves", "a", "save.dat")) == "gate-a-v1" &&
                  !File.Exists(Path.Combine(gatePrevV1.Dir, "saves", "e", "save.dat")),
                "normal save growth backs up silently and rotates the old latest to previous");
            string gateGoodStamp = SaveBackups.Latest(cfg.BackupDir, "GateKeep").Stamp;
            // Partial damage: two of five save files vanish -> blocked + quarantined,
            // latest and previous untouched.
            File.Delete(Path.Combine(profiles, "GateKeep", id, "saves", "b", "save.dat"));
            File.Delete(Path.Combine(profiles, "GateKeep", id, "saves", "c", "save.dat"));
            BackupAttempt gateBlocked = m.AutoBackup("GateKeep", "auto sync", null);
            BackupInfo gateQuar = SaveBackups.Slot(cfg.BackupDir, "GateKeep", SaveBackups.QuarantineName);
            Check(gateBlocked.Blocked && gateBlocked.Backup == null && gateBlocked.Quarantined != null &&
                  gateBlocked.BlockReason.Contains("missing") &&
                  SaveBackups.Latest(cfg.BackupDir, "GateKeep").Stamp == gateGoodStamp &&
                  gateQuar != null &&
                  gateQuar.Stamp == SaveBackups.Fingerprint(Path.Combine(profiles, "GateKeep", id)),
                "partial save loss is blocked and quarantined instead of replacing latest");
            // Same damaged state again: no re-capture loop (the quarantine stamp is remembered).
            BackupAttempt gateAgain = m.AutoBackup("GateKeep", "auto sync", null);
            Check(gateAgain.Backup == null && gateAgain.Skipped &&
                  SaveBackups.Slot(cfg.BackupDir, "GateKeep", SaveBackups.QuarantineName).Stamp == gateQuar.Stamp &&
                  SaveBackups.Latest(cfg.BackupDir, "GateKeep").Stamp == gateGoodStamp,
                "the same rejected state is not re-quarantined on the next automatic pass");
            // The quarantined candidate must never leave this PC.
            string gateExtMirror = Path.Combine(root, "usb-gate", "SaveDeck Backups");
            Directory.CreateDirectory(Path.Combine(gateExtMirror, "snapshots"));
            string gateExtSaved = cfg.ExternalMirrorPath;
            cfg.ExternalMirrorPath = gateExtMirror;
            CloudSync.SyncExternalMirror(cfg, cfg.BackupDir, null);
            bool gateExtClean = !Directory.Exists(Path.Combine(gateExtMirror, "snapshots", "GateKeep", SaveBackups.QuarantineName)) &&
                                CloudSync.CountExternalSnapshots(cfg) == CloudSync.CountLocalSnapshots(cfg.BackupDir);
            cfg.ExternalMirrorPath = gateExtSaved;
            int gateQuarCopied = CloudSync.UploadSnapshotLocal(cfg, gateQuar, null);
            Check(gateExtClean && gateQuarCopied == 0 &&
                  !Directory.Exists(Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups", "GateKeep", SaveBackups.QuarantineName)),
                "quarantined candidate never reaches the external mirror or the Drive folder");
            // Restoring the good backup resolves the block.
            m.RestoreBackup("GateKeep", SaveBackups.Latest(cfg.BackupDir, "GateKeep"), null);
            Check(SaveBackups.Slot(cfg.BackupDir, "GateKeep", SaveBackups.QuarantineName) == null &&
                  m.SuspiciousSaveChange("GateKeep").Length == 0 && !m.NeedsBackup("GateKeep"),
                "restoring the good backup clears the quarantine block");
            // A zeroed save file blocks too; a manual backup then promotes deliberately.
            string gateStampBeforeZero = SaveBackups.Latest(cfg.BackupDir, "GateKeep").Stamp;
            Write(Path.Combine(profiles, "GateKeep", id, "saves", "a", "save.dat"), "");
            BackupAttempt gateZero = m.AutoBackup("GateKeep", "auto sync", null);
            Check(gateZero.Blocked && gateZero.BlockReason.Contains("empty") &&
                  SaveBackups.Latest(cfg.BackupDir, "GateKeep").Stamp == gateStampBeforeZero,
                "a zeroed save file blocks the automatic backup");
            BackupInfo gatePromoted = m.BackupProfile("GateKeep", "manual", null);
            BackupInfo gatePrevPromoted = SaveBackups.Slot(cfg.BackupDir, "GateKeep", SaveBackups.PreviousName);
            Check(gatePromoted.IsLatest &&
                  SaveBackups.Slot(cfg.BackupDir, "GateKeep", SaveBackups.QuarantineName) == null &&
                  gatePrevPromoted != null &&
                  File.ReadAllText(Path.Combine(gatePrevPromoted.Dir, "saves", "a", "save.dat")) == "gate-a-v1",
                "manual backup promotes the blocked state and rotates the good generation to previous");
            // Same-content refresh must not rotate previous.
            string gatePrevStamp = gatePrevPromoted.Stamp;
            m.BackupProfile("GateKeep", "manual", null);
            Check(SaveBackups.Slot(cfg.BackupDir, "GateKeep", SaveBackups.PreviousName).Stamp == gatePrevStamp,
                "a same-content refresh does not rotate previous");
            // Crash mid-rotation of previous: previous.__old with no previous is
            // recovered by the next backup.
            string gatePrevDir = Path.Combine(SaveBackups.SnapshotsRoot(cfg.BackupDir), "GateKeep", SaveBackups.PreviousName);
            Directory.Move(gatePrevDir, gatePrevDir + ".__old");
            m.BackupProfile("GateKeep", "manual", null);
            BackupInfo gatePrevRecovered = SaveBackups.Slot(cfg.BackupDir, "GateKeep", SaveBackups.PreviousName);
            Check(gatePrevRecovered != null && gatePrevRecovered.Stamp == gatePrevStamp &&
                  Directory.Exists(gatePrevDir) && !Directory.Exists(gatePrevDir + ".__old"),
                "an interrupted previous rotation is recovered by the next backup");
            // Crash mid-swap of latest: latest.__old with no latest is recovered and
            // then rotated into previous by the new capture (nothing lost).
            BackupInfo gateLatestNow = SaveBackups.Latest(cfg.BackupDir, "GateKeep");
            string gateLatestDir = gateLatestNow.Dir;
            Directory.Move(gateLatestDir, gateLatestDir + ".__old");
            Write(Path.Combine(profiles, "GateKeep", id, "saves", "a", "save.dat"), "gate-a-v2");
            m.BackupProfile("GateKeep", "manual", null);
            BackupInfo gatePrevFromRecovery = SaveBackups.Slot(cfg.BackupDir, "GateKeep", SaveBackups.PreviousName);
            Check(gatePrevFromRecovery != null && gatePrevFromRecovery.Stamp == gateLatestNow.Stamp &&
                  !Directory.Exists(gateLatestDir + ".__old") &&
                  File.ReadAllText(Path.Combine(gatePrevFromRecovery.Dir, "saves", "a", "save.dat")) == "",
                "an interrupted latest swap is recovered and the old latest rotates to previous");
            // Byte-shrink gate on a large baseline; runner update aborts on it too.
            for (int i = 0; i < 4; i++)
                Write(Path.Combine(profiles, "GateShrink", id, "saves", "f" + i, "save.dat"), new string('s', 4096));
            m.BackupProfile("GateShrink", "manual", null);
            for (int i = 0; i < 4; i++)
                Write(Path.Combine(profiles, "GateShrink", id, "saves", "f" + i, "save.dat"), new string('t', 4096));
            BackupAttempt shrinkSame = m.AutoBackup("GateShrink", "auto sync", null);
            Check(shrinkSame.Backup != null && !shrinkSame.Blocked,
                "same-size save rewrites pass the gate silently");
            for (int i = 0; i < 4; i++)
                Write(Path.Combine(profiles, "GateShrink", id, "saves", "f" + i, "save.dat"), "tiny");
            BackupAttempt shrinkBlocked = m.AutoBackup("GateShrink", "auto sync", null);
            Check(shrinkBlocked.Blocked && shrinkBlocked.BlockReason.Contains("shrank"),
                "a collapse of saved bytes blocks the automatic backup");
            string gateShrinkLatestStamp = SaveBackups.Latest(cfg.BackupDir, "GateShrink").Stamp;
            bool updateAborted = false;
            try { m.SnapshotAllProfiles("pre-update", null); }
            catch (IOException ex)
            {
                updateAborted = ex.Message.Contains("GateShrink") && ex.Message.Contains("look damaged");
            }
            Check(updateAborted &&
                  SaveBackups.Latest(cfg.BackupDir, "GateShrink").Stamp == gateShrinkLatestStamp,
                "the runner-update pre-snapshot aborts on suspicious saves before anything changes");
            // Version-folder churn: the real save layout bumps saves\<container>\vNN\ on
            // every save and drops the old folder. That is normal progression, not loss.
            Write(Path.Combine(profiles, "GateVer", id, "saves", "contA", "v3", "0"), "ver-a-v1");
            Write(Path.Combine(profiles, "GateVer", id, "saves", "contA", "v3", "1"), "x");
            Write(Path.Combine(profiles, "GateVer", id, "saves", "contB", "v7", "0"), "ver-b-v1");
            Write(Path.Combine(profiles, "GateVer", id, "saves", "contB", "v7", "manifest"), "m");
            m.BackupProfile("GateVer", "manual", null);
            // Normal progression: versions bump (v3->v4, v7->v8), old folders dropped, one file added.
            FileUtil.DeleteTreeSafe(Path.Combine(profiles, "GateVer", id, "saves", "contA", "v3"));
            FileUtil.DeleteTreeSafe(Path.Combine(profiles, "GateVer", id, "saves", "contB", "v7"));
            Write(Path.Combine(profiles, "GateVer", id, "saves", "contA", "v4", "0"), "ver-a-v2-with-more-progress");
            Write(Path.Combine(profiles, "GateVer", id, "saves", "contA", "v4", "1"), "x");
            Write(Path.Combine(profiles, "GateVer", id, "saves", "contA", "v4", "blobs"), "blob");
            Write(Path.Combine(profiles, "GateVer", id, "saves", "contB", "v8", "0"), "ver-b-v2");
            Write(Path.Combine(profiles, "GateVer", id, "saves", "contB", "v8", "manifest"), "m");
            // Rehearse the stale false quarantine a raw-path heuristic leaves behind:
            // same current stamp, but version-aware comparison says the state is fine.
            SaveBackups.CreateNamed(cfg.BackupDir, "GateVer", Path.Combine(profiles, "GateVer", id),
                id, "auto sync", null, SaveBackups.QuarantineName);
            BackupAttempt verBump = m.AutoBackup("GateVer", "auto sync", null);
            BackupInfo verPrev = SaveBackups.Slot(cfg.BackupDir, "GateVer", SaveBackups.PreviousName);
            Check(verBump.Backup != null && !verBump.Blocked &&
                  SaveBackups.Slot(cfg.BackupDir, "GateVer", SaveBackups.QuarantineName) == null &&
                  verPrev != null &&
                  File.ReadAllText(Path.Combine(verPrev.Dir, "saves", "contA", "v3", "0")) == "ver-a-v1",
                "version-folder churn passes the gate, promotes, and self-heals a stale quarantine");
            // Real loss under the bumped versions still blocks: 2 of 5 version-free files gone.
            File.Delete(Path.Combine(profiles, "GateVer", id, "saves", "contA", "v4", "0"));
            File.Delete(Path.Combine(profiles, "GateVer", id, "saves", "contB", "v8", "0"));
            BackupAttempt verLoss = m.AutoBackup("GateVer", "auto sync", null);
            Check(verLoss.Blocked && verLoss.BlockReason.Contains("missing"),
                "real file loss under a bumped version folder still blocks");
            // Rename migrates previous too; deleting previous never orphans the profile.
            Write(Path.Combine(profiles, "GateRename", id, "saves", "slot1", "save.dat"), "rename-v1");
            m.BackupProfile("GateRename", "manual", null);
            Write(Path.Combine(profiles, "GateRename", id, "saves", "slot1", "save.dat"), "rename-v2");
            m.BackupProfile("GateRename", "manual", null);
            m.RenameProfile("GateRename", "GateRenamed");
            BackupInfo renamedPrev = SaveBackups.Slot(cfg.BackupDir, "GateRenamed", SaveBackups.PreviousName);
            Check(renamedPrev != null && SaveBackups.Latest(cfg.BackupDir, "GateRenamed") != null &&
                  m.ListBackups("GateRename").Count == 0 &&
                  File.ReadAllText(Path.Combine(renamedPrev.Dir, "saves", "slot1", "save.dat")) == "rename-v1",
                "rename migrates the previous generation alongside latest");
            CloudSync.UploadSnapshotLocal(cfg, renamedPrev, null);
            string renamedPrevMirror = Path.Combine(cfg.CloudDrivePath, "SaveDeck Backups", "GateRenamed", SaveBackups.PreviousName);
            m.DeleteBackup(renamedPrev);
            Check(!Directory.Exists(renamedPrevMirror) && m.GetProfile("GateRenamed") != null &&
                  SaveBackups.Latest(cfg.BackupDir, "GateRenamed") != null,
                "deleting previous removes its cloud copy but keeps the profile (latest remains)");

            // --- Rename onto a tombstoned name: the retained copy must survive in
            // every store (external mirror included), with no phantom cloud entry.
            Console.WriteLine("Rename tombstone collision");
            string extMirror2 = Path.Combine(root, "usb2", "SaveDeck Backups");
            Directory.CreateDirectory(Path.Combine(extMirror2, "snapshots"));
            cfg.CloudEnabled = false;

            // Existing-state heal: retained local latest + matching tombstone is
            // mirrored and the stale tombstone cleared (not mirror-deleted).
            Write(Path.Combine(profiles, "HealTomb", id, "saves", "slot1", "save.dat"), "heal-content");
            BackupInfo healB = m.BackupProfile("HealTomb", "manual", null);
            cfg.ExternalMirrorPath = extMirror2;
            CloudSync.SyncExternalMirror(cfg, cfg.BackupDir, null);
            string healExtDir = Path.Combine(extMirror2, "snapshots", "HealTomb", "latest");
            Check(Directory.Exists(healExtDir), "setup: external copy exists before the stale tombstone");
            SaveBackups.RecordDeleted(cfg.BackupDir, "HealTomb", healB.Stamp);
            CloudSync.SyncExternalMirror(cfg, cfg.BackupDir, null);
            Check(Directory.Exists(healExtDir) &&
                  SaveBackups.DeletedStamp(cfg.BackupDir, "HealTomb").Length == 0,
                "external sync keeps a retained local snapshot and clears its stale tombstone");
            m.DeleteAllBackups("HealTomb");
            cfg.ExternalMirrorPath = "";

            // Auto-backup gate heal: retained identical latest clears the stale
            // tombstone without making a new snapshot (deliberate deletions have
            // no local latest, so they stay suppressed).
            Write(Path.Combine(profiles, "HealAuto", id, "saves", "slot1", "save.dat"), "heal-auto-content");
            BackupInfo healAutoB = m.BackupProfile("HealAuto", "manual", null);
            SaveBackups.RecordDeleted(cfg.BackupDir, "HealAuto", healAutoB.Stamp);
            BackupAttempt healAuto = m.AutoBackup("HealAuto", "startup", null);
            Check(healAuto.Backup == null && healAuto.Skipped &&
                  SaveBackups.DeletedStamp(cfg.BackupDir, "HealAuto").Length == 0 &&
                  m.ListBackups("HealAuto").Count == 1,
                "auto-backup clears a stale tombstone when the identical latest was retained");
            m.DeleteAllBackups("HealAuto");

            // Full collision: duplicate, delete the original's backup (tombstones
            // the shared stamp under the original name), then rename the retained
            // copy onto that name. Every store must keep the snapshot.
            Write(Path.Combine(profiles, "BaseTomb", id, "saves", "slot1", "save.dat"), "tomb-content");
            Write(Path.Combine(profiles, "BaseTomb", id, "storage", "blob.dat"), "tomb-storage");
            BackupInfo baseB = m.BackupProfile("BaseTomb", "manual", null);
            m.DuplicateProfile("BaseTomb", "CopyTomb", null);
            BackupInfo copyB2 = m.BackupProfile("CopyTomb", "manual", null);
            cfg.ExternalMirrorPath = extMirror2;
            CloudSync.SyncExternalMirror(cfg, cfg.BackupDir, null);
            Check(Directory.Exists(Path.Combine(extMirror2, "snapshots", "CopyTomb", "latest")) &&
                  Directory.Exists(Path.Combine(extMirror2, "snapshots", "BaseTomb", "latest")),
                "setup: both incarnations mirrored externally");
            cfg.ExternalMirrorPath = "";
            m.DeleteBackup(baseB);
            Check(m.GetProfile("BaseTomb") == null &&
                  SaveBackups.DeletedStamp(cfg.BackupDir, "BaseTomb") == baseB.Stamp &&
                  m.GetProfile("CopyTomb") != null,
                "setup: original deleted and tombstoned, retained copy untouched");
            cfg.ExternalMirrorPath = extMirror2;
            m.RenameProfile("CopyTomb", "BaseTomb");
            Check(m.GetProfile("BaseTomb") != null &&
                  SaveBackups.DeletedStamp(cfg.BackupDir, "BaseTomb").Length == 0,
                "renaming the retained copy onto the tombstoned name clears the stale tombstone");
            CloudSync.SyncExternalMirror(cfg, cfg.BackupDir, null);
            Check(File.ReadAllText(Path.Combine(extMirror2, "snapshots", "BaseTomb", "latest", "saves", "slot1", "save.dat")) == "tomb-content" &&
                  !Directory.Exists(Path.Combine(extMirror2, "snapshots", "CopyTomb")),
                "external mirror follows the rename and keeps the retained snapshot (no phantom old name)");

            // Phantom-entry fix at the listing layer: a cached entry fetched under
            // the old name re-labels to the renamed profile.
            SaveBackups.RecordRename(cfg.BackupDir, "CopyTomb", "BaseTomb");
            BackupInfo staleCloud = new BackupInfo();
            staleCloud.Profile = "CopyTomb";
            staleCloud.CloudName = "latest";
            staleCloud.Stamp = copyB2.Stamp;
            List<BackupInfo> staleList = new List<BackupInfo> { staleCloud };
            Check(CloudSync.RenameJournalAffects(staleList, cfg.BackupDir),
                "journal-affect detection flags a pre-rename cached cloud listing");
            CloudSync.ApplyRenameJournal(staleList, cfg.BackupDir, new string[] { "BaseTomb", "Alpha" });
            Check(staleCloud.Profile == "BaseTomb",
                "cached cloud entry under the old name re-labels to the renamed profile");
            BackupInfo reusedCloud = new BackupInfo();
            reusedCloud.Profile = "CopyTomb";
            List<BackupInfo> reusedList = new List<BackupInfo> { reusedCloud };
            CloudSync.ApplyRenameJournal(reusedList, cfg.BackupDir, new string[] { "CopyTomb", "BaseTomb" });
            Check(reusedCloud.Profile == "CopyTomb",
                "cloud entry is not re-labeled when the old name is a current profile again");
            SaveBackups.ClearRename(cfg.BackupDir, "CopyTomb");
            cfg.ExternalMirrorPath = "";
            m.DeleteAllBackups("BaseTomb");

            string sharedDir = Path.Combine(profiles, "SharedAlias", id);
            Directory.CreateDirectory(sharedDir);
            Write(Path.Combine(sharedDir, "storage", "blob.dat"), "alias-storage");
            Junction.Create(Path.Combine(sharedDir, "saves"),
                Path.Combine(profiles, "Alpha", id, "saves"));
            ProfileInfo aliasInfo = m.GetProfile("SharedAlias");
            ProfileInfo alphaNow = m.GetProfile("Alpha");
            Check(aliasInfo != null && aliasInfo.IsShared && aliasInfo.SharedWith == "Alpha",
                "an alias resolving to another profile's saves is flagged Shared");
            Check(alphaNow != null && alphaNow.IsShared,
                "the real side of a shared pair is flagged too");
            bool switchRefused = false;
            try { m.SetActive("SharedAlias"); }
            catch (InvalidOperationException) { switchRefused = true; }
            Check(switchRefused && m.ActiveProfile() != "SharedAlias",
                "activating a shared alias is refused while the names share one folder");

            Console.WriteLine("Title adoption (runner key upgrade)");
            string runnerTitle = Path.Combine(root, "runner-title");
            string oldTitle = "1111AAAA";
            string newTitle = "2222BBBB";
            Write(Path.Combine(runnerTitle, "profiles", "Solo", oldTitle, "saves", "slot1", "save.dat"), "solo-save");
            Write(Path.Combine(runnerTitle, "profiles", "Solo", oldTitle, "settings.ini"), "solo-settings");
            AppConfig cfgSolo = new AppConfig();
            cfgSolo.RunnerDir = runnerTitle;
            cfgSolo.TitleId = oldTitle;
            Manager mSolo = new Manager(cfgSolo);
            int adoptedCount = mSolo.AdoptTitleId(newTitle);
            Check(adoptedCount == 1 && mSolo.TitleId == newTitle &&
                  !Directory.Exists(Path.Combine(runnerTitle, "profiles", "Solo", oldTitle)) &&
                  File.ReadAllText(Path.Combine(runnerTitle, "profiles", "Solo", newTitle, "saves", "slot1", "save.dat")) == "solo-save" &&
                  File.Exists(Path.Combine(runnerTitle, "profiles", "Solo", newTitle, "settings.ini")),
                "AdoptTitleId renames the old title folder in place with every file intact");
            Check(mSolo.AdoptTitleId(newTitle) == 0, "AdoptTitleId is a no-op once adopted");
            string runner3 = Path.Combine(root, "runner3");
            Write(Path.Combine(runner3, "profiles", "A", oldTitle, "saves", "s.dat"), "a");
            Write(Path.Combine(runner3, "profiles", "B", oldTitle, "saves", "s.dat"), "b");
            Write(Path.Combine(runner3, "profiles", "C", newTitle, "saves", "s.dat"), "c");
            Check(Manager.DetectTitleId(runner3, "") == oldTitle,
                "title detection elects the majority title when old and new coexist");

            Console.WriteLine("Runner cache care");
            string cacheRunner = Path.Combine(root, "runner-cache");
            string cacheDir = Path.Combine(cacheRunner, "cache");
            DateTime cutoff = DateTime.Now.AddDays(-1);
            DateTime oldTime = cutoff.AddDays(-1);
            DateTime newTime = DateTime.Now;
            string pipeOld = Path.Combine(cacheDir, "pipelines", "blobs-x", "ab", "oldhash");
            string pipeFresh = Path.Combine(cacheDir, "pipelines", "blobs-x", "cd", "freshhash");
            string pipeIndex = Path.Combine(cacheDir, "pipelines", "created-pipelines.bin");
            string shaderOld = Path.Combine(cacheDir, "shaders", "ef", "oldshader");
            string dstore = Path.Combine(cacheDir, "dstorage", "data.bin");
            string image = Path.Combine(cacheDir, "images", "title.dll");
            Write(pipeOld, new string('p', 100));
            Write(pipeFresh, new string('f', 60));
            Write(pipeIndex, new string('i', 40));
            Write(shaderOld, new string('s', 50));
            Write(dstore, new string('d', 200));
            Write(image, new string('g', 30));
            File.SetLastWriteTime(pipeOld, oldTime);
            File.SetLastWriteTime(pipeIndex, oldTime);
            File.SetLastWriteTime(shaderOld, oldTime);
            File.SetLastWriteTime(dstore, oldTime);
            File.SetLastWriteTime(image, oldTime);
            File.SetLastWriteTime(pipeFresh, newTime);
            string buildTxt = Path.Combine(cacheRunner, "BUILD.txt");
            Write(buildTxt, "stub build");
            File.SetLastWriteTime(buildTxt, cutoff);
            Check(Math.Abs((CacheCare.InstallCutoff(cacheRunner) - cutoff).TotalSeconds) < 3,
                "install cutoff is read from BUILD.txt");
            CacheScan scan = CacheCare.Scan(cacheRunner, cutoff);
            Check(scan.Exists && scan.TotalFiles == 6 && scan.PipelinesFiles == 3 &&
                  scan.ShadersFiles == 1 && scan.DstorageFiles == 1 && scan.ImagesFiles == 1 &&
                  scan.DstorageBytes == 200,
                "cache scan measures every class separately");
            Check(scan.StaleCount == 2 && scan.StaleBytes == 150,
                "stale = untouched pipelines/shaders entries only (index, dstorage, images and fresh files excluded)");
            Check(!CacheCare.Scan(Path.Combine(root, "no-such-runner"), DateTime.MinValue).Exists,
                "scan of a missing cache reports not-exists instead of throwing");
            string outsider = Path.Combine(cacheRunner, "data", "keep-save.dat");
            Write(outsider, "precious");
            scan.StaleFiles.Add(outsider);
            CacheCleanResult cleaned = CacheCare.CleanStale(scan, null);
            Check(cleaned.FilesDeleted == 2 && cleaned.Skipped >= 1 &&
                  !File.Exists(pipeOld) && !File.Exists(shaderOld) && File.Exists(outsider),
                "clean deletes only validated stale entries and refuses the tampered outsider path");
            Check(File.Exists(pipeFresh) && File.Exists(pipeIndex) &&
                  File.Exists(dstore) && File.Exists(image),
                "clean keeps fresh entries, the class-root index, dstorage and images");
            Check(!Directory.Exists(Path.Combine(cacheDir, "pipelines", "blobs-x", "ab")) &&
                  Directory.Exists(Path.Combine(cacheDir, "pipelines")) &&
                  Directory.Exists(Path.Combine(cacheDir, "pipelines", "blobs-x", "cd")),
                "emptied blob folders are pruned while class roots and live folders stay");

            Console.WriteLine("Junction safety");
            string link = Path.Combine(root, "safety-link");
            string target = Path.Combine(root, "safety-target");
            Write(Path.Combine(target, "keep.txt"), "keep");
            Junction.Create(link, target);
            Check(Junction.GetTarget(link) == target, "junction target read back");
            Junction.Remove(link);
            Check(!Directory.Exists(link) && File.Exists(Path.Combine(target, "keep.txt")),
                "removing a junction leaves the target intact");
            bool guarded = false;
            try { Junction.Remove(target); } catch (IOException) { guarded = true; }
            Check(guarded, "refuses to remove a real folder with the junction helper");

            Console.WriteLine("PortWatch and runner layouts");
            Check(Runners.PortWatchUrl == "https://portwatch-vi.xyz/",
                "PortWatch URL is the official status site");
            string sample = "{\"updated\":\"2026-12-22T06:17:23Z\",\"" +
                "efforts\":[{\"id\":\"a\",\"tags\":[\"x\",\"y\"]},{\"id\":\"b\"}]," +
                "\"news\":[{\"title\":\"[ ] taken down\"}],\"nukedBuilds\":[]," +
                "\"note\":\"brackets [inside] strings\"}";
            Check(PortWatchProbe.CountArrayItems(sample, "efforts") == 2 &&
                  PortWatchProbe.CountArrayItems(sample, "news") == 1 &&
                  PortWatchProbe.CountArrayItems(sample, "nukedBuilds") == 0 &&
                  PortWatchProbe.CountArrayItems(sample, "missing") == -1,
                "PortWatch array counts ignore nested arrays and brackets inside strings");
            Check(PortWatchProbe.DescribeStatus(451).Contains("451") &&
                  PortWatchProbe.DescribeStatus(404).Contains("404") &&
                  PortWatchProbe.DescribeStatus(0).Contains("reached"),
                "HTTP status descriptions explain takedown and missing sources");
            RunnerInfo noSource = new RunnerInfo();
            noSource.Found = true;
            noSource.Version = "1.3.1";
            Check(RunnerUpdates.Check(noSource).Error.Contains("PortWatch"),
                "a runner with no recorded source directs the user to the PortWatch page");
            string vodkaDir = Path.Combine(root, "vodka-portable");
            Write(Path.Combine(vodkaDir, "vodka.exe"), "exe");
            Check(Runners.IsVodka(vodkaDir) && Runners.IsRunner(vodkaDir) &&
                  Runners.LarpExe(vodkaDir) == Path.Combine(vodkaDir, "vodka.exe"),
                "a portable VODKA folder is recognised by vodka.exe");
            string larpDir = Path.Combine(root, "larp-layout");
            Write(Path.Combine(larpDir, "bin", "larp.exe"), "exe");
            Write(Path.Combine(larpDir, "vodka.exe"), "exe");
            Check(!Runners.IsVodka(larpDir) &&
                  Runners.LarpExe(larpDir) == Path.Combine(larpDir, "bin", "larp.exe"),
                "the classic bin/larp.exe layout keeps priority over a stray root executable");
        }
    }
}
