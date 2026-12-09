// SaveDeck - UI smoke test for the import progress path.
// Run through test-ui.ps1. Uses a throwaway sandbox; never touches the real runner.
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using SaveDeck;

internal static class UiSmoke
{
    [STAThread]
    private static int Main(string[] args)
    {
        string root = Path.Combine(Path.GetTempPath(), "cnf-ui-smoke-data");
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            string id = "7952987A";
            string runner = Path.Combine(root, "runner");
            Directory.CreateDirectory(Path.Combine(runner, "bin"));
            File.WriteAllText(Path.Combine(runner, "bin", "larp.exe"), "stub");
            Directory.CreateDirectory(Path.Combine(root, "game"));
            File.WriteAllText(Path.Combine(root, "game", "game_scarlett_master.exe"), "stub");
            File.WriteAllText(Path.Combine(runner, "game-dir.txt"), Path.Combine(root, "game"));

            string src = args.Length > 0 ? args[0] : null;
            if (string.IsNullOrEmpty(src) || !Directory.Exists(src))
            {
                src = Path.Combine(root, "victory", "data", id);
                Directory.CreateDirectory(Path.Combine(src, "saves", "slot1"));
                File.WriteAllText(Path.Combine(src, "saves", "slot1", "save.dat"), "save-data");
                Directory.CreateDirectory(Path.Combine(src, "storage"));
                File.WriteAllText(Path.Combine(src, "storage", "blob.dat"), "blob-data");
                File.WriteAllText(Path.Combine(src, "settings.ini"), "do-not-copy");
                Directory.CreateDirectory(Path.Combine(src, "temp"));
                File.WriteAllText(Path.Combine(src, "temp", "junk.tmp"), "junk");
            }

            Console.WriteLine("Import source: " + src);

            AppConfig cfg = new AppConfig();
            cfg.RunnerDir = runner;
            cfg.TitleId = id;
            Manager m = new Manager(cfg);

            // Regression: this used to throw "Control does not support transparent
            // background colors" and abort the import before it started.
            Console.WriteLine("Constructing MarqueeBar...");
            using (MarqueeBar bar = new MarqueeBar()) { bar.Start(); bar.Stop(); }
            Console.WriteLine("  ok");

            Console.WriteLine("Constructing ToggleSwitch...");
            using (ToggleSwitch toggle = new ToggleSwitch())
            {
                toggle.Text = "FPS counter";
                toggle.SetCheckedSilent(true);
                toggle.SetCheckedSilent(false);
            }
            Console.WriteLine("  ok");

            Console.WriteLine("Constructing SelectControl...");
            using (SelectControl select = new SelectControl())
            {
                select.Items = new string[] { "Default", "60", "120" };
                select.SetSelectedSilent(2);
                int changes = 0;
                select.SelectionChanged += delegate { changes++; };
                select.SelectedIndex = 1;
                Check(select.SelectedIndex == 1 && select.SelectedText == "60",
                    "select control exposes the chosen item");
                Check(changes == 1, "select control raises one change event");
            }
            Console.WriteLine("  ok");

            Console.WriteLine("Running ProgressDialog + Manager.Import...");
            Exception error;
            ImportResult result = ProgressDialog.Run<ImportResult>(null, "Importing save",
                delegate(Action<string> report)
                {
                    return m.Import(src, "Smoke", report);
                }, out error);

            if (error != null)
            {
                Console.WriteLine("FAIL import error: " + error);
                return 1;
            }
            Console.WriteLine("  bytes=" + result.Bytes + " missingSaves=" + result.MissingSaves +
                              " missingStorage=" + result.MissingStorage +
                              " emptySaves=" + result.EmptySaves + " emptyStorage=" + result.EmptyStorage +
                              " hadSettings=" + result.HadSettings + " hadTemp=" + result.HadTemp);
            if (result.MissingSaves || result.MissingStorage)
            {
                Console.WriteLine("FAIL source had no saves/storage: " + src);
                return 1;
            }
            if (result.Bytes <= 0 || result.EmptySaves)
            {
                Console.WriteLine("FAIL import copied no save data. This is the regression that made");
                Console.WriteLine("     a profile look imported while the game started a new save.");
                return 1;
            }

            string profile = Path.Combine(runner, "profiles", "Smoke", id);
            Check(Directory.Exists(Path.Combine(profile, "saves")), "imported saves folder");
            Check(Directory.Exists(Path.Combine(profile, "storage")), "imported storage folder");
            Check(!File.Exists(Path.Combine(profile, "settings.ini")), "settings.ini not copied");
            Check(!Directory.Exists(Path.Combine(profile, "temp")), "temp not copied");
            Check(!Directory.Exists(Path.Combine(profile, id)), "no nested title folder");
            Check(FileUtil.CountReparsePoints(Path.Combine(runner, "profiles", "Smoke")) == 0,
                "imported profile is private (no junctions)");
            if (result.IsLinked)
                Check(result.LinkedSavesTo.Length > 0 || result.LinkedStorageTo.Length > 0 ||
                      result.LinkedTitleTo.Length > 0,
                    "linked source was reported by the import");

            List<ProfileInfo> list = m.ListProfiles();
            ProfileInfo smoke = null;
            foreach (ProfileInfo pi in list)
                if (pi.Name == "Smoke") smoke = pi;
            Check(smoke != null && smoke.HasSaves && smoke.HasStorage, "imported profile reports saves + storage");
            Check(smoke != null && smoke.SaveReady && smoke.StorageReady && smoke.SavesHaveFiles,
                "imported profile is genuinely save-ready (not empty)");
            Check(smoke != null && FileUtil.DirectorySize(Path.Combine(smoke.TitleDir, "saves")) > 0,
                "imported save data has a non-zero size");

            m.SetActive("Smoke");
            Check(m.ActiveProfile() == "Smoke", "imported profile can be activated");

            Console.WriteLine("Isolated backup + dialog construction...");
            cfg.BackupDir = Path.Combine(root, "backups");
            cfg.BackupsEnabled = true;
            cfg.BackupKeep = 2;
            Check(SaveBackups.IsIsolated(cfg.BackupDir, runner), "backup root is isolated from the runner");
            Check(!SaveBackups.IsIsolated(Path.Combine(runner, "backups"), runner),
                "backup root inside the runner is refused");

            Exception backupError;
            BackupInfo backup = ProgressDialog.Run<BackupInfo>(null, "Backing up saves",
                delegate(Action<string> report)
                {
                    return m.BackupProfile("Smoke", "manual", report);
                }, out backupError);
            Check(backupError == null && backup != null, "manual backup ran");
            Check(File.Exists(Path.Combine(backup.Dir, "saves", "slot1", "save.dat")),
                "backup holds the imported save");
            Check(File.Exists(Path.Combine(backup.Dir, SaveBackups.MetaName)),
                "backup has its metadata file");
            Check(!File.Exists(Path.Combine(backup.Dir, "settings.ini")),
                "backup does not carry settings.ini");

            using (BackupsDialog dialog = new BackupsDialog(null, m, cfg, "Smoke", null))
            {
                Check(dialog.Text == "Save backups", "backup dialog constructs");
            }

            m.CreateProfile("Smoke2");
            m.SetActive("Smoke2");
            m.DeleteProfile("Smoke");
            Check(m.ListBackups("Smoke").Count > 0, "backups survive deleting the profile");
            Check(m.ListBackupProfiles().Exists(delegate(string n) { return n == "Smoke"; }),
                "deleted profile is still offered from its backups");
            using (BackupsDialog dialog = new BackupsDialog(null, m, cfg, "Smoke", null))
            {
                Check(dialog.Text == "Save backups", "backup dialog opens for a deleted profile");
            }

            Console.WriteLine("UI SMOKE PASSED");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL exception: " + ex);
            return 1;
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("check failed: " + label);
        Console.WriteLine("  ok   " + label);
    }
}
