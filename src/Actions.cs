// SaveDeck - button actions.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SaveDeck
{
    public sealed partial class MainForm
    {
        private void BrowseRunner(object sender, EventArgs e)
        {
            string start = Directory.Exists(manager.RunnerDir)
                ? manager.RunnerDir
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string picked = FolderPickerDialog.Pick(this,
                "Choose the runner folder", start, FolderPickMode.Runner, manager.TitleId);
            if (picked != null) UseRunner(picked);
        }

        private void RunnerKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            UseRunner(Environment.ExpandEnvironmentVariables(runnerBox.Text.Trim().Trim('"')));
        }

        private void UseRunner(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            try { dir = Path.GetFullPath(dir); }
            catch { }
            if (!Directory.Exists(dir))
            {
                MessageBox.Show(this, "That folder does not exist:\n" + dir, "Runner folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.Equals(dir.TrimEnd('\\'), manager.RunnerDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                runnerBox.Text = dir;
                return;
            }
            if (!Runners.IsRunner(dir))
            {
                MessageBox.Show(this,
                    "The runner executable was not found in:\n" + dir +
                    "\n\nNothing was changed. Pick the Runner folder that contains the runner executable.",
                    "Runner folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            config.RunnerDir = dir;
            config.ActiveProfile = "";
            manager = new Manager(config);
            SyncControlsFromConfig();
            RefreshRunnerInfo();
            RefreshProfiles(null);
            SaveConfig();
            CheckRunnerUpdates();

            if (!manager.IsReady)
                MessageBox.Show(this,
                    "The runner executable was not found in:\n" + dir +
                    "\n\nPick the Runner folder that contains the runner executable.",
                    "Runner folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else
                SetStatus("Using " + dir + ". Active profile: " + (manager.ActiveProfile() ?? "none"),
                    Theme.Green, false);
        }

        private void NewProfile(object sender, EventArgs e)
        {
            string suggested = manager.UniqueName("Player " + (list.Items.Count + 1));
            string name = AskName("New profile", "Name for the new save profile:", suggested);
            if (name == null) return;
            try
            {
                manager.CreateProfile(name);
                RefreshProfiles(name);
                SetStatus("Created profile \"" + name + "\". Activate it to start a fresh save.", Theme.Green, false);
            }
            catch (Exception ex) { ShowError("New profile", ex); }
        }

        private void ImportProfile(object sender, EventArgs e)
        {
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before importing a save, so no file is in use.",
                    "Import save", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (ProcessUtil.OtherProfileToolRunning())
            {
                if (MessageBox.Show(this,
                        "Another profile tool is running. It can move profiles or change the data folder while you import.\n\nClose it first, then import. Continue anyway?",
                        "Another tool is running", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }

            string start = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string picked = FolderPickerDialog.Pick(this,
                "Import a save folder", start, FolderPickMode.Import, manager.TitleId);
            if (picked == null) return;

            string title;
            try { title = Manager.FindImportTitle(picked, manager.TitleId); }
            catch (Exception ex) { ShowError("Import save", ex); return; }

            if (title == null)
            {
                MessageBox.Show(this,
                    "No save folder was found in:\n" + picked +
                    "\n\nLook for a folder named " + manager.TitleId +
                    " that contains \"saves\" and \"storage\".",
                    "Import save", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string savesDir = Path.Combine(title, "saves");
            string storageDir = Path.Combine(title, "storage");
            bool hasSaves = Directory.Exists(savesDir);
            bool hasStorage = Directory.Exists(storageDir);
            bool savesBroken = !hasSaves && FileUtil.IsBrokenLink(savesDir);
            bool storageBroken = !hasStorage && FileUtil.IsBrokenLink(storageDir);
            bool savesHaveFiles = hasSaves && FileUtil.ContainsFile(savesDir);
            bool storageHaveFiles = hasStorage && FileUtil.ContainsFile(storageDir);

            if (savesBroken || storageBroken)
            {
                MessageBox.Show(this,
                    "The selected save folder contains a broken link:\n" + title +
                    "\n\nThe \"" + (savesBroken ? "saves" : "storage") + "\" folder is a junction whose target is missing." +
                    "\n\nPick the original folder instead, or repair the link first.",
                    "Import save", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            string linkTitle = FileUtil.LinkTarget(title);
            string linkSaves = FileUtil.LinkTarget(savesDir);
            string linkStorage = FileUtil.LinkTarget(storageDir);
            string sameAs = manager.FindProfileSharingTitle(title);

            // A player folder can be an empty shell whose "saves"/"storage" are junctions to a
            // different player. That is not a separate save: importing it would silently copy the
            // other profile under a new name (the exact "Mhmd is the same size as Moth" trap).
            // Duplicate is the explicit way to make a copy; Import is for a save we do not have.
            if (!string.IsNullOrEmpty(sameAs))
            {
                string aliasTarget = linkTitle != null ? linkTitle :
                    linkSaves != null ? linkSaves :
                    linkStorage != null ? linkStorage : "";
                string alias =
                    "This folder is not a separate save.\n\n" +
                    "Its save files are the same data as the existing profile \"" + sameAs + "\"";
                if (aliasTarget.Length > 0) alias += ":\n" + aliasTarget;
                alias += "\n\nImporting it would only create a second copy of \"" + sameAs +
                         "\" under another name. This folder does not contain its own progress." +
                         "\n\nUse Duplicate if you really want a copy, or pick the folder that holds " +
                         "the original save for the profile you are importing.";
                MessageBox.Show(this, alias, "Not a separate save",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (linkTitle != null || linkSaves != null || linkStorage != null)
            {
                string linked =
                    "This save folder is a link to another location, not a private copy:\n\n";
                if (linkTitle != null) linked += "  whole folder  ->  " + linkTitle + "\n";
                if (linkSaves != null) linked += "  saves         ->  " + linkSaves + "\n";
                if (linkStorage != null) linked += "  storage       ->  " + linkStorage + "\n";
                linked += "\nImporting copies the real files behind the link into a new private profile. " +
                          "The original data is not modified, and later changes to the two profiles stay separate." +
                          "\n\nImport this linked save?";
                if (MessageBox.Show(this, linked, "Linked save folder",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Information,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }

            if (!savesHaveFiles)
            {
                string emptyReason = hasSaves
                    ? "The \"saves\" folder in this source is empty (0 files)."
                    : "This source has no \"saves\" folder.";
                if (MessageBox.Show(this,
                        emptyReason + "\n\nImporting it would create an empty profile, and launching that profile would start a brand-new game." +
                        "\n\nIf you copied a profile folder with Explorer, its junctioned save files may not have been copied. Pick the original store or use the Import folder button on the real save folder." +
                        "\n\nImport it anyway?",
                        "No save files found", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }

            string name = AskName("Import save", "Name for the imported profile:",
                manager.UniqueName(SuggestImportName(title)));
            if (name == null) return;

            string savesState = !hasSaves ? "missing" : savesHaveFiles ? "files found" : "EMPTY (0 files)";
            string storageState = !hasStorage ? "missing" : storageHaveFiles ? "files found" : "empty";
            string message =
                "Import this save?\n\nFrom:\n" + title +
                "\n\nSource status:\n  saves: " + savesState +
                "\n  storage: " + storageState +
                "\n\nInto a new profile called:\n" + name +
                "\n\nCopied:\n  saves\n  storage\n\nNot copied:\n  settings.ini, temp, crash logs";
            if (linkTitle != null || linkSaves != null || linkStorage != null)
                message += "\n\nSource is linked; the import copies the real files privately.";
            if (MessageBox.Show(this, message, "Import save",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            SetStatus("Importing \"" + name + "\"...", Theme.Cyan, true);
            Exception error;
            ImportResult result = ProgressDialog.Run<ImportResult>(this, "Importing save",
                delegate(Action<string> report) { return manager.Import(title, name, report); },
                out error);

            if (error != null)
            {
                SetStatus("Import failed: " + error.Message, Theme.Red, false);
                ShowError("Import failed", error);
                return;
            }

            RefreshProfiles(name);
            SetStatus("Imported \"" + name + "\" (" + FileUtil.FormatBytes(result.Bytes) + ").",
                Theme.Green, false);

            string summary = "Imported \"" + name + "\".\n" + FileUtil.FormatBytes(result.Bytes) + " copied.";
            if (result.MissingSaves)
                summary += "\n\nWarning: the source had no \"saves\" folder. The game may start a fresh save.";
            if (result.EmptySaves)
                summary += "\n\nWarning: the source's \"saves\" folder was EMPTY. No save files were imported; the game will start a fresh save.";
            if (result.MissingStorage)
                summary += "\n\nWarning: the source had no \"storage\" folder.";
            if (result.EmptyStorage)
                summary += "\n\nWarning: the source's \"storage\" folder was empty.";
            if (result.Bytes == 0)
                summary += "\n\nNothing was copied. Check that you picked the folder that contains the real save files.";
            if (result.HadSettings || result.HadTemp)
                summary += "\n\nsettings.ini and temp were deliberately ignored, because they belong to the other install.";
            if (result.IsLinked)
                summary += "\n\nThe source was linked to another folder. The imported profile now holds " +
                           "a private copy of the real files, so editing or playing it will not change the source.";
            if (!string.IsNullOrEmpty(result.SameAsProfile))
                summary += "\n\nIt contains the same data as \"" + result.SameAsProfile + "\". Equal size is expected; " +
                           "the two profiles are independent copies.";
            if (result.DestinationLinks > 0)
                summary += "\n\nWarning: " + result.DestinationLinks + " link(s) were found inside the imported profile. " +
                           "It may still share data with another folder; use \"Make private\" to copy it.";
            else
                summary += "\n\nThe imported profile is private (no junctions inside it).";
            MessageBox.Show(this, summary, "Import save", MessageBoxButtons.OK,
                result.Bytes == 0 || result.EmptySaves ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

            if (MessageBox.Show(this, "Make \"" + name + "\" the active profile now?",
                    "Import save", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                TryActivate(name);
        }

        private static string SuggestImportName(string titleFolder)
        {
            try
            {
                DirectoryInfo ti = new DirectoryInfo(titleFolder);
                string name = ti.Parent != null ? ti.Parent.Name : "";
                if (name.Equals("data", StringComparison.OrdinalIgnoreCase) &&
                    ti.Parent != null && ti.Parent.Parent != null)
                    name = ti.Parent.Parent.Name;
                if (string.IsNullOrEmpty(name) ||
                    name.Equals(ti.Name, StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("data", StringComparison.OrdinalIgnoreCase))
                    name = "Imported " + DateTime.Now.ToString("yyyy-MM-dd HHmm");
                return name;
            }
            catch { return "Imported save"; }
        }

        private void DuplicateProfile(object sender, EventArgs e)
        {
            ProfileInfo pi = SelectedProfile();
            if (pi == null) { MessageBox.Show(this, "Select a profile first.", "Duplicate", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before duplicating the active save.", "Duplicate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string name = AskName("Duplicate profile", "Name for the copy of \"" + pi.Name + "\":",
                manager.UniqueName("Copy of " + pi.Name));
            if (name == null) return;

            SetStatus("Duplicating \"" + pi.Name + "\"...", Theme.Cyan, true);
            Exception error;
            long bytes = ProgressDialog.Run<long>(this, "Duplicating profile",
                delegate(Action<string> report) { return manager.DuplicateProfile(pi.Name, name, report); },
                out error);
            if (error != null)
            {
                SetStatus("Duplicate failed: " + error.Message, Theme.Red, false);
                ShowError("Duplicate failed", error);
                return;
            }

            RefreshProfiles(name);
            SetStatus("Duplicated \"" + pi.Name + "\" as \"" + name + "\" (" + FileUtil.FormatBytes(bytes) + ").",
                Theme.Green, false);
        }

        private void MakeProfilePrivate(object sender, EventArgs e)
        {
            ProfileInfo pi = SelectedProfile();
            if (pi == null)
            {
                MessageBox.Show(this, "Select a profile first.", "Make private",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!pi.IsLinked)
            {
                MessageBox.Show(this,
                    "\"" + pi.Name + "\" already contains a private copy of its save files.",
                    "Make private", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before changing profile links.",
                    "Make private", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (ProcessUtil.OtherProfileToolRunning())
            {
                if (MessageBox.Show(this,
                        "Another profile tool is running and may be using the linked folder.\n\n" +
                        "Making a private copy only reads the original, but close that tool first to be safe. Continue?",
                        "Another tool is running", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }

            string target = string.IsNullOrEmpty(pi.LinkedTarget) ? "(unknown link target)" : pi.LinkedTarget;
            if (MessageBox.Show(this,
                    "\"" + pi.Name + "\" is a link, not a private copy.\n\nIt resolves to:\n" + target +
                    "\n\nThe game and the other profile tool write to the same files. If you edit or play this " +
                    "profile, the linked folder changes too.\n\n" +
                    "Make a private copy now? The real files are copied into this profile, the link is replaced, " +
                    "and the original folder is left untouched.",
                    "Make profile private", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            SetStatus("Making \"" + pi.Name + "\" private...", Theme.Cyan, true);
            Exception error;
            DetachResult result = ProgressDialog.Run<DetachResult>(this, "Making profile private",
                delegate(Action<string> report) { return manager.DetachProfile(pi.Name, report); },
                out error);
            if (error != null)
            {
                SetStatus("Make private failed: " + error.Message, Theme.Red, false);
                ShowError("Make private failed", error);
                RefreshProfiles(pi.Name);
                return;
            }

            RefreshProfiles(pi.Name);
            SetStatus(result.Changed
                    ? "\"" + pi.Name + "\" now uses a private copy (" + FileUtil.FormatBytes(result.Bytes) + ")."
                    : "\"" + pi.Name + "\" was already private.",
                Theme.Green, false);
        }

        private void RenameProfile(object sender, EventArgs e)
        {
            ProfileInfo pi = SelectedProfile();
            if (pi == null) { MessageBox.Show(this, "Select a profile first.", "Rename", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

            string name = AskName("Rename profile", "New name for \"" + pi.Name + "\":", pi.Name);
            if (name == null || string.Equals(name, pi.Name, StringComparison.OrdinalIgnoreCase)) return;

            try
            {
                manager.RenameProfile(pi.Name, name);
                config.ActiveProfile = manager.ActiveProfile() ?? name;
                RefreshProfiles(name);
                SaveConfig();
                SetStatus("Renamed \"" + pi.Name + "\" to \"" + name + "\".", Theme.Green, false);
            }
            catch (Exception ex) { ShowError("Rename failed", ex); }
        }

        private void DeleteProfile(object sender, EventArgs e)
        {
            ProfileInfo pi = SelectedProfile();
            if (pi == null) { MessageBox.Show(this, "Select a profile first.", "Delete", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (pi.IsActive)
            {
                MessageBox.Show(this,
                    "\"" + pi.Name + "\" is the active profile.\n\nSwitch to another profile before deleting it.",
                    "Delete profile", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before deleting a profile.",
                    "Delete profile", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (ProcessUtil.OtherProfileToolRunning())
            {
                if (MessageBox.Show(this,
                        "Another profile tool is running. It may be using this profile's folders.\n\nClose it first. Delete anyway?",
                        "Another tool is running", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }

            if (MessageBox.Show(this,
                    "Permanently delete \"" + pi.Name + "\"?\n\nIts saves and storage folders are removed from disk.\nThis cannot be undone.",
                    "Delete profile", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            string backupNote;
            if (!EnsureAutoBackup(pi.Name, "before delete", "deleting the profile", false, out backupNote))
                return;

            SetStatus("Deleting \"" + pi.Name + "\"...", Theme.Red, true);
            Exception error;
            ProgressDialog.Run<bool>(this, "Deleting profile",
                delegate(Action<string> report)
                {
                    report("Removing " + pi.Name);
                    manager.DeleteProfile(pi.Name);
                    return true;
                }, out error);

            if (error != null)
            {
                SetStatus("Delete failed: " + error.Message, Theme.Red, false);
                ShowError("Delete failed", error);
                RefreshProfiles(null);
                return;
            }

            RefreshProfiles(null);
            SetStatus("Permanently deleted \"" + pi.Name + "\".", Theme.Green, false);
        }

        private void CleanDeleted(object sender, EventArgs e)
        {
            List<string> retired = manager.RetiredProfiles();
            if (retired.Count == 0)
            {
                MessageBox.Show(this, "There are no hidden deleted backups.", "Clean deleted",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before cleaning deleted backups.",
                    "Clean deleted", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (ProcessUtil.OtherProfileToolRunning())
            {
                if (MessageBox.Show(this,
                        "Another profile tool is running. Close it first.\n\nContinue anyway?",
                        "Another tool is running", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }

            if (MessageBox.Show(this,
                    "Permanently delete " + retired.Count + " hidden deleted profile backup" + (retired.Count == 1 ? "" : "s") + "?\n\nThey are removed from disk. This cannot be undone.",
                    "Clean deleted", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            SetStatus("Deleting hidden backups...", Theme.Amber, true);
            Exception error;
            int removed = ProgressDialog.Run<int>(this, "Cleaning deleted backups",
                delegate(Action<string> report)
                {
                    report("Removing hidden deleted backups...");
                    return manager.PurgeRetired();
                }, out error);

            if (error != null)
            {
                SetStatus("Clean failed: " + error.Message, Theme.Red, false);
                ShowError("Clean deleted", error);
                RefreshProfiles(null);
                return;
            }

            RefreshProfiles(null);
            SetStatus("Permanently deleted " + removed + " hidden backup" + (removed == 1 ? "" : "s") + ".",
                Theme.Green, false);
        }

        private void SetActiveProfile(object sender, EventArgs e)
        {
            ProfileInfo pi = SelectedProfile();
            if (pi == null) { MessageBox.Show(this, "Select a profile first.", "Use profile", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            TryActivate(pi.Name);
        }

        private bool TryActivate(string name)
        {
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before switching profiles.", "Use profile", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            if (ProcessUtil.OtherProfileToolRunning())
            {
                if (MessageBox.Show(this,
                        "Another profile tool appears to be running. It may change the data folder at the same time.\n\nContinue anyway?",
                        "Another tool is running", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return false;
            }

            ProfileInfo target = manager.GetProfile(name);
            if (target != null && target.IsShared)
            {
                MessageBox.Show(this,
                    "\"" + name + "\" shares its saves/storage with \"" + target.SharedWith + "\".\n\n" +
                    "They are the same data, not separate profiles: playing either one overwrites " +
                    "the other's progression.\n\n" +
                    "Use \"Make private\" on \"" + name + "\" first to copy the files into its own " +
                    "folder. Switching is blocked until it is independent.",
                    "Shared profile", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (target != null && target.IsLinked)
            {
                string linkTarget = string.IsNullOrEmpty(target.LinkedTarget)
                    ? "(an external folder)"
                    : target.LinkedTarget;
                if (MessageBox.Show(this,
                        "\"" + name + "\" is a link, not a private copy.\n\nThis profile's save files live in:\n" +
                        linkTarget + "\n\nPlaying or editing it writes into that shared folder, so any other " +
                        "profile that uses the same link changes too.\n\n" +
                        "Use \"Make private\" to copy the files into this profile and stop sharing.\n\nSwitch to it anyway?",
                        "Linked profile", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return false;
            }

            try
            {
                string current = manager.ActiveProfile();
                if (!string.IsNullOrEmpty(current) &&
                    !string.Equals(current, name, StringComparison.OrdinalIgnoreCase))
                {
                    string note;
                    if (!EnsureAutoBackup(current, "before switch", "switching profiles", false, out note))
                        return false;
                }

                manager.SetActive(name);
            }
            catch (Exception ex)
            {
                ShowError("Could not switch profile", ex);
                RefreshProfiles(null);
                return false;
            }

            config.ActiveProfile = name;
            SaveConfig();
            RefreshProfiles(name);
            ProfileInfo linked = manager.GetProfile(name);
            if (linked != null && !linked.SaveReady)
            {
                SetStatus("Active profile: " + name + "  -  " + ProfileStateLine(linked) +
                    ". The game will warn before starting a new save.", Theme.Amber, false);
            }
            else
            {
                SetStatus("Active profile: " + name, Theme.Green, false);
            }
            return true;
        }

        private void OpenBackups(object sender, EventArgs e)
        {
            // Open backups for what the user just selected, not whatever happens to
            // be active - the dialog's subtitle names the profile either way.
            string name = null;
            ProfileInfo selected = SelectedProfile();
            if (selected != null) name = selected.Name;
            if (string.IsNullOrEmpty(name)) name = manager.ActiveProfile();
            if (string.IsNullOrEmpty(name))
            {
                List<string> backupProfiles = manager.ListBackupProfiles();
                if (backupProfiles.Count > 0) name = backupProfiles[0];
            }
            if (string.IsNullOrEmpty(name))
            {
                MessageBox.Show(this,
                    "There are no profiles and no backups yet.\n\nImport a save or create a profile first.",
                    "Save backups", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (BackupsDialog dialog = new BackupsDialog(this, manager, config, name, delegate
            {
                RefreshProfiles(name);
                RefreshLiveState();
            }))
            {
                dialog.ShowDialog(this);
            }
            RefreshProfiles(name);
            RefreshLiveState();
        }

        /// <summary>
        /// Brings every profile's isolated snapshot up to date. Profiles whose saves did not
        /// change are skipped by the fingerprint check, so this is safe to run on startup, while
        /// idle and after a game session. It never runs while the game is writing saves.
        /// </summary>
        private string SyncAllBackups(string kind, bool quiet)
        {
            return SyncAllBackups(kind, quiet, false);
        }

        private string SyncAllBackups(string kind, bool quiet, bool afterExit)
        {
            if (!config.BackupsEnabled) return "";
            if (!afterExit)
            {
                try { if (ProcessUtil.GameIsRunning()) return ""; }
                catch { return ""; }
            }

            List<ProfileInfo> profiles;
            try { profiles = manager.ListProfiles(); }
            catch { return ""; }

            int made = 0;
            long bytes = 0;
            string error = "";
            foreach (ProfileInfo pi in profiles)
            {
                if (pi == null) continue;
                // No name-based skip: an activated "_..." backup profile gets synced too.
                // The fingerprint inside AutoBackup already prevents duplicate snapshots.
                try
                {
                    BackupAttempt attempt = manager.AutoBackup(pi.Name, kind, null, afterExit);
                    if (attempt.Backup != null)
                    {
                        made++;
                        bytes += attempt.Backup.Bytes;
                    }
                }
                catch (Exception ex) { error = ex.Message; }
            }

            if (made > 0)
            {
                string note = "Backed up " + made + (made == 1 ? " profile" : " profiles") +
                    " (" + FileUtil.FormatBytes(bytes) + ").";
                SetStatus(note, Theme.Green, false);
                return "  " + note;
            }
            if (!quiet && error.Length > 0)
                SetStatus("Backup sync failed: " + error, Theme.Amber, false);
            return "";
        }

        /// <summary>
        /// Snapshot of the profile's current saves before a destructive action. A failure stops
        /// the action unless the user explicitly chooses to continue; after a game exit it is
        /// only reported in the status line.
        /// </summary>
        private bool EnsureAutoBackup(string name, string kind, string action, bool quiet, out string note)
        {
            note = "";
            if (string.IsNullOrEmpty(name) || !config.BackupsEnabled) return true;
            try
            {
                BackupAttempt attempt = manager.AutoBackup(name, kind, null, quiet);
                if (attempt.Backup != null)
                    note = "  Backed up saves (" + attempt.Backup.SizeText + ").";
                return true;
            }
            catch (Exception ex)
            {
                if (quiet)
                {
                    note = "  Backup skipped: " + ex.Message;
                    return true;
                }
                return MessageBox.Show(this,
                    "The current saves of \"" + name + "\" could not be backed up before " + action + ".\n\n" +
                    ex.Message + "\n\nContinue anyway?",
                    "Save backup failed", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            }
        }

        private void OpenActiveFolder(object sender, EventArgs e)
        {
            string target = manager.DataDir;
            if (!Directory.Exists(target)) target = manager.ProfilesDir;
            try
            {
                if (!Directory.Exists(target))
                {
                    MessageBox.Show(this, "There is no save folder yet.", "Open save folder", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Process.Start("explorer.exe", "\"" + target + "\"");
            }
            catch (Exception ex) { ShowError("Open save folder", ex); }
        }

        private void LaunchGame(object sender, EventArgs e)
        {
            if (launching) return;
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "The game is already running.", "Launch game", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!manager.IsReady)
            {
                MessageBox.Show(this, "Choose the runner folder first.", "Launch game", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string active = manager.ActiveProfile();
            ProfileInfo selectedPi = SelectedProfile();
            if (!string.IsNullOrEmpty(active) && selectedPi != null &&
                !string.Equals(selectedPi.Name, active, StringComparison.OrdinalIgnoreCase))
            {
                if (MessageBox.Show(this,
                        "The selected profile is \"" + selectedPi.Name + "\", but the active profile is \"" +
                        active + "\".\n\nLaunch uses the active profile. Switch to \"" + selectedPi.Name +
                        "\" first? (Press Use selected profile, then Launch.)\n\nLaunch \"" + active + "\" anyway?",
                        "Launch game", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }
            if (string.IsNullOrEmpty(active))
            {
                ProfileInfo pi = SelectedProfile();
                if (pi == null)
                {
                    MessageBox.Show(this, "Create or import a profile first.", "Launch game", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (!TryActivate(pi.Name)) return;
                active = pi.Name;
            }

            ProfileInfo activePi = manager.GetProfile(active);
            if (!ConfirmLaunchable(activePi)) { RefreshProfiles(active); return; }

            SaveConfig();
            try
            {
                LaunchResult lr = manager.Launch();
                gameProcess = lr.Process;
                gameProcess.EnableRaisingEvents = true;
                gameProcess.SynchronizingObject = this;
                gameProcess.Exited += GameExited;
                launching = true;
                RefreshLiveState();
                SetStatus("Game running with profile \"" + active + "\". Log: " + lr.StdOutLog, Theme.Green, false);
            }
            catch (Exception ex)
            {
                ShowError("Could not launch the game", ex);
            }
        }

        /// <summary>
        /// Refuses to launch when the linked profile has no usable save. This is the last
        /// line of defence: otherwise the game silently starts a new save and the user
        /// thinks the profile swap failed.
        /// </summary>
        private bool ConfirmLaunchable(ProfileInfo pi)
        {
            if (pi == null)
            {
                MessageBox.Show(this,
                    "The active profile folder could not be read. Refresh the list and choose a profile again.",
                    "Launch game", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (!pi.HasTitle)
            {
                MessageBox.Show(this,
                    "\"" + pi.Name + "\" has no " + manager.TitleId + " save folder.\n\n" +
                    "Import the save folder, or fix the profile layout, before launching.",
                    "Launch game", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (pi.SavesBroken)
            {
                MessageBox.Show(this,
                    "\"" + pi.Name + "\" has a broken \"saves\" link.\n\n" +
                    "The link points at a folder that no longer exists, so the game would not see the save.\n" +
                    "Repair the link or import the save folder again.",
                    "Launch game", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (!pi.HasSaves)
            {
                if (MessageBox.Show(this,
                        "\"" + pi.Name + "\" has no \"saves\" folder.\n\n" +
                        "If you launch now, the game will start a brand-new save in this profile.\n\nLaunch anyway?",
                        "No save files", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return false;
            }
            else if (!pi.SavesHaveFiles)
            {
                if (MessageBox.Show(this,
                        "\"" + pi.Name + "\" has an EMPTY \"saves\" folder (0 files).\n\n" +
                        "If you launch now, the game will start a brand-new save in this profile.\n" +
                        "This usually means a folder was copied without its save files.\n\nLaunch anyway?",
                        "No save files", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return false;
            }
            if (pi.StorageBroken)
            {
                if (MessageBox.Show(this,
                        "\"" + pi.Name + "\" has a broken \"storage\" link.\n\n" +
                        "The game may recreate storage data. Continue?",
                        "Storage link broken", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return false;
            }
            if (pi.IsShared)
            {
                if (MessageBox.Show(this,
                        "\"" + pi.Name + "\" shares its saves/storage with \"" + pi.SharedWith + "\".\n\n" +
                        "They are the same data, not separate profiles. Playing now writes into the " +
                        "shared folder and changes \"" + pi.SharedWith + "\" too.\n\n" +
                        "Use \"Make private\" first for an independent save.\n\nLaunch anyway?",
                        "Shared profile", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return false;
            }
            else if (pi.IsLinked)
            {
                string linkTarget = string.IsNullOrEmpty(pi.LinkedTarget)
                    ? "(an external folder)"
                    : pi.LinkedTarget;
                if (MessageBox.Show(this,
                        "\"" + pi.Name + "\" is a linked profile, not a private copy.\n\nIts save files live in:\n" +
                        linkTarget + "\n\nWhen you play, the game writes into that shared folder. Any profile " +
                        "or other profile tool that uses the same link will see the changes.\n\n" +
                        "Use \"Make private\" first if you want an independent save.\n\nLaunch anyway?",
                        "Linked profile", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return false;
            }
            return true;
        }

        private void GameExited(object sender, EventArgs e)
        {
            launching = false;
            int code = -1;
            try
            {
                if (gameProcess != null)
                {
                    code = gameProcess.ExitCode;
                    gameProcess.Dispose();
                }
            }
            catch { }
            gameProcess = null;
            RefreshLiveState();

            string note = SyncAllBackups("after game", true, true);
            SetStatus("Game closed (exit code " + code + ")." + note, Theme.Cyan, false);
            RefreshProfiles(config.ActiveProfile);
        }

        private void ListDoubleClick(object sender, EventArgs e)
        {
            ProfileInfo pi = SelectedProfile();
            if (pi != null) TryActivate(pi.Name);
        }

        private void FormClosingHandler(object sender, FormClosingEventArgs e)
        {
            SaveConfig();

            bool running = false;
            try { running = launching || (gameProcess != null && !gameProcess.HasExited); }
            catch { running = launching; }
            if (!running)
            {
                SyncAllBackups("before close", true);
                if (liveTimer != null) liveTimer.Stop();
                return;
            }

            if (MessageBox.Show(this,
                    "The game is still running. It will keep running if you close this window.\n\nClose SaveDeck anyway?",
                    "Game is running", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            if (liveTimer != null) liveTimer.Stop();
        }
    }
}
