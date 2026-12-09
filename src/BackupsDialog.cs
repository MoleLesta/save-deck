// SaveDeck - isolated save backup browser (manual backup, restore, retention).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SaveDeck
{
    public sealed class BackupsDialog : Form
    {
        private readonly Manager manager;
        private readonly AppConfig config;
        private readonly Action afterChange;
        private string profileName;

        private BackupListView list;
        private Label subtitleLabel;
        private Label statusLabel;
        private Label pathLabel;
        private Label countLabel;
        private SelectControl profileSelect;
        private ToggleSwitch autoToggle;
        private ModernButton backupButton;
        private ModernButton restoreButton;
        private ModernButton deleteButton;
        private Label cloudStatusLabel;
        private ModernButton cloudSignButton;
        private ModernButton cloudUploadButton;
        private Label detailTitle;
        private Label detailInfo;
        private ToolTip tips;
        private bool loading;

        public BackupsDialog(IWin32Window owner, Manager manager, AppConfig config,
            string profileName, Action afterChange)
        {
            this.manager = manager;
            this.config = config;
            this.profileName = profileName;
            this.afterChange = afterChange;

            Text = "Save backups";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            KeyPreview = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            ClientSize = new Size(860, 610);
            DoubleBuffered = true;

            BuildUi();
            LoadProfileChoices();
            SyncOptions();
            RefreshCloudUi();
            RefreshList();
            RefreshButtons();
        }

        private void BuildUi()
        {
            Label title = new Label();
            title.Text = "Save backups";
            title.Font = Theme.H1;
            title.ForeColor = Theme.Text;
            title.BackColor = Color.Transparent;
            title.SetBounds(24, 16, 420, 34);
            Controls.Add(title);

            subtitleLabel = new Label();
            subtitleLabel.Font = Theme.Small;
            subtitleLabel.ForeColor = Theme.Muted;
            subtitleLabel.BackColor = Color.Transparent;
            subtitleLabel.AutoEllipsis = true;
            subtitleLabel.SetBounds(24, 52, 470, 20);
            Controls.Add(subtitleLabel);

            Label profileLabel = new Label();
            profileLabel.Text = "SHOWING BACKUPS FOR";
            profileLabel.Font = Theme.SmallBold;
            profileLabel.ForeColor = Theme.Faint;
            profileLabel.BackColor = Color.Transparent;
            profileLabel.SetBounds(580, 46, 256, 16);
            Controls.Add(profileLabel);

            profileSelect = new SelectControl();
            profileSelect.Accent = Theme.Cyan;
            profileSelect.SetBounds(580, 64, 256, 32);
            profileSelect.SelectionChanged += delegate { SwitchProfile(); };
            Controls.Add(profileSelect);

            pathLabel = new Label();
            pathLabel.Text = manager.BackupRoot;
            pathLabel.Font = Theme.Small;
            pathLabel.ForeColor = Theme.Faint;
            pathLabel.BackColor = Color.Transparent;
            pathLabel.AutoEllipsis = true;
            pathLabel.SetBounds(24, 100, ClientSize.Width - 48, 18);
            Controls.Add(pathLabel);

            autoToggle = new ToggleSwitch();
            autoToggle.Text = "Back up automatically";
            autoToggle.Accent = Theme.Green;
            autoToggle.SetBounds(24, 128, 230, 28);
            autoToggle.CheckedChanged += delegate { SaveOptions(); };
            Controls.Add(autoToggle);

            Label cloudLabel = new Label();
            cloudLabel.Text = "GOOGLE DRIVE";
            cloudLabel.Font = Theme.SmallBold;
            cloudLabel.ForeColor = Theme.Faint;
            cloudLabel.BackColor = Color.Transparent;
            cloudLabel.SetBounds(264, 134, 96, 16);
            Controls.Add(cloudLabel);

            cloudSignButton = MakeButton("", ButtonKind.Secondary, Theme.Cyan, 364, 124, 52);
            cloudSignButton.ShowGoogleIcon = true;
            cloudSignButton.AccessibleName = "Sign in to Google";
            cloudUploadButton = MakeButton("Upload backups", ButtonKind.Ghost, Theme.Muted, 424, 124, 160);
            cloudSignButton.Click += delegate { CloudSignInOut(); };
            cloudUploadButton.Click += delegate { CloudUploadAll(); };

            cloudStatusLabel = new Label();
            cloudStatusLabel.Font = Theme.Small;
            cloudStatusLabel.ForeColor = Theme.Faint;
            cloudStatusLabel.BackColor = Color.Transparent;
            cloudStatusLabel.AutoEllipsis = true;
            cloudStatusLabel.SetBounds(24, 164, ClientSize.Width - 48, 18);
            Controls.Add(cloudStatusLabel);

            countLabel = new Label();
            countLabel.Text = "0 backups";
            countLabel.Font = Theme.Small;
            countLabel.ForeColor = Theme.Muted;
            countLabel.BackColor = Color.Transparent;
            countLabel.TextAlign = ContentAlignment.MiddleRight;
            countLabel.SetBounds(ClientSize.Width - 24 - 210, 132, 210, 20);
            Controls.Add(countLabel);

            list = new BackupListView();
            list.SetBounds(24, 192, 470, 318);
            list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            list.Columns.Add("When", 190);
            list.Columns.Add("Size", 100);
            list.Columns.Add("Files", 80);
            list.Columns.Add("Folder", 240);
            list.Resize += delegate
            {
                int fixedWidth = 190 + 100 + 80;
                int last = list.ClientSize.Width - fixedWidth - 4;
                if (last > 120) list.Columns[3].Width = last;
            };
            list.SelectedIndexChanged += delegate { RefreshButtons(); };
            list.DoubleClick += delegate { RestoreSelected(); };
            Controls.Add(list);

            backupButton = MakeButton("Back up now", ButtonKind.Primary, Theme.Cyan, 24, 522, 150);
            restoreButton = MakeButton("Restore", ButtonKind.Success, Theme.Green, 182, 522, 120);
            deleteButton = MakeButton("Delete backup", ButtonKind.Danger, Theme.Red, 182, 522, 140);
            ModernButton openButton = MakeButton("Open folder", ButtonKind.Ghost, Theme.Muted, 330, 522, 118);
            restoreButton.SetBounds(522, 430, 298, 44);
            restoreButton.Text = "Restore this backup";

            Panel divider = new Panel();
            divider.BackColor = Theme.BorderSoft;
            divider.SetBounds(506, 192, 1, 318);
            Controls.Add(divider);

            detailTitle = new Label();
            detailTitle.Text = "No backup selected";
            detailTitle.Font = Theme.H2;
            detailTitle.ForeColor = Theme.Text;
            detailTitle.BackColor = Color.Transparent;
            detailTitle.AutoEllipsis = true;
            detailTitle.SetBounds(522, 208, 298, 26);
            Controls.Add(detailTitle);

            detailInfo = new Label();
            detailInfo.Text = "Select a backup to see its details here.";
            detailInfo.Font = Theme.Small;
            detailInfo.ForeColor = Theme.Muted;
            detailInfo.BackColor = Color.Transparent;
            detailInfo.SetBounds(522, 244, 298, 170);
            Controls.Add(detailInfo);

            tips = new ToolTip();
            tips.InitialDelay = 1200;
            tips.AutomaticDelay = 1200;
            tips.ReshowDelay = 300;
            tips.SetToolTip(cloudSignButton, "Connect Google Drive (click again to disconnect)");
            tips.SetToolTip(cloudUploadButton, "Upload all backups to Google Drive. Drive keeps only the newest 3 snapshots per profile.");
            tips.SetToolTip(backupButton, "Back up this profile now");
            tips.SetToolTip(restoreButton, "Restore the selected backup");
            tips.SetToolTip(deleteButton, "Permanently delete the selected backup");
            tips.SetToolTip(openButton, "Open the backups folder");
            ModernButton closeButton = MakeButton("Close", ButtonKind.Ghost, Theme.Muted,
                ClientSize.Width - 24 - 100, 522, 100);

            backupButton.Click += delegate { BackupNow(); };
            restoreButton.Click += delegate { RestoreSelected(); };
            deleteButton.Click += delegate { DeleteSelected(); };
            openButton.Click += delegate { OpenFolder(); };
            closeButton.Click += delegate { Close(); };

            statusLabel = new Label();
            statusLabel.Text = "Backups are made automatically. You can also press Back up now.";
            statusLabel.Font = Theme.Small;
            statusLabel.ForeColor = Theme.Faint;
            statusLabel.BackColor = Color.Transparent;
            statusLabel.AutoEllipsis = true;
            statusLabel.SetBounds(24, 570, ClientSize.Width - 48, 18);
            statusLabel.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            Controls.Add(statusLabel);

            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(); }
            };
        }

        private ModernButton MakeButton(string text, ButtonKind kind, Color accent, int x, int y, int w)
        {
            ModernButton b = new ModernButton();
            b.Text = text;
            b.Kind = kind;
            b.Accent = accent;
            b.Font = Theme.SmallBold;
            b.SetBounds(x, y, w, 40);
            b.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            Controls.Add(b);
            return b;
        }

        /// <summary>
        /// Profile choices are the profiles that actually have backups (plus, when the
        /// dialog is opened for a live profile, that profile so a first backup can be
        /// made). A deleted profile can still be selected and restored from its backups.
        /// </summary>
        private void LoadProfileChoices()
        {
            RebuildProfileChoices(true);
        }

        private void RebuildProfileChoices(bool includeCurrent)
        {
            List<string> names = SaveBackups.Profiles(manager.BackupRoot);
            if (includeCurrent && !string.IsNullOrEmpty(profileName) &&
                !names.Exists(delegate(string n)
                {
                    return string.Equals(n, profileName, StringComparison.OrdinalIgnoreCase);
                }))
                names.Insert(0, profileName);

            List<string> unique = new List<string>();
            foreach (string n in names)
            {
                bool seen = false;
                foreach (string u in unique)
                    if (string.Equals(u, n, StringComparison.OrdinalIgnoreCase)) { seen = true; break; }
                if (!seen) unique.Add(n);
            }

            loading = true;
            profileSelect.Items = unique.ToArray();
            int index = 0;
            if (!string.IsNullOrEmpty(profileName))
            {
                for (int i = 0; i < unique.Count; i++)
                    if (string.Equals(unique[i], profileName, StringComparison.OrdinalIgnoreCase)) { index = i; break; }
            }
            if (string.IsNullOrEmpty(profileName) && unique.Count > 0) profileName = unique[0];
            profileSelect.SetSelectedSilent(index);
            loading = false;

            UpdateSubtitle();
        }

        private void SwitchProfile()
        {
            if (loading) return;
            string chosen = profileSelect.SelectedText;
            if (string.IsNullOrEmpty(chosen)) return;
            if (string.Equals(chosen, profileName, StringComparison.OrdinalIgnoreCase)) return;
            profileName = chosen;
            UpdateSubtitle();
            RefreshList();
            RefreshButtons();
        }

        private void UpdateSubtitle()
        {
            if (subtitleLabel == null) return;
            if (string.IsNullOrEmpty(profileName))
            {
                subtitleLabel.Text = "No profile selected.";
                subtitleLabel.ForeColor = Theme.Muted;
                return;
            }
            bool exists = manager.HasProfile(profileName);
            if (exists)
            {
                ProfileInfo pi = manager.GetProfile(profileName);
                string newest = pi != null && pi.NewestStoryTime != DateTime.MinValue
                    ? "  -  newest story save " + pi.NewestStoryText
                    : (pi != null && pi.NewestSaveTime != DateTime.MinValue
                        ? "  -  newest save " + pi.NewestSaveText
                        : "");
                subtitleLabel.Text = "Profile \"" + profileName + "\"" + newest +
                    "  -  copies stay outside the Runner folder.";
                subtitleLabel.ForeColor = Theme.Muted;
            }
            else
            {
                subtitleLabel.Text = "Profile \"" + profileName +
                    "\" was deleted  -  restoring a snapshot recreates it.";
                subtitleLabel.ForeColor = Theme.Amber;
            }
        }

        private void SyncOptions()
        {
            loading = true;
            autoToggle.SetCheckedSilent(config.BackupsEnabled);
            loading = false;
        }

        private void SaveOptions()
        {
            if (loading) return;
            config.BackupsEnabled = autoToggle.Checked;
            config.Save(AppPaths.ConfigFile);
            RefreshList();

            SetStatus(config.BackupsEnabled
                ? "Automatic backups are on."
                : "Automatic backups are off. Press Back up now to make one.",
                config.BackupsEnabled ? Theme.Green : Theme.Amber);
        }

        private void RefreshCloudUi()
        {
            bool signed = CloudSync.IsSignedIn(config);
            bool folderMode = !string.IsNullOrEmpty(config.CloudDrivePath);
            bool connected = signed || folderMode;
            // The Google button is icon-only in both states; the status line below it
            // says whether we are connected, and clicking while connected disconnects.
            if (cloudStatusLabel != null)
            {
                cloudStatusLabel.Text = folderMode && !signed
                    ? "Google Drive folder connected - new backups sync through the Google Drive app."
                    : signed
                        ? "Google Drive: " + (string.IsNullOrEmpty(config.CloudEmail) ? "signed in" : config.CloudEmail) +
                          " - new backups upload automatically."
                        : "Google Drive: not connected. Local backups still work as before.";
                cloudStatusLabel.ForeColor = connected ? Theme.Muted : Theme.Faint;
            }
            if (cloudUploadButton != null) cloudUploadButton.Enabled = connected;
            if (tips != null && cloudSignButton != null)
                tips.SetToolTip(cloudSignButton, connected
                    ? "Google Drive connected - click to disconnect"
                    : "Connect Google Drive - sign in with one click");
        }

        private void CloudSignInOut()
        {
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before changing cloud sign-in.", "Save backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (CloudSync.IsSignedIn(config) || !string.IsNullOrEmpty(config.CloudDrivePath))
            {
                config.CloudEnabled = false;
                config.CloudRefreshToken = "";
                config.CloudEmail = "";
                config.CloudFolderId = "";
                config.CloudDrivePath = "";
                config.Save(AppPaths.ConfigFile);
                RefreshCloudUi();
                RefreshButtons();
                SetStatus("Disconnected from Google Drive. Local backups are unchanged.", Theme.Cyan);
                return;
            }

            // Easiest path first: Google Drive for desktop, already signed in by Google.
            string driveFolder = CloudSync.FindGoogleDriveFolder();
            if (driveFolder != null)
            {
                config.CloudDrivePath = driveFolder;
                config.CloudEnabled = true;
                config.Save(AppPaths.ConfigFile);
                RefreshCloudUi();
                RefreshButtons();
                SetStatus("Connected to your Google Drive folder. Uploading existing backups...", Theme.Green);
                CloudUploadAll();
                return;
            }

            // No Drive folder yet. With an OAuth client available this is the straight
            // browser sign-in below; otherwise open Google's sign-in page and watch for
            // the Drive folder to appear, then connect automatically.
            if (CloudSync.HasOAuthClient(config))
            {
                SetStatus("Waiting for Google sign-in in your browser...", Theme.Cyan);
                Exception oauthError;
                string email = ProgressDialog.Run<string>(this, "Signing in to Google Drive",
                    delegate(Action<string> report) { return CloudSync.SignIn(config, report); }, out oauthError);
                if (oauthError != null)
                {
                    SetStatus("Google sign-in failed: " + oauthError.Message, Theme.Red);
                    ShowError("Google sign-in failed", oauthError);
                    RefreshCloudUi();
                    return;
                }
                RefreshCloudUi();
                RefreshButtons();
                SetStatus("Signed in to Google Drive" + (string.IsNullOrEmpty(email) ? "" : " as " + email) +
                          ". Uploading existing backups...", Theme.Green);
                CloudUploadAll();
                return;
            }

            try { Process.Start("https://accounts.google.com/signin/v2/identifier"); } catch { }
            SetStatus("Waiting for Google Drive - sign in in your browser, then this connects automatically.", Theme.Cyan);
            WatchForDriveFolder();
        }

        private volatile bool cloudWatching;

        private void WatchForDriveFolder()
        {
            if (cloudWatching) return;
            cloudWatching = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    for (int i = 0; i < 90 && !IsDisposed; i++)
                    {
                        string driveFolder = CloudSync.FindGoogleDriveFolder();
                        if (driveFolder != null)
                        {
                            string found = driveFolder;
                            BeginInvoke(new MethodInvoker(delegate
                            {
                                try
                                {
                                    if (CloudSync.IsSignedIn(config) || !string.IsNullOrEmpty(config.CloudDrivePath)) return;
                                    config.CloudDrivePath = found;
                                    config.CloudEnabled = true;
                                    config.Save(AppPaths.ConfigFile);
                                    RefreshCloudUi();
                                    RefreshButtons();
                                    SetStatus("Connected to your Google Drive folder. Uploading existing backups...", Theme.Green);
                                    CloudUploadAll();
                                }
                                catch { }
                            }));
                            return;
                        }
                        Thread.Sleep(4000);
                    }
                }
                catch { }
                finally { cloudWatching = false; }
            });
        }

        private void CloudUploadAll()
        {
            bool folderMode = !string.IsNullOrEmpty(config.CloudDrivePath) && !CloudSync.IsSignedIn(config);
            if (!folderMode && !CloudSync.IsSignedIn(config)) return;
            SetStatus("Uploading backups to Google Drive...", Theme.Cyan);
            Exception error;
            int uploaded = ProgressDialog.Run<int>(this, "Uploading backups",
                delegate(Action<string> report)
                {
                    return folderMode
                        ? CloudSync.UploadAllLocal(config, manager.BackupRoot, report)
                        : CloudSync.UploadAll(config, manager.BackupRoot, report);
                }, out error);
            if (error != null)
            {
                SetStatus("Upload failed: " + error.Message, Theme.Red);
                ShowError("Upload failed", error);
                return;
            }
            config.Save(AppPaths.ConfigFile);
            RefreshCloudUi();
            SetStatus(uploaded == 0 ? "All backups are already uploaded."
                                     : "Uploaded " + uploaded + " file(s) to Google Drive.", Theme.Green);
        }

        private void RefreshList()
        {
            string keepName = null;
            BackupInfo selected = SelectedBackup();
            if (selected != null) keepName = selected.Dir;

            List<BackupInfo> items = string.IsNullOrEmpty(profileName)
                ? new List<BackupInfo>()
                : manager.ListBackups(profileName);
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (BackupInfo b in items)
                {
                    ListViewItem item = new ListViewItem(b.CreatedText);
                    item.SubItems.Add(b.SizeText);
                    item.SubItems.Add(b.Files.ToString());
                    item.SubItems.Add(Path.GetFileName(b.Dir));
                    item.Tag = b;
                    list.Items.Add(item);
                }
            }
            finally
            {
                list.EndUpdate();
            }

            countLabel.Text = items.Count + (items.Count == 1 ? " backup" : " backups");
            pathLabel.Text = manager.BackupRoot + (config.BackupsEnabled ? "" : "  -  automatic backups off");
            UpdateSubtitle();

            ListViewItem toSelect = null;
            if (!string.IsNullOrEmpty(keepName))
            {
                foreach (ListViewItem item in list.Items)
                {
                    BackupInfo b = item.Tag as BackupInfo;
                    if (b != null && string.Equals(b.Dir, keepName, StringComparison.OrdinalIgnoreCase))
                    {
                        toSelect = item;
                        break;
                    }
                }
            }
            if (toSelect == null && list.Items.Count > 0) toSelect = list.Items[0];
            if (toSelect != null)
            {
                toSelect.Selected = true;
                toSelect.Focused = true;
                list.EnsureVisible(toSelect.Index);
            }
            RefreshButtons();
        }

        private void UpdateDetail()
        {
            if (detailTitle == null || detailInfo == null) return;
            BackupInfo b = SelectedBackup();
            if (b == null)
            {
                detailTitle.Text = "No backup selected";
                detailInfo.Text = "Select a backup to see its details here.";
                return;
            }
            detailTitle.Text = b.CreatedText;
            string cloud = "";
            if (!string.IsNullOrEmpty(config.CloudDrivePath))
            {
                string dest = Path.Combine(config.CloudDrivePath, CloudSync.RootFolderName,
                    SaveBackups.SafeName(profileName), Path.GetFileName(b.Dir.TrimEnd('\\')));
                cloud = File.Exists(Path.Combine(dest, SaveBackups.MetaName))
                    ? "Uploaded to Google Drive"
                    : "Not uploaded yet";
            }
            detailInfo.Text = b.SizeText + "  •  " + b.Files + (b.Files == 1 ? " file" : " files") +
                              (cloud.Length > 0 ? "\r\n\r\nGoogle Drive\r\n" + cloud : "") +
                              "\r\n\r\nStored in\r\n" + manager.BackupRoot;
        }

        private void RefreshButtons()
        {
            UpdateDetail();
            bool running = false;
            try { running = ProcessUtil.GameIsRunning(); } catch { }
            bool exists = !string.IsNullOrEmpty(profileName) && manager.HasProfile(profileName);
            bool has = SelectedBackup() != null && !running;
            backupButton.Enabled = !running && exists;
            restoreButton.Enabled = has;
            deleteButton.Enabled = has;
            autoToggle.Enabled = !running;
            if (cloudSignButton != null) cloudSignButton.Enabled = !running;
            if (cloudUploadButton != null)
                cloudUploadButton.Enabled = (CloudSync.IsSignedIn(config) || !string.IsNullOrEmpty(config.CloudDrivePath)) && !running;
            if (running && statusLabel != null)
                SetStatus("Close the game before backing up or restoring saves.", Theme.Amber);
            else if (!exists && !string.IsNullOrEmpty(profileName) && statusLabel != null)
                SetStatus("\"" + profileName + "\" no longer exists. Choose a snapshot and press Restore to recreate it.",
                    Theme.Amber);
            else if (statusLabel != null && statusLabel.ForeColor == Theme.Amber &&
                     (statusLabel.Text.IndexOf("no longer exists", StringComparison.OrdinalIgnoreCase) >= 0))
                SetStatus("Backups are made automatically. You can also press Back up now.",
                    Theme.Faint);
        }

        private BackupInfo SelectedBackup()
        {
            if (list == null || list.SelectedItems.Count == 0) return null;
            return list.SelectedItems[0].Tag as BackupInfo;
        }

        private void BackupNow()
        {
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before backing up its saves.", "Save backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrEmpty(profileName) || !manager.HasProfile(profileName))
            {
                MessageBox.Show(this, "That profile no longer exists. Restore a snapshot to recreate it, " +
                    "or switch to a profile that still exists.", "Save backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SetStatus("Backing up \"" + profileName + "\"...", Theme.Cyan);
            Exception error;
            BackupInfo info = ProgressDialog.Run<BackupInfo>(this, "Backing up saves",
                delegate(Action<string> report)
                {
                    return manager.BackupProfile(profileName, "manual", report);
                }, out error);

            if (error != null)
            {
                SetStatus("Backup failed: " + error.Message, Theme.Red);
                ShowError("Backup failed", error);
                RefreshList();
                return;
            }

            RefreshList();
            if (info != null) SelectDir(info.Dir);
            SetStatus("Backed up \"" + profileName + "\" (" + (info == null ? "0 B" : info.SizeText) + ").", Theme.Green);
        }

        private void RestoreSelected()
        {
            BackupInfo backup = SelectedBackup();
            if (backup == null) return;
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before restoring a backup.", "Save backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool exists = manager.HasProfile(profileName);
            string text = "Restore this backup?\n\nProfile:\n" + profileName +
                "\n\nSnapshot:\n" + backup.Summary + "\n" + backup.Dir +
                (exists
                    ? "\n\nThe current saves are copied to a new safety snapshot first, then replaced by this backup. Your current settings.ini is not changed."
                    : "\n\nThis profile no longer exists. It will be recreated from the snapshot, including its preserved settings.ini.");
            if (MessageBox.Show(this, text, "Restore save backup",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            SetStatus("Restoring \"" + profileName + "\"...", Theme.Cyan);
            Exception error;
            RestoreResult result = ProgressDialog.Run<RestoreResult>(this, "Restoring save backup",
                delegate(Action<string> report)
                {
                    return manager.RestoreBackup(profileName, backup, report);
                }, out error);

            RefreshList();
            if (error != null)
            {
                SetStatus("Restore failed: " + error.Message, Theme.Red);
                ShowError("Restore failed", error);
                return;
            }

            bool settingsBack = result != null && result.SettingsRestored;
            SetStatus("Restored " + FileUtil.FormatBytes(result == null ? 0 : result.Bytes) +
                " from " + backup.CreatedText + (settingsBack ? " (settings.ini restored too)." : "."), Theme.Green);
            if (afterChange != null) afterChange();
            MessageBox.Show(this,
                "Restored \"" + profileName + "\" from " + backup.CreatedText + ".\n\n" +
                FileUtil.FormatBytes(result == null ? 0 : result.Bytes) + " copied. " +
                "The previous saves were kept as a new safety snapshot." +
                (settingsBack ? "\nThe profile's preserved settings.ini was restored with it." : ""),
                "Restore save backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void DeleteSelected()
        {
            BackupInfo backup = SelectedBackup();
            if (backup == null) return;
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before deleting a backup.", "Save backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this,
                    "Permanently delete this snapshot?\n\n" + backup.Summary + "\n" + backup.Dir +
                    "\n\nThis cannot be undone.",
                    "Delete save backup", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            try
            {
                manager.DeleteBackup(backup);
                bool lastForProfile = !string.IsNullOrEmpty(profileName) &&
                                      manager.ListBackups(profileName).Count == 0;
                RefreshList();
                if (lastForProfile)
                {
                    // No backups left for this profile: its entry leaves the selector too,
                    // instead of lingering as a selectable but empty profile.
                    profileName = "";
                    RebuildProfileChoices(false);
                    RefreshList();
                }
                SetStatus("Deleted a backup from " + backup.CreatedText + ".", Theme.Cyan);
            }
            catch (Exception ex)
            {
                SetStatus("Delete failed: " + ex.Message, Theme.Red);
                ShowError("Delete backup failed", ex);
            }
        }

        private void OpenFolder()
        {
            try
            {
                string dir = string.IsNullOrEmpty(profileName)
                    ? SaveBackups.SnapshotsRoot(manager.BackupRoot)
                    : SaveBackups.ProfileRoot(manager.BackupRoot, profileName);
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex) { ShowError("Open backup folder", ex); }
        }

        private void SelectDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            foreach (ListViewItem item in list.Items)
            {
                BackupInfo b = item.Tag as BackupInfo;
                if (b != null && string.Equals(b.Dir, dir, StringComparison.OrdinalIgnoreCase))
                {
                    item.Selected = true;
                    item.Focused = true;
                    list.EnsureVisible(item.Index);
                    return;
                }
            }
        }

        private void SetStatus(string text, Color tone)
        {
            statusLabel.Text = text;
            statusLabel.ForeColor = tone;
        }

        private void ShowError(string title, Exception ex)
        {
            string message = ex == null ? "Unknown error." : ex.Message;
            MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                Theme.BgTop, Theme.Bg, 90f))
                e.Graphics.FillRectangle(br, ClientRectangle);
            using (LinearGradientBrush strip = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), 4), Theme.Green, Theme.Cyan, 0f))
                e.Graphics.FillRectangle(strip, new Rectangle(0, 0, Width, 4));
            base.OnPaint(e);
        }
    }

    /// <summary>Owner-drawn table of snapshots so the dialog matches the main window.</summary>
    internal sealed class BackupListView : ListView
    {
        private int hover = -1;

        public BackupListView()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            DoubleBuffered = true;
            OwnerDraw = true;
            View = View.Details;
            FullRowSelect = true;
            HideSelection = false;
            MultiSelect = false;
            BorderStyle = BorderStyle.None;
            HeaderStyle = ColumnHeaderStyle.Nonclickable;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            ShowItemToolTips = true;

            ImageList spacer = new ImageList();
            spacer.ImageSize = new Size(1, 44);
            SmallImageList = spacer;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            ListViewItem hit = GetItemAt(e.X, e.Y);
            int index = hit == null ? -1 : hit.Index;
            if (index != hover) { hover = index; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Items.Count != 0) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int cx = Width / 2;
            int cy = Height / 2 - 16;
            TextRenderer.DrawText(g, "No backups yet", Theme.H3,
                new Rectangle(10, cy, Width - 20, 24), Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "Press Back up now, or play once and a backup is made automatically.",
                Theme.Small, new Rectangle(10, cy + 26, Width - 20, 20), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = e.Bounds;
            using (SolidBrush b = new SolidBrush(Theme.BgTop)) g.FillRectangle(b, r);
            using (Pen p = new Pen(Theme.BorderSoft)) g.DrawLine(p, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);

            string text = (e.Header.Text ?? "").ToUpperInvariant();
            TextRenderer.DrawText(g, text, Theme.SmallBold,
                new Rectangle(r.X + 12, r.Y, r.Width - 16, r.Height), Theme.Faint,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            e.DrawDefault = false;
        }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            BackupInfo b = e.Item.Tag as BackupInfo;
            Rectangle row;
            try { row = e.Item.GetBounds(ItemBoundsPortion.Entire); }
            catch { row = new Rectangle(0, e.Bounds.Y, Width, e.Bounds.Height); }

            bool selected = e.Item.Selected;
            bool isHover = e.Item.Index == hover;
            Color back = Theme.Card;
            if (e.Item.Index % 2 == 1) back = Theme.Mix(Theme.Card, Theme.CardAlt, 0.45f);
            if (isHover) back = Theme.Mix(back, Theme.SurfaceHover, 0.35f);
            if (selected) back = Theme.Mix(Theme.Card, Theme.Tint(Theme.Cyan, 255), 0.10f);

            if (e.ColumnIndex == 0 && row.X >= 0)
            {
                Rectangle card = new Rectangle(row.X + 8, row.Y + 4,
                    Math.Max(10, row.Width - 16), Math.Max(10, row.Height - 8));
                Theme.FillRound(g, new SolidBrush(back), card, 10);
                using (Pen p = new Pen(selected ? Theme.Tint(Theme.Cyan, 120) : Theme.BorderSoft))
                    Theme.DrawRound(g, p, card, 10);
                if (selected)
                {
                    using (SolidBrush brush = new SolidBrush(Theme.Tint(Theme.Cyan, 55)))
                        g.FillRectangle(brush, new Rectangle(card.X + 4, card.Y + 6, 3, card.Height - 12));
                }
            }

            Rectangle cell = e.Bounds;
            Color primary = Theme.Text;
            Color muted = Theme.Muted;
            Color faint = Theme.Faint;

            switch (e.ColumnIndex)
            {
                case 0:
                    TextRenderer.DrawText(g, b == null ? "" : b.CreatedText, Theme.BodyBold,
                        new Rectangle(cell.X + 12, row.Y, cell.Width - 16, row.Height), primary,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    break;
                case 1:
                    TextRenderer.DrawText(g, b == null ? "" : b.SizeText, Theme.Small,
                        new Rectangle(cell.X + 10, row.Y, cell.Width - 14, row.Height), muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    break;
                case 2:
                    TextRenderer.DrawText(g, b == null ? "" : b.Files.ToString(), Theme.Small,
                        new Rectangle(cell.X + 10, row.Y, cell.Width - 14, row.Height), muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    break;
                case 3:
                    TextRenderer.DrawText(g, b == null ? "" : Path.GetFileName(b.Dir), Theme.Small,
                        new Rectangle(cell.X + 10, row.Y, cell.Width - 14, row.Height), faint,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    break;
            }
        }
    }
}
