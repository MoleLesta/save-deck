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

        private TreeView tree;
        private Label subtitleLabel;
        private Label statusLabel;
        private Label pathLabel;
        private Label countLabel;
        private TreeNode dblClickNode;
        private bool dblClickWasExpanded;
        private bool rebuildingTree;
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
            SyncOptions();
            RefreshCloudUi();
            RefreshTree();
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

            tree = new TreeView();
            tree.SetBounds(24, 192, 470, 318);
            tree.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            tree.BackColor = Theme.Card;
            tree.ForeColor = Theme.Text;
            tree.Font = Theme.Body;
            tree.BorderStyle = BorderStyle.None;
            tree.ShowLines = true;
            tree.ShowRootLines = true;
            tree.ShowPlusMinus = true;
            tree.FullRowSelect = true;
            tree.HotTracking = false;
            tree.Indent = 20;
            tree.ItemHeight = 27;
            tree.AfterSelect += delegate { OnTreeSelection(); };
            tree.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Clicks == 2)
                {
                    dblClickNode = tree.GetNodeAt(e.Location);
                    dblClickWasExpanded = dblClickNode != null && dblClickNode.IsExpanded;
                }
            };
            tree.MouseDoubleClick += delegate(object sender, MouseEventArgs e)
            {
                TreeNode node = tree.GetNodeAt(e.Location);
                if (node == null) return;
                if (node.Tag is BackupInfo)
                {
                    RestoreSelected();
                    return;
                }
                if (node.Parent != null || !(node.Tag is ProfileStatus)) return;
                // The native control may already have toggled on double-click; only
                // toggle manually when it did not, so the gesture always works once.
                if (object.ReferenceEquals(node, dblClickNode) && node.IsExpanded != dblClickWasExpanded) return;
                if (node.IsExpanded) node.Collapse(); else node.Expand();
            };
            Controls.Add(tree);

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
            detailInfo.Text = "Select a profile or a backup to see its details here.\r\n\r\nDouble-click a profile to expand its backups.";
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
            tips.SetToolTip(tree, "Double-click a profile to expand or collapse its backups. Click a backup to see its details; double-click a backup to restore it.");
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

        /// <summary>One profile row in the tree: its local snapshots and cloud state.</summary>
        private sealed class ProfileStatus
        {
            public string Name = "";
            public bool Exists;
            public bool IsActive;
            public List<BackupInfo> Backups = new List<BackupInfo>();
            /// <summary>How many snapshots are confirmed in the Drive folder mirror (-1 = not checkable).</summary>
            public int Uploaded = -1;

            public long TotalBytes
            {
                get
                {
                    long total = 0;
                    foreach (BackupInfo b in Backups) total += b.Bytes;
                    return total;
                }
            }
        }

        private bool CloudConnected()
        {
            return CloudSync.IsSignedIn(config) || !string.IsNullOrEmpty(config.CloudDrivePath);
        }

        /// <summary>True only for the Drive-folder mirror, where "uploaded" is checkable on disk.</summary>
        private bool CloudFolderMode()
        {
            return !string.IsNullOrEmpty(config.CloudDrivePath) && !CloudSync.IsSignedIn(config);
        }

        private bool BackupInCloud(BackupInfo b, string owner)
        {
            if (b == null || !CloudFolderMode()) return false;
            string profile = !string.IsNullOrEmpty(b.Profile) ? b.Profile : owner;
            string dest = Path.Combine(config.CloudDrivePath, CloudSync.RootFolderName,
                SaveBackups.SafeName(profile), Path.GetFileName(b.Dir.TrimEnd('\\')));
            return File.Exists(Path.Combine(dest, SaveBackups.MetaName));
        }

        /// <summary>Short cloud affirmation for a profile node, e.g. "Drive ✓ all uploaded".</summary>
        private string CloudSummary(ProfileStatus st)
        {
            if (!CloudConnected()) return "Drive: not connected";
            if (CloudFolderMode())
            {
                if (st.Backups.Count == 0) return "Drive: -";
                if (st.Uploaded >= st.Backups.Count) return "Drive ✓ all uploaded";
                if (st.Uploaded <= 0) return "Drive: not uploaded";
                return "Drive ✓ " + st.Uploaded + "/" + st.Backups.Count;
            }
            return "Drive ✓ signed in";
        }

        /// <summary>Longer cloud affirmation for the details pane.</summary>
        private string CloudDetail(ProfileStatus st, BackupInfo single)
        {
            if (!CloudConnected())
                return "Not connected - this backup is stored on this PC only.\r\nClick the Google button above to connect Drive.";
            if (CloudFolderMode())
            {
                if (single != null)
                    return BackupInCloud(single, st != null ? st.Name : profileName)
                        ? "✓ Uploaded to Google Drive."
                        : "✗ Not uploaded yet - press Upload backups above.";
                if (st == null || st.Backups.Count == 0) return "No local backups to upload yet.";
                if (st.Uploaded >= st.Backups.Count)
                    return "✓ All " + st.Backups.Count + (st.Backups.Count == 1 ? " backup is" : " backups are") +
                           " in Google Drive.";
                return st.Uploaded + " of " + st.Backups.Count + " in Google Drive - press Upload backups above.";
            }
            string who = string.IsNullOrEmpty(config.CloudEmail) ? "signed in" : "signed in as " + config.CloudEmail;
            return "✓ " + who + " - new backups upload automatically.\r\nPress Upload backups above to push everything now.";
        }

        private List<ProfileStatus> BuildProfileStatuses()
        {
            List<ProfileStatus> result = new List<ProfileStatus>();
            List<ProfileInfo> live = new List<ProfileInfo>();
            try { live = manager.ListProfiles(); } catch { }

            List<string> names = new List<string>();
            foreach (ProfileInfo pi in live)
                if (pi != null && !string.IsNullOrEmpty(pi.Name)) names.Add(pi.Name);
            if (!string.IsNullOrEmpty(profileName) &&
                !names.Exists(delegate(string n) { return string.Equals(n, profileName, StringComparison.OrdinalIgnoreCase); }))
                names.Insert(0, profileName);
            foreach (string n in SaveBackups.Profiles(manager.BackupRoot))
                if (!string.IsNullOrEmpty(n) &&
                    !names.Exists(delegate(string x) { return string.Equals(x, n, StringComparison.OrdinalIgnoreCase); }))
                    names.Add(n);

            foreach (string name in names)
            {
                ProfileStatus st = new ProfileStatus();
                st.Name = name;
                st.Exists = manager.HasProfile(name);
                foreach (ProfileInfo pi in live)
                {
                    if (pi != null && pi.IsActive &&
                        string.Equals(pi.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        st.IsActive = true;
                        break;
                    }
                }
                try { st.Backups = manager.ListBackups(name); } catch { st.Backups = new List<BackupInfo>(); }
                if (st.Backups == null) st.Backups = new List<BackupInfo>();
                if (CloudFolderMode())
                {
                    st.Uploaded = 0;
                    foreach (BackupInfo b in st.Backups)
                        if (BackupInCloud(b, name)) st.Uploaded++;
                }
                result.Add(st);
            }
            return result;
        }

        private string ProfileNodeText(ProfileStatus st)
        {
            string text = st.Name;
            if (st.IsActive) text += " ●";
            else if (!st.Exists) text += " (deleted)";
            string local;
            if (st.Backups.Count == 0)
                local = "no backups yet";
            else
            {
                BackupInfo newest = st.Backups[0];
                local = st.Backups.Count + " local · newest " + newest.Created.ToString("MM-dd HH:mm");
            }
            return text + " — " + local + " · " + CloudSummary(st);
        }

        private string BackupNodeText(BackupInfo b, ProfileStatus st)
        {
            string text = b.CreatedText + "  •  " + b.SizeText + "  •  " + b.Files +
                          (b.Files == 1 ? " file" : " files");
            if (CloudFolderMode())
                text += BackupInCloud(b, st != null ? st.Name : b.Profile) ? "  •  Drive ✓" : "  •  Drive: not uploaded";
            return text;
        }

        private ProfileStatus SelectedProfileStatus()
        {
            if (tree == null || tree.SelectedNode == null) return null;
            ProfileStatus st = tree.SelectedNode.Tag as ProfileStatus;
            if (st == null && tree.SelectedNode.Parent != null)
                st = tree.SelectedNode.Parent.Tag as ProfileStatus;
            return st;
        }

        private void OnTreeSelection()
        {
            if (rebuildingTree) return;
            ProfileStatus st = SelectedProfileStatus();
            if (st != null) profileName = st.Name;
            UpdateSubtitle();
            RefreshButtons();
        }

        private void UpdateSubtitle()
        {
            if (subtitleLabel == null) return;
            if (string.IsNullOrEmpty(profileName))
            {
                subtitleLabel.Text = "Double-click a profile to expand its backups.";
                subtitleLabel.ForeColor = Theme.Muted;
                return;
            }
            bool exists = manager.HasProfile(profileName);
            if (exists)
            {
                subtitleLabel.Text = "\"" + profileName +
                    "\" — double-click to expand its backups. Copies stay outside the runner folder.";
                subtitleLabel.ForeColor = Theme.Muted;
            }
            else
            {
                subtitleLabel.Text = "\"" + profileName +
                    "\" was deleted — restoring a backup below recreates it.";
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
            RefreshTree();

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
                    ? "✓ Google Drive folder connected — new backups sync through the Google Drive app."
                    : signed
                        ? "✓ Google Drive connected (" + (string.IsNullOrEmpty(config.CloudEmail) ? "signed in" : config.CloudEmail) +
                          ") — new backups upload automatically."
                        : "Google Drive: not connected — backups are stored on this PC only. Click the G button to connect.";
                cloudStatusLabel.ForeColor = connected ? Theme.Green : Theme.Amber;
            }
            if (cloudUploadButton != null) cloudUploadButton.Enabled = connected;
            if (tips != null && cloudSignButton != null)
                tips.SetToolTip(cloudSignButton, connected
                    ? "Google Drive connected ✓ — click to disconnect"
                    : "Connect Google Drive - sign in with one click");
            // Node labels carry per-profile cloud state; rebuild so they stay truthful.
            if (tree != null && !rebuildingTree) RefreshTree();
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
            SetStatus(uploaded == 0
                ? "✓ All backups are already in Google Drive."
                : "✓ Uploaded " + uploaded + " file(s) to Google Drive. Your backups are now in the cloud too.", Theme.Green);
        }

        /// <summary>
        /// Rebuilds the profile tree: one row per profile (live or backups-only) with its
        /// local/cloud status, and its snapshots underneath. Expansion and selection are
        /// preserved across rebuilds; the profile the dialog was opened for starts expanded
        /// on its newest backup.
        /// </summary>
        private void RefreshTree()
        {
            if (tree == null) return;

            string keepBackupDir = null;
            BackupInfo selectedBackup = SelectedBackup();
            if (selectedBackup != null) keepBackupDir = selectedBackup.Dir;
            string keepProfile = profileName;

            List<string> expanded = new List<string>();
            foreach (TreeNode node in tree.Nodes)
            {
                ProfileStatus st = node.Tag as ProfileStatus;
                if (st != null && node.IsExpanded) expanded.Add(st.Name);
            }

            List<ProfileStatus> statuses = BuildProfileStatuses();
            int totalBackups = 0;
            foreach (ProfileStatus st in statuses) totalBackups += st.Backups.Count;

            rebuildingTree = true;
            tree.BeginUpdate();
            try
            {
                tree.Nodes.Clear();
                foreach (ProfileStatus st in statuses)
                {
                    TreeNode profileNode = new TreeNode(ProfileNodeText(st));
                    profileNode.Tag = st;
                    profileNode.ForeColor = st.Exists ? Theme.Text : Theme.Amber;
                    if (st.Backups.Count == 0)
                    {
                        TreeNode empty = new TreeNode(st.Exists
                            ? "No backups yet — press Back up now"
                            : "No backups");
                        empty.ForeColor = Theme.Faint;
                        profileNode.Nodes.Add(empty);
                    }
                    else
                    {
                        foreach (BackupInfo b in st.Backups)
                        {
                            TreeNode backupNode = new TreeNode(BackupNodeText(b, st));
                            backupNode.Tag = b;
                            backupNode.ForeColor = Theme.Text;
                            profileNode.Nodes.Add(backupNode);
                        }
                    }
                    tree.Nodes.Add(profileNode);
                    if (expanded.Exists(delegate(string n)
                        { return string.Equals(n, st.Name, StringComparison.OrdinalIgnoreCase); }))
                        profileNode.Expand();
                }
                if (tree.Nodes.Count == 0)
                {
                    TreeNode none = new TreeNode("No profiles or backups yet");
                    none.ForeColor = Theme.Faint;
                    tree.Nodes.Add(none);
                }
            }
            finally
            {
                tree.EndUpdate();
                rebuildingTree = false;
            }

            countLabel.Text = statuses.Count + (statuses.Count == 1 ? " profile" : " profiles") +
                              " · " + totalBackups + (totalBackups == 1 ? " backup" : " backups");
            pathLabel.Text = manager.BackupRoot + (config.BackupsEnabled ? "" : "  -  automatic backups off");

            // Restore selection: same backup -> newest backup of the same profile ->
            // the profile row itself -> first profile's newest backup.
            TreeNode toSelect = null;
            TreeNode keepProfileNode = null;
            foreach (TreeNode profileNode in tree.Nodes)
            {
                ProfileStatus st = profileNode.Tag as ProfileStatus;
                if (st != null && !string.IsNullOrEmpty(keepProfile) &&
                    string.Equals(st.Name, keepProfile, StringComparison.OrdinalIgnoreCase))
                    keepProfileNode = profileNode;
                foreach (TreeNode child in profileNode.Nodes)
                {
                    BackupInfo b = child.Tag as BackupInfo;
                    if (b != null && !string.IsNullOrEmpty(keepBackupDir) &&
                        string.Equals(b.Dir, keepBackupDir, StringComparison.OrdinalIgnoreCase))
                        toSelect = child;
                }
            }
            if (toSelect == null && keepProfileNode != null)
            {
                keepProfileNode.Expand();
                foreach (TreeNode child in keepProfileNode.Nodes)
                    if (child.Tag is BackupInfo) { toSelect = child; break; }
                if (toSelect == null) toSelect = keepProfileNode;
            }
            if (toSelect == null && tree.Nodes.Count > 0)
            {
                toSelect = tree.Nodes[0];
                if (toSelect.Tag is ProfileStatus)
                {
                    toSelect.Expand();
                    foreach (TreeNode child in toSelect.Nodes)
                        if (child.Tag is BackupInfo) { toSelect = child; break; }
                }
            }
            if (toSelect != null)
            {
                tree.SelectedNode = toSelect;
                toSelect.EnsureVisible();
            }

            ProfileStatus chosen = SelectedProfileStatus();
            if (chosen != null) profileName = chosen.Name;
            UpdateSubtitle();
            RefreshButtons();
        }

        private void UpdateDetail()
        {
            if (detailTitle == null || detailInfo == null) return;
            BackupInfo b = SelectedBackup();
            ProfileStatus st = SelectedProfileStatus();
            if (b != null)
            {
                detailTitle.Text = b.CreatedText;
                detailInfo.Text = "\"" + profileName + "\"\r\n\r\n" +
                                  b.SizeText + "  •  " + b.Files + (b.Files == 1 ? " file" : " files") +
                                  "\r\n\r\nGoogle Drive\r\n" + CloudDetail(st, b) +
                                  "\r\n\r\nStored in\r\n" + manager.BackupRoot;
                return;
            }
            if (st != null)
            {
                detailTitle.Text = st.Name;
                string cloudLine = CloudDetail(st, null);
                string localLine;
                if (st.Backups.Count == 0)
                {
                    localLine = "No backups yet" + (st.Exists ? " — press Back up now to make the first one." : ".");
                }
                else
                {
                    BackupInfo newest = st.Backups[0];
                    BackupInfo oldest = st.Backups[st.Backups.Count - 1];
                    localLine = st.Backups.Count + (st.Backups.Count == 1 ? " backup" : " backups") +
                                "  •  " + FileUtil.FormatBytes(st.TotalBytes) + " total" +
                                "\r\nNewest: " + newest.CreatedText +
                                "\r\nOldest: " + oldest.CreatedText;
                }
                string profileLine = st.Exists
                    ? (st.IsActive ? "This is the active profile." : "Profile exists on this PC.")
                    : "This profile was deleted. Restoring any backup below recreates it.";
                detailInfo.Text = "Local backups\r\n" + localLine +
                                  "\r\n\r\nGoogle Drive\r\n" + cloudLine +
                                  "\r\n\r\n" + profileLine +
                                  "\r\n\r\nStored in\r\n" + manager.BackupRoot;
                return;
            }
            detailTitle.Text = "No backup selected";
            detailInfo.Text = "Select a profile or a backup to see its details here.\r\n\r\nDouble-click a profile to expand its backups.";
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
            if (tips != null && backupButton != null)
                tips.SetToolTip(backupButton, exists
                    ? "Back up \"" + profileName + "\" now"
                    : "Select a profile that still exists to back it up");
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
            if (tree == null || tree.SelectedNode == null) return null;
            return tree.SelectedNode.Tag as BackupInfo;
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
                RefreshTree();
                return;
            }

            RefreshTree();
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

            RefreshTree();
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
                // The tree rebuild drops a deleted profile once its last backup is gone
                // and keeps the selection on the same profile's next-newest backup.
                RefreshTree();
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
            if (string.IsNullOrEmpty(dir) || tree == null) return;
            foreach (TreeNode profileNode in tree.Nodes)
            {
                foreach (TreeNode child in profileNode.Nodes)
                {
                    BackupInfo b = child.Tag as BackupInfo;
                    if (b != null && string.Equals(b.Dir, dir, StringComparison.OrdinalIgnoreCase))
                    {
                        profileNode.Expand();
                        tree.SelectedNode = child;
                        child.EnsureVisible();
                        return;
                    }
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
}
