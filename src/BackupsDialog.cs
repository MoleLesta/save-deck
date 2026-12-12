// SaveDeck - isolated save backup browser (manual backup, restore, retention).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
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

        /// <summary>Set when hosted as the Backups page-card inside the main window:
        /// invoked instead of closing, so the main window switches back to Profiles.</summary>
        public Action CloseRequested;

        /// <summary>Owner for modal popups: the main window when embedded, this form standalone.</summary>
        private IWin32Window UiOwner
        {
            get
            {
                Form host = FindForm();
                return host != null ? (IWin32Window)host : this;
            }
        }

        /// <summary>Embedded mode must never Close() (that would dispose the page);
        /// standalone mode keeps the classic window close.</summary>
        private void RequestClose()
        {
            if (CloseRequested != null) { CloseRequested(); return; }
            if (!TopLevel) { Hide(); return; }
            Close();
        }

        /// <summary>Points the card at a profile and rebuilds the tree for it.</summary>
        public void ShowForProfile(string name)
        {
            if (!string.IsNullOrEmpty(name)) profileName = name;
            // A profile rename since the listing was cached (done on the Profiles
            // page while this page was hidden): drop the stale cache so the
            // refetch heals the journal instead of listing the old name as a
            // phantom cloud-only profile. BuildProfileStatuses also re-labels
            // from the journal, so the display is correct even mid-refetch.
            if (cloudBackupsCache != null &&
                CloudSync.RenameJournalAffects(cloudBackupsCache, manager.BackupRoot))
                cloudBackupsCache = null;
            cheapFingerprint = ""; // force the rebuild RefreshCloudUi would otherwise skip
            RefreshCloudUi();
            RefreshButtons();
            EnsureOAuthCloudList();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            // The live refresh only matters while the Backups page is on screen;
            // hidden pages (Profiles/Launch shown) must not churn fingerprints.
            if (liveTimer != null) liveTimer.Enabled = Visible;
        }

        private BackupTreeListView list;
        private Label subtitleLabel;
        private Label statusLabel;
        private Label pathLabel;
        private Label countLabel;
        private Pill cloudStatusPill;
        private Pill externalStatusPill;
        private ModernButton externalButton;
        private bool externalWanted;
        private bool externalWasConnected;
        private DateTime extStateAt = DateTime.MinValue;
        private long extNeededBytes = -1;
        private readonly List<string> expandedProfiles = new List<string>();
        private bool expansionInitialized;
        private bool rebuildingTree;
        private System.Windows.Forms.Timer liveTimer;
        private string liveFingerprint = "";
        private string cheapFingerprint = "";
        private List<ProfileStatus> lastStatuses;
        private Dictionary<string, ProfileStatus> lastStatusByName;
        private DateTime lastGameCheck = DateTime.MinValue;
        private bool cachedGameRunning;
        private string driveFolderAtOpen;
        private List<BackupInfo> cloudBackupsCache;
        private bool cloudFetchBusy;
        private bool userDisconnected;
        private bool operationBusy;

        private bool lastLiveGameRunning;
        private ToggleSwitch autoToggle;
        private CardPanel listCardField;
        private CardPanel detailCardField;
        private ModernButton closeButtonField;
        private ModernButton openButtonField;
        private ModernButton backupButton;
        private ModernButton restoreButton;
        private ModernButton deleteButton;
        private ModernButton cloudSignButton;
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
            ClientSize = new Size(860, 648);
            DoubleBuffered = true;

            BuildUi();
            SyncOptions();
            RefreshCloudUi(); // rebuilds the tree once (cheap fingerprint starts empty)
            RefreshButtons();
            EnsureOAuthCloudList();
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
            cloudSignButton.Click += delegate { CloudSignInOut(); };

            cloudStatusPill = new Pill();
            cloudStatusPill.SetState("Google Drive: not connected", Theme.Amber,
                Theme.Tint(Theme.Amber, 22), Theme.Amber);
            cloudStatusPill.SetBounds(24, 160, ClientSize.Width - 48, 26);
            cloudStatusPill.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(cloudStatusPill);

            Label externalLabel = new Label();
            externalLabel.Text = "EXTERNAL DRIVE";
            externalLabel.Font = Theme.SmallBold;
            externalLabel.ForeColor = Theme.Faint;
            externalLabel.BackColor = Color.Transparent;
            externalLabel.SetBounds(24, 200, 120, 16);
            Controls.Add(externalLabel);

            externalStatusPill = new Pill();
            externalStatusPill.SetState("External drive: checking...", Theme.Amber,
                Theme.Tint(Theme.Amber, 22), Theme.Amber);
            externalStatusPill.SetBounds(150, 194, 462, 26);
            Controls.Add(externalStatusPill);

            externalButton = MakeButton("Create folder & sync", ButtonKind.Secondary, Theme.Cyan, 620, 186, 216);
            externalButton.Height = 40;
            externalButton.Click += delegate { ExternalSetupOrSync(); };

            countLabel = new Label();
            countLabel.Text = "0 backups";
            countLabel.Font = Theme.Small;
            countLabel.ForeColor = Theme.Muted;
            countLabel.BackColor = Color.Transparent;
            countLabel.TextAlign = ContentAlignment.MiddleRight;
            countLabel.SetBounds(ClientSize.Width - 24 - 210, 132, 210, 20);
            Controls.Add(countLabel);

            CardPanel listCard = new CardPanel();
            listCard.SetBounds(24, 230, 470, 318);
            listCardField = listCard;
            Controls.Add(listCard);

            list = new BackupTreeListView();
            list.SetBounds(32, 238, 454, 302);
            list.Columns.Add("", 430);
            list.Resize += delegate
            {
                // Reserve room for the vertical scrollbar so no horizontal one appears.
                if (list.Columns.Count > 0)
                    list.Columns[0].Width = Math.Max(60,
                        list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
            };
            list.SelectedIndexChanged += delegate { OnListSelection(); };
            list.DoubleClick += delegate { OnListDoubleClick(); };
            Controls.Add(list);
            list.BringToFront();

            backupButton = MakeButton("Back up now", ButtonKind.Primary, Theme.Cyan, 24, 560, 150);
            restoreButton = MakeButton("Restore", ButtonKind.Success, Theme.Green, 182, 560, 120);
            deleteButton = MakeButton("Delete backup", ButtonKind.Danger, Theme.Red, 182, 560, 140);
            ModernButton openButton = MakeButton("Open folder", ButtonKind.Ghost, Theme.Muted, 330, 560, 118);
            openButtonField = openButton;
            restoreButton.Text = "Restore this backup";

            CardPanel detailCard = new CardPanel();
            detailCard.SetBounds(514, 230, 306, 318);
            detailCard.Accent = Theme.Tint(Theme.Green, 190);
            detailCardField = detailCard;
            Controls.Add(detailCard);
            detailCard.Controls.Add(restoreButton);
            restoreButton.SetBounds(16, 258, 274, 44);

            detailTitle = new Label();
            detailTitle.Text = "No backup selected";
            detailTitle.Font = Theme.H2;
            detailTitle.ForeColor = Theme.Text;
            detailTitle.BackColor = Color.Transparent;
            detailTitle.AutoEllipsis = true;
            detailTitle.SetBounds(16, 16, 274, 26);
            detailCard.Controls.Add(detailTitle);

            detailInfo = new Label();
            detailInfo.Text = "Select a backup to see its details here.";
            detailInfo.Font = Theme.Small;
            detailInfo.ForeColor = Theme.Muted;
            detailInfo.BackColor = Color.Transparent;
            detailInfo.SetBounds(16, 52, 274, 202);
            detailInfo.Text = "Select a profile or a backup to see its details here.\r\n\r\nDouble-click a profile to expand its backups.";
            detailCard.Controls.Add(detailInfo);

            tips = new ToolTip();
            tips.InitialDelay = 1200;
            tips.AutomaticDelay = 1200;
            tips.ReshowDelay = 300;
            tips.SetToolTip(cloudSignButton, "Connect Google Drive (click again to disconnect)");
            tips.SetToolTip(backupButton, "Back up this profile now");
            tips.SetToolTip(restoreButton, "Restore the selected backup");
            tips.SetToolTip(deleteButton, "Permanently delete the selected backup (local + cloud) - a passcode is required. Select a profile to delete all of its backups.");
            tips.SetToolTip(openButton, "Open the backups folder");
            tips.SetToolTip(list, "Double-click a profile to expand or collapse its backups. Click a backup to see its details; double-click a backup to restore it.");
            ModernButton closeButton = MakeButton("Close", ButtonKind.Ghost, Theme.Muted,
                ClientSize.Width - 24 - 100, 560, 100);
            closeButtonField = closeButton;

            backupButton.Click += delegate { BackupNow(); };
            restoreButton.Click += delegate { RestoreSelected(); };
            deleteButton.Click += delegate { DeleteSelected(); };
            openButton.Click += delegate { OpenFolder(); };
            closeButton.Click += delegate { RequestClose(); };

            statusLabel = new Label();
            statusLabel.Text = "Backups are made automatically. You can also press Back up now.";
            statusLabel.Font = Theme.Small;
            statusLabel.ForeColor = Theme.Faint;
            statusLabel.BackColor = Color.Transparent;
            statusLabel.AutoEllipsis = true;
            statusLabel.SetBounds(24, 608, ClientSize.Width - 48, 18);
            statusLabel.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            Controls.Add(statusLabel);

            try { driveFolderAtOpen = CloudSync.FindGoogleDriveFolder(); } catch { driveFolderAtOpen = null; }

            liveTimer = new System.Windows.Forms.Timer();
            liveTimer.Interval = 4000;
            liveTimer.Tick += delegate { LiveTick(); };
            liveTimer.Start();
            FormClosed += delegate
            {
                if (liveTimer != null) { liveTimer.Stop(); liveTimer.Dispose(); liveTimer = null; }
            };

            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; RequestClose(); }
            };

            // The card layout was built for a fixed 860x648 window; when hosted in the
            // main window the cards must stretch with the page. Standalone mode keeps
            // the original fixed positions (the method is a no-op there).
            SizeChanged += delegate { LayoutEmbedded(); };
            LayoutEmbedded();
        }

        /// <summary>Re-flows the header controls, the profile switcher and the two
        /// cards to the current client size, mirroring MainForm.LayoutShell. Only
        /// runs when embedded (TopLevel=false); the standalone window is fixed-size.</summary>
        private void LayoutEmbedded()
        {
            if (TopLevel) return;
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w < 480 || h < 380) return;

            // Cards + list stretch; the detail card keeps its 306 width on the right
            // edge (original 860x648 geometry: listCard 24,230,470,318; detail 514,...).
            if (detailCardField != null) detailCardField.SetBounds(w - 346, 230, 306, Math.Max(200, h - 330));
            if (listCardField != null) listCardField.SetBounds(24, 230, Math.Max(240, w - 390), Math.Max(200, h - 330));
            if (list != null) list.SetBounds(32, 238, Math.Max(224, w - 406), Math.Max(184, h - 346));
            if (detailInfo != null && detailCardField != null)
                detailInfo.SetBounds(16, 52, 274, Math.Max(120, detailCardField.Height - 116));

            // Bottom action row rides at h-88 (was y=560 in the 648-tall window);
            // status line at h-40 (was y=608).
            int by = h - 88;
            if (backupButton != null) backupButton.SetBounds(24, by, 150, 40);
            if (deleteButton != null) deleteButton.SetBounds(182, by, 140, 40);
            if (openButtonField != null) openButtonField.SetBounds(330, by, 118, 40);
            if (closeButtonField != null) closeButtonField.SetBounds(w - 124, by, 100, 40);
            if (statusLabel != null) statusLabel.SetBounds(24, h - 40, w - 48, 18);

            // Header row pinned explicitly: MakeButton anchors Left|Bottom, which
            // would drift the cloud buttons downward on a taller page.
            if (subtitleLabel != null) subtitleLabel.SetBounds(24, 52, w - 48, 20);
            if (cloudSignButton != null)
            {
                cloudSignButton.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                cloudSignButton.SetBounds(364, 124, 52, 40);
            }
            if (cloudStatusPill != null) cloudStatusPill.SetBounds(24, 160, w - 48, 26);

            // Header items that hug the right edge or span the width follow the page.
            if (pathLabel != null) pathLabel.SetBounds(24, 100, w - 48, 18);
            if (countLabel != null) countLabel.SetBounds(w - 234, 132, 210, 20);
            bool extOffer = externalButton != null && externalButton.Visible;
            if (externalStatusPill != null) externalStatusPill.SetBounds(150, 194, Math.Max(160, w - (extOffer ? 398 : 174)), 26);
            if (externalButton != null) externalButton.SetBounds(w - 240, 186, 216, 40);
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
        internal sealed class ProfileStatus
        {
            public string Name = "";
            public bool Exists;
            public bool IsActive;
            public List<BackupInfo> Backups = new List<BackupInfo>();
            /// <summary>Every snapshot the cloud holds for this profile (including ones also local).</summary>
            public List<BackupInfo> CloudBackups = new List<BackupInfo>();
            /// <summary>Cloud snapshots with no local copy yet — restorable by downloading first.</summary>
            public List<BackupInfo> CloudOnlyBackups = new List<BackupInfo>();
            /// <summary>The quarantined suspicious candidate, kept out of Backups so counts and
            /// cloud tallies stay about real backups; shown as its own blocked row.</summary>
            public BackupInfo Quarantine;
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

        /// <summary>One flat row of the owner-drawn backup list (profile header or snapshot).</summary>
        internal sealed class BackupRow
        {
            public ProfileStatus Status;
            public BackupInfo Backup;
            public bool IsPlaceholder;
            public bool Expanded;
            public string Title = "";
            /// <summary>Profile rows: the labelled "Local: ..." status. Snapshot rows: size/files.</summary>
            public string Sub = "";
            /// <summary>Profile rows: the labelled "Cloud: ..." status. Snapshot rows: the Drive chip.</summary>
            public string Chip = "";
            /// <summary>Local-status tone for profile rows: 1 green (has backups), 2 amber (none yet), 3 faint.</summary>
            public int LocalKind;
            /// <summary>Cloud tone: 1 green (in Drive / signed in), 2 amber (pending / not connected), 3 faint.</summary>
            public int ChipKind;
            /// <summary>Measured once at build time so painting never re-measures text.</summary>
            public int ChipW;
            public int LocalTextW;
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

        /// <summary>Short cloud affirmation for a profile row, e.g. "Cloud: ✓ all in Drive".</summary>
        private string CloudSummary(ProfileStatus st)
        {
            if (!CloudConnected()) return "Cloud: not connected";
            if (st != null && st.Backups.Count == 0 && st.CloudBackups.Count > 0)
                return "Cloud: ✓ " + st.CloudBackups.Count + " in Drive";
            if (CloudFolderMode())
            {
                if (st.Backups.Count == 0) return "Cloud: —";
                if (st.Uploaded >= st.Backups.Count) return "Cloud: ✓ all in Drive";
                if (st.Uploaded <= 0) return "Cloud: not uploaded";
                return "Cloud: " + st.Uploaded + "/" + st.Backups.Count + " in Drive";
            }
            return "Cloud: ✓ signed in";
        }

        /// <summary>Longer cloud affirmation for the details pane.</summary>
        private string CloudDetail(ProfileStatus st, BackupInfo single)
        {
            if (!CloudConnected())
                return "Not connected - this backup is stored on this PC only.\r\nClick the Google button above to connect Drive.";
            if (single != null && single.CloudOnly)
                return "☁ Cloud only - this snapshot is in Google Drive but not on this PC yet.\r\n" +
                       "Restore downloads it into your local backups first, then restores it.";
            if (CloudFolderMode())
            {
                if (single != null)
                    return BackupInCloud(single, st != null ? st.Name : profileName)
                        ? "✓ Uploaded to Google Drive."
                        : "✗ Not uploaded yet - press Upload backups above.";
                if (st == null || (st.Backups.Count == 0 && st.CloudBackups.Count == 0)) return "No local backups to upload yet.";
                if (st.Backups.Count == 0)
                    return "✓ " + st.CloudBackups.Count + (st.CloudBackups.Count == 1 ? " cloud backup is" : " cloud backups are") +
                           " in Google Drive, with no copy on this PC yet.\r\nSelect one below and press Restore to bring it back.";
                if (st.Uploaded >= st.Backups.Count)
                    return "✓ All " + st.Backups.Count + (st.Backups.Count == 1 ? " backup is" : " backups are") +
                           " in Google Drive.";
                return st.Uploaded + " of " + st.Backups.Count + " in Google Drive - press Upload backups above.";
            }
            string who = string.IsNullOrEmpty(config.CloudEmail) ? "signed in" : "signed in as " + config.CloudEmail;
            string signedText = "✓ " + who + " - new backups upload automatically.\r\nPress Upload backups above to push everything now.";
            if (st != null && st.CloudOnlyBackups.Count > 0)
                signedText += "\r\n" + st.CloudOnlyBackups.Count + " cloud-only " +
                              (st.CloudOnlyBackups.Count == 1 ? "backup is" : "backups are") +
                              " listed below - Restore downloads " + (st.CloudOnlyBackups.Count == 1 ? "it" : "them") + " first.";
            return signedText;
        }

        private List<ProfileStatus> BuildProfileStatuses()
        {
            List<ProfileStatus> result = new List<ProfileStatus>();
            List<ProfileInfo> live = new List<ProfileInfo>();
            try { live = manager.ListProfiles(); } catch { }

            // Cloud snapshots grouped by profile. Folder mode is a cheap local disk read;
            // OAuth mode uses the background-fetched cache (no network on the UI thread).
            List<BackupInfo> cloudAll = new List<BackupInfo>();
            try
            {
                cloudAll = CloudFolderMode()
                    ? CloudSync.ListCloudBackupsLocal(config, manager.BackupRoot)
                    : (CloudConnected() ? (cloudBackupsCache ?? new List<BackupInfo>()) : new List<BackupInfo>());
            }
            catch { }
            // A rename since the OAuth listing was cached leaves entries under the
            // old name; re-label them to the current identity so the old name never
            // appears as a phantom "cloud only" profile.
            List<string> currentNames = new List<string>();
            foreach (ProfileInfo pi in live)
                if (pi != null && !string.IsNullOrEmpty(pi.Name)) currentNames.Add(pi.Name);
            try
            {
                string snapshotsRootNow = SaveBackups.SnapshotsRoot(manager.BackupRoot);
                if (Directory.Exists(snapshotsRootNow))
                    foreach (string dirNow in Directory.GetDirectories(snapshotsRootNow))
                        currentNames.Add(Path.GetFileName(dirNow));
            }
            catch { }
            CloudSync.ApplyRenameJournal(cloudAll, manager.BackupRoot, currentNames);
            Dictionary<string, List<BackupInfo>> cloudByProfile =
                new Dictionary<string, List<BackupInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (BackupInfo info in cloudAll)
            {
                if (info == null || string.IsNullOrEmpty(info.Profile)) continue;
                List<BackupInfo> bucket;
                if (!cloudByProfile.TryGetValue(info.Profile, out bucket))
                {
                    bucket = new List<BackupInfo>();
                    cloudByProfile[info.Profile] = bucket;
                    string safe = SaveBackups.SafeName(info.Profile);
                    if (!string.Equals(safe, info.Profile, StringComparison.OrdinalIgnoreCase) &&
                        !cloudByProfile.ContainsKey(safe))
                        cloudByProfile[safe] = bucket;
                }
                bucket.Add(info);
            }

            List<string> names = new List<string>();
            foreach (ProfileInfo pi in live)
                if (pi != null && !string.IsNullOrEmpty(pi.Name)) names.Add(pi.Name);
            if (!string.IsNullOrEmpty(profileName) &&
                !names.Exists(delegate(string n) { return string.Equals(n, profileName, StringComparison.OrdinalIgnoreCase); }))
                names.Insert(0, profileName);
            // Local backup-only profile names from folder names only (no meta parsing here;
            // empty shells are filtered out below once their snapshots are listed).
            try
            {
                string snapshotsRoot = SaveBackups.SnapshotsRoot(manager.BackupRoot);
                if (Directory.Exists(snapshotsRoot))
                {
                    foreach (string dir in Directory.GetDirectories(snapshotsRoot))
                    {
                        string n = Path.GetFileName(dir);
                        if (!string.IsNullOrEmpty(n) && n[0] != '.' &&
                            !names.Exists(delegate(string x) { return string.Equals(x, n, StringComparison.OrdinalIgnoreCase); }))
                            names.Add(n);
                    }
                }
            }
            catch { }
            foreach (BackupInfo info in cloudAll)
            {
                if (info == null || string.IsNullOrEmpty(info.Profile)) continue;
                if (!names.Exists(delegate(string x) { return string.Equals(x, info.Profile, StringComparison.OrdinalIgnoreCase); }))
                    names.Add(info.Profile);
            }

            // One lookup from the list we already fetched — no per-name profile rescans.
            Dictionary<string, ProfileInfo> liveByName = new Dictionary<string, ProfileInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (ProfileInfo pi in live)
                if (pi != null && !string.IsNullOrEmpty(pi.Name)) liveByName[pi.Name] = pi;

            foreach (string name in names)
            {
                ProfileStatus st = new ProfileStatus();
                st.Name = name;
                ProfileInfo match;
                if (liveByName.TryGetValue(name, out match))
                {
                    st.Exists = true;
                    st.IsActive = match.IsActive;
                }
                try { st.Backups = manager.ListBackups(name); } catch { st.Backups = new List<BackupInfo>(); }
                if (st.Backups == null) st.Backups = new List<BackupInfo>();
                for (int i = st.Backups.Count - 1; i >= 0; i--)
                {
                    if (st.Backups[i].IsQuarantine)
                    {
                        st.Quarantine = st.Backups[i];
                        st.Backups.RemoveAt(i);
                    }
                }

                List<BackupInfo> mine;
                if (!cloudByProfile.TryGetValue(name, out mine))
                    cloudByProfile.TryGetValue(SaveBackups.SafeName(name), out mine);
                if (mine != null)
                {
                    st.CloudBackups = mine;
                    foreach (BackupInfo cloudInfo in mine)
                    {
                        bool hasLocal = st.Backups.Exists(delegate(BackupInfo local)
                            { return SameSnapshot(local, cloudInfo); });
                        if (!hasLocal) st.CloudOnlyBackups.Add(cloudInfo);
                    }
                }

                if (CloudFolderMode())
                {
                    st.Uploaded = 0;
                    foreach (BackupInfo b in st.Backups)
                        if (BackupInCloud(b, name)) st.Uploaded++;
                }
                // Drop names that turned out to be empty shells (no profile, no snapshots anywhere).
                if (!st.Exists && st.Backups.Count == 0 && st.CloudBackups.Count == 0 &&
                    st.Quarantine == null) continue;
                result.Add(st);
            }
            return result;
        }

        private static string SnapshotFolderName(BackupInfo b)
        {
            if (b == null) return "";
            if (!string.IsNullOrEmpty(b.CloudName)) return b.CloudName;
            if (!string.IsNullOrEmpty(b.CloudDir)) return Path.GetFileName(b.CloudDir.TrimEnd('\\'));
            if (!string.IsNullOrEmpty(b.Dir)) return Path.GetFileName(b.Dir.TrimEnd('\\'));
            return "";
        }

        /// <summary>True when a cloud snapshot and a local snapshot are copies of the same snapshot.
        /// Rolling snapshots ("latest"/"before-restore") are matched by folder name FIRST:
        /// the local copy may be newer than the cloud copy (different stamps), but they are
        /// still the one entry for that rolling slot — matching by stamp alone wrongly
        /// showed the same snapshot twice (local + phantom cloud-only). Stamp equality is
        /// the fallback for incarnations whose folder was renamed (legacy promoted to
        /// "latest" locally while the cloud still holds the timestamped name).</summary>
        private static bool SameSnapshot(BackupInfo local, BackupInfo cloud)
        {
            if (local == null || cloud == null) return false;
            string ln = SnapshotFolderName(local);
            string cn = SnapshotFolderName(cloud);
            if (ln.Length > 0 && string.Equals(ln, cn, StringComparison.OrdinalIgnoreCase))
                return true;
            bool eitherRolling = SaveBackups.IsRollingName(ln) || SaveBackups.IsRollingName(cn);
            if (!string.IsNullOrEmpty(local.Stamp) && string.Equals(local.Stamp, cloud.Stamp, StringComparison.Ordinal))
            {
                // Same content under different names: only the same incarnation when at
                // least one side is rolling (a promoted legacy) — two different legacy
                // folders never share a stamp by accident, and name equality above
                // already covered the identical-name case.
                return eitherRolling || ln.Length == 0 || cn.Length == 0;
            }
            return false;
        }

        /// <summary>All snapshots shown under a profile (local + cloud-only), newest first.</summary>
        private static List<BackupInfo> AllSnapshots(ProfileStatus st)
        {
            List<BackupInfo> all = new List<BackupInfo>();
            if (st == null) return all;
            all.AddRange(st.Backups);
            all.AddRange(st.CloudOnlyBackups);
            if (st.Quarantine != null) all.Add(st.Quarantine);
            all.Sort(delegate(BackupInfo a, BackupInfo b)
            {
                // Rolling snapshots first: latest, the blocked candidate, previous, the
                // safety copy, then legacy/cloud-only.
                int rankA = a.IsLatest ? 0 : (a.IsQuarantine ? 1 : (a.IsPrevious ? 2 : (a.IsBeforeRestore ? 3 : 4)));
                int rankB = b.IsLatest ? 0 : (b.IsQuarantine ? 1 : (b.IsPrevious ? 2 : (b.IsBeforeRestore ? 3 : 4)));
                if (rankA != rankB) return rankA.CompareTo(rankB);
                int byCreated = b.Created.CompareTo(a.Created);
                if (byCreated != 0) return byCreated;
                return string.Compare(SnapshotFolderName(b), SnapshotFolderName(a), StringComparison.OrdinalIgnoreCase);
            });
            return all;
        }

        private ProfileStatus SelectedProfileStatus()
        {
            BackupRow row = SelectedRow();
            return row != null ? row.Status : null;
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
            ProfileStatus selected = SelectedProfileStatus();
            bool exists = selected != null ? selected.Exists : ProfileExistsFromCache(profileName);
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
            // Label only — a full tree rebuild for this suffix is the old laggy path.
            if (pathLabel != null)
                pathLabel.Text = manager.BackupRoot + (config.BackupsEnabled ? "" : "  -  automatic backups off");
            cheapFingerprint = CheapFingerprint();
            if (lastStatuses != null) liveFingerprint = LiveFingerprint(lastStatuses);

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
            if (cloudStatusPill != null)
            {
                string pillText;
                Color tone;
                if (folderMode && !signed)
                {
                    pillText = "✓ Google Drive folder connected — new backups sync through the Google Drive app.";
                    tone = Theme.Green;
                }
                else if (signed)
                {
                    pillText = "✓ Google Drive connected (" +
                               (string.IsNullOrEmpty(config.CloudEmail) ? "signed in" : config.CloudEmail) +
                               ") — new backups upload automatically.";
                    tone = Theme.Green;
                }
                else
                {
                    pillText = "Google Drive: not connected — backups are stored on this PC only. Click the G button to connect.";
                    tone = Theme.Amber;
                }
                cloudStatusPill.SetState(pillText, tone, Theme.Tint(tone, 22), tone);
            }
            if (tips != null && cloudSignButton != null)
                tips.SetToolTip(cloudSignButton, connected
                    ? "Google Drive connected ✓ — click to disconnect"
                    : "Connect Google Drive - sign in with one click");
            RefreshExternalUi();
            // Row labels carry per-profile cloud state; rebuild only when the cheap
            // filesystem fingerprint actually changed (the common case is unchanged).
            if (list != null && !rebuildingTree &&
                !string.Equals(CheapFingerprint(), cheapFingerprint, StringComparison.OrdinalIgnoreCase))
                RefreshTree();
        }

        /// <summary>
        /// Keeps the external-drive pill/button in sync with reality: an existing mirror
        /// folder is re-adopted when the remembered path is gone (drive letter changed),
        /// a qualifying drive is offered for setup when none is configured, and a drive
        /// that (re)appears triggers a background sync of missing snapshots.
        /// </summary>
        private void RefreshExternalUi()
        {
            if (externalStatusPill == null || externalButton == null) return;

            try
            {
                string configuredPath = config.ExternalMirrorPath;
                bool pathExists = false;
                try { pathExists = !string.IsNullOrEmpty(configuredPath) && Directory.Exists(configuredPath); }
                catch { }
                if (!pathExists && !operationBusy)
                {
                    string found = CloudSync.FindExistingExternalMirror(manager.BackupRoot);
                    if (found != null &&
                        !string.Equals(found, configuredPath, StringComparison.OrdinalIgnoreCase))
                    {
                        config.ExternalMirrorPath = found;
                        config.Save(AppPaths.ConfigFile);
                    }
                }
            }
            catch { }

            bool configured = !string.IsNullOrEmpty(config.ExternalMirrorPath);
            bool connected = configured && CloudSync.ExternalMirrorConnected(config, manager.BackupRoot);
            if (connected && !externalWasConnected)
                CloudSync.EnqueueExternalSync(config, manager.BackupRoot);
            externalWasConnected = connected;

            string text;
            Color tone;
            string buttonText = "";
            string tip;
            bool wanted = false;

            if (configured && connected)
            {
                int n = CloudSync.CountExternalSnapshots(config);
                text = "✓ External copy on " + config.ExternalMirrorPath + " — " + n +
                       (n == 1 ? " snapshot" : " snapshots") + " mirrored.";
                tone = Theme.Green;
                tip = "New backups copy to the external drive automatically";
            }
            else if (configured)
            {
                text = "External drive not connected (" + config.ExternalMirrorPath +
                       ") — plug it in and new backups sync there automatically.";
                tone = Theme.Amber;
                tip = "Plug the external drive in — syncing resumes automatically";
            }
            else
            {
                if (extNeededBytes < 0 || (DateTime.Now - extStateAt).TotalSeconds > 15)
                {
                    extNeededBytes = CloudSync.ExternalSpaceNeeded(manager.BackupRoot);
                    extStateAt = DateTime.Now;
                }
                ExternalDriveInfo best = null;
                ExternalDriveInfo first = null;
                foreach (ExternalDriveInfo d in CloudSync.DetectExternalDrives(manager.BackupRoot))
                {
                    if (first == null) first = d;
                    if (best == null && d.FreeBytes >= extNeededBytes) best = d;
                }
                string driveName = "";
                if (best != null)
                {
                    driveName = best.Root.TrimEnd('\\');
                    text = "External drive " + driveName + " detected (" +
                           FileUtil.FormatBytes(best.FreeBytes) + " free) — create a folder there " +
                           "to keep a second copy of your backups.";
                    tone = Theme.Cyan;
                    buttonText = "Create folder & sync";
                    wanted = true;
                    tip = "Creates " + Path.Combine(best.Root, CloudSync.RootFolderName) +
                          " and copies your local backups there";
                }
                else if (first != null)
                {
                    driveName = first.Root.TrimEnd('\\');
                    text = "External drive " + driveName + " — not enough free space (free " +
                           FileUtil.FormatBytes(first.FreeBytes) + ", backups need about " +
                           FileUtil.FormatBytes(extNeededBytes) + ").";
                    tone = Theme.Amber;
                    buttonText = "Create folder & sync";
                    tip = "This drive does not have enough free space for a full copy of the backups";
                }
                else
                {
                    text = "No external drive detected — plug in a USB drive and a folder can be " +
                           "created there for a second copy of your backups.";
                    tone = Theme.Amber;
                    buttonText = "Create folder & sync";
                    tip = "Plug in a USB drive or external disk with enough free space";
                }
            }

            externalStatusPill.SetState(text, tone, Theme.Tint(tone, 22), tone);
            externalButton.Text = buttonText;
            externalWanted = wanted;
            // The button exists only as the one-time setup offer. Once a mirror is
            // configured the sync is fully automatic — no manual sync button.
            externalButton.Visible = wanted;
            externalButton.Enabled = wanted && !operationBusy && !PolledGameRunning();
            // The status pill stretches across the row while the offer is hidden.
            externalStatusPill.SetBounds(150, 194, Math.Max(160, ClientSize.Width - (wanted ? 398 : 174)), 26);
            if (tips != null) tips.SetToolTip(externalButton, tip);
        }

        private void ExternalSetupOrSync()
        {
            if (operationBusy) return;
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(UiOwner, "Close the game before syncing backups to an external drive.",
                    "Save backups", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (string.IsNullOrEmpty(config.ExternalMirrorPath))
            {
                long needed = CloudSync.ExternalSpaceNeeded(manager.BackupRoot);
                ExternalDriveInfo best = CloudSync.BestExternalDrive(manager.BackupRoot, needed);
                if (best == null)
                {
                    ExternalDriveInfo first = CloudSync.FirstExternalDrive(manager.BackupRoot);
                    MessageBox.Show(UiOwner,
                        first == null
                            ? "No external drive was detected.\n\nPlug in a USB drive or external disk, " +
                              "then try again. SaveDeck offers drives other than the system drive that " +
                              "have enough free space for a copy of the backups."
                            : "The detected external drive (" + first.Root.TrimEnd('\\') + ") does not " +
                              "have enough free space.\n\nFree: " + FileUtil.FormatBytes(first.FreeBytes) +
                              "\nBackups need about: " + FileUtil.FormatBytes(needed),
                        "External drive backup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string folder = Path.Combine(best.Root, CloudSync.RootFolderName);
                string driveLabel = best.Root.TrimEnd('\\');
                if (!string.IsNullOrEmpty(best.Label)) driveLabel = best.Label + " (" + driveLabel + ")";
                int count = CloudSync.CountLocalSnapshots(manager.BackupRoot);
                if (MessageBox.Show(UiOwner,
                        "Create a backup folder on the external drive and copy your local backups there?\n\n" +
                        "Drive: " + driveLabel + "\n" +
                        "Free space: " + FileUtil.FormatBytes(best.FreeBytes) + "\n" +
                        "Folder: " + folder + "\n\n" +
                        "This copies " + count + " local backup(s) (" +
                        FileUtil.FormatBytes(CloudSync.LocalBackupsBytes(manager.BackupRoot)) + ") there. " +
                        "New backups keep syncing automatically whenever the drive is plugged in.",
                        "External drive backup", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

                try
                {
                    Directory.CreateDirectory(folder);
                    Directory.CreateDirectory(SaveBackups.SnapshotsRoot(folder));
                }
                catch (Exception ex)
                {
                    ShowError("Creating the external folder failed", ex);
                    return;
                }
                config.ExternalMirrorPath = folder;
                config.Save(AppPaths.ConfigFile);
                externalWasConnected = false;
            }
            // Folder created above (or already configured): existing backups copy
            // over in the background; from now on every new backup syncs to the
            // external drive automatically whenever it is plugged in.
            CloudSync.EnqueueExternalSync(config, manager.BackupRoot);
            SetStatus("✓ External backup folder ready — your backups are copying there in the background.", Theme.Green);
            RefreshExternalUi();
        }

        private void CloudSignInOut()
        {
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(UiOwner, "Close the game before changing cloud sign-in.", "Save backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (CloudSync.IsSignedIn(config) || !string.IsNullOrEmpty(config.CloudDrivePath))
            {
                userDisconnected = true;
                config.CloudEnabled = false;
                config.CloudRefreshToken = "";
                config.CloudEmail = "";
                config.CloudFolderId = "";
                config.CloudDrivePath = "";
                cloudBackupsCache = null;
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
                SetStatus("Connected to your Google Drive folder. Existing backups sync automatically in the background.", Theme.Green);
                CloudSync.EnqueueAllUploads(config, manager.BackupRoot);
                return;
            }

            // No Drive folder yet. With an OAuth client available this is the straight
            // browser sign-in below; otherwise open Google's sign-in page and watch for
            // the Drive folder to appear, then connect automatically.
            if (CloudSync.HasOAuthClient(config))
            {
                SetStatus("Waiting for Google sign-in in your browser...", Theme.Cyan);
                Exception oauthError;
                string email = ProgressDialog.Run<string>(UiOwner, "Signing in to Google Drive",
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
                          ". Existing backups sync automatically in the background.", Theme.Green);
                CloudSync.EnqueueAllUploads(config, manager.BackupRoot);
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
                                    SetStatus("Connected to your Google Drive folder. Existing backups sync automatically in the background.", Theme.Green);
                                    CloudSync.EnqueueAllUploads(config, manager.BackupRoot);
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

        /// <summary>
        /// OAuth cloud listings cost network calls, so they are fetched once in the
        /// background (on dialog open and after an upload) and cached; folder mode
        /// needs no fetch because BuildProfileStatuses reads the mirror folder directly.
        /// </summary>
        private void EnsureOAuthCloudList()
        {
            if (!CloudSync.IsSignedIn(config) || cloudFetchBusy || cloudBackupsCache != null) return;
            cloudFetchBusy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<BackupInfo> fetched = new List<BackupInfo>();
                try { fetched = manager.ListCloudBackups(); } catch { }
                cloudBackupsCache = fetched ?? new List<BackupInfo>();
                cloudFetchBusy = false;
                if (IsDisposed) return;
                try { BeginInvoke(new MethodInvoker(delegate { if (!IsDisposed) RefreshTree(); })); }
                catch { }
            });
        }

                /// <summary>
        /// Rebuilds the profile rows: one header row per profile (live or backups-only)
        /// with its local/cloud status chip, and its snapshots underneath while expanded.
        /// Expansion and selection are preserved; the profile the dialog was opened for
        /// starts expanded on its newest backup. Also driven by the live timer when the
        /// underlying state changes (new snapshots, cloud sync progress).
        /// </summary>
        private void RefreshTree()
        {
            if (list == null) return;

            string keepBackupDir = null;
            bool keepWasProfileRow = false;
            BackupRow selectedRow = SelectedRow();
            if (selectedRow != null)
            {
                if (selectedRow.Backup != null) keepBackupDir = selectedRow.Backup.Dir;
                else keepWasProfileRow = selectedRow.Status != null && !selectedRow.IsPlaceholder;
            }
            string keepProfile = profileName;

            List<ProfileStatus> statuses = BuildProfileStatuses();
            lastStatuses = statuses;
            lastStatusByName = new Dictionary<string, ProfileStatus>(StringComparer.OrdinalIgnoreCase);
            foreach (ProfileStatus st in statuses) lastStatusByName[st.Name] = st;

            if (!expansionInitialized)
            {
                expansionInitialized = true;
                foreach (ProfileStatus st in statuses)
                {
                    if (string.Equals(st.Name, keepProfile, StringComparison.OrdinalIgnoreCase))
                    {
                        ExpandProfile(st.Name);
                        break;
                    }
                }
            }

            int totalBackups = 0;
            foreach (ProfileStatus st in statuses) totalBackups += st.Backups.Count + st.CloudOnlyBackups.Count;

            List<BackupRow> rows = new List<BackupRow>();
            foreach (ProfileStatus st in statuses)
            {
                bool expanded = expandedProfiles.Exists(delegate(string n)
                    { return string.Equals(n, st.Name, StringComparison.OrdinalIgnoreCase); });
                rows.Add(ProfileRow(st, expanded));
                if (!expanded) continue;
                foreach (BackupRow child in ChildRowsFor(st)) rows.Add(child);
            }
            if (statuses.Count == 0)
            {
                BackupRow none = new BackupRow();
                none.Title = "No profiles or backups yet";
                none.Sub = "Create a profile on the main window first.";
                rows.Add(none);
            }

            rebuildingTree = true;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (BackupRow row in rows) list.Items.Add(MakeItem(row));
            }
            finally
            {
                list.EndUpdate();
                rebuildingTree = false;
            }

            countLabel.Text = statuses.Count + (statuses.Count == 1 ? " profile" : " profiles") +
                              " · " + totalBackups + (totalBackups == 1 ? " backup" : " backups");
            pathLabel.Text = manager.BackupRoot + (config.BackupsEnabled ? "" : "  -  automatic backups off");
            liveFingerprint = LiveFingerprint(statuses);
            cheapFingerprint = CheapFingerprint();

            // Restore selection: same backup -> same profile's first backup (or its row
            // when the user had the profile row selected) -> first profile's first backup.
            int toSelect = -1;
            if (!string.IsNullOrEmpty(keepBackupDir))
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i].Backup != null &&
                        string.Equals(rows[i].Backup.Dir, keepBackupDir, StringComparison.OrdinalIgnoreCase))
                    { toSelect = i; break; }
                }
            }
            if (toSelect < 0 && !string.IsNullOrEmpty(keepProfile))
            {
                int profileIdx = -1;
                int firstBackupIdx = -1;
                for (int i = 0; i < rows.Count; i++)
                {
                    BackupRow row = rows[i];
                    if (row.Status == null || row.Backup != null || row.IsPlaceholder) continue;
                    if (!string.Equals(row.Status.Name, keepProfile, StringComparison.OrdinalIgnoreCase)) continue;
                    profileIdx = i;
                    for (int j = i + 1; j < rows.Count; j++)
                    {
                        if (rows[j].Backup != null &&
                            string.Equals(rows[j].Status.Name, keepProfile, StringComparison.OrdinalIgnoreCase))
                        { firstBackupIdx = j; break; }
                        if (rows[j].Backup == null) break;
                    }
                    break;
                }
                if (profileIdx >= 0)
                    toSelect = keepWasProfileRow ? profileIdx : (firstBackupIdx >= 0 ? firstBackupIdx : profileIdx);
            }
            if (toSelect < 0 && rows.Count > 0)
            {
                toSelect = 0;
                BackupRow first = rows[0];
                if (first.Status != null && first.Backup == null && !first.IsPlaceholder)
                {
                    for (int i = 1; i < rows.Count; i++)
                    {
                        if (rows[i].Backup != null &&
                            string.Equals(rows[i].Status.Name, first.Status.Name, StringComparison.OrdinalIgnoreCase))
                        { toSelect = i; break; }
                        if (rows[i].Backup == null && !rows[i].IsPlaceholder) break;
                    }
                }
            }
            if (toSelect >= 0 && toSelect < list.Items.Count)
            {
                list.Items[toSelect].Selected = true;
                list.Items[toSelect].Focused = true;
                list.EnsureVisible(toSelect);
            }

            BackupRow chosen = SelectedRow();
            if (chosen != null && chosen.Status != null) profileName = chosen.Status.Name;
            UpdateSubtitle();
            RefreshButtons();
        }

        private BackupRow ProfileRow(ProfileStatus st, bool expanded)
        {
            BackupRow row = new BackupRow();
            row.Status = st;
            row.Expanded = expanded;
            row.Title = st.Name + (st.IsActive ? "  ● active" : !st.Exists ? "  (deleted)" : "");
            // Local status (labelled, live): how many snapshots sit on this PC and how fresh the newest is.
            if (st.Backups.Count == 0)
            {
                row.Sub = "Local: no backups yet";
                row.LocalKind = st.Exists ? 2 : 3;
            }
            else
            {
                row.Sub = "Local: " + st.Backups.Count + " · newest " + st.Backups[0].Created.ToString("MM-dd HH:mm");
                row.LocalKind = 1;
            }
            // Cloud status (labelled, live): Drive connection + upload state for this profile.
            if (!CloudConnected()) { row.Chip = "Cloud: not connected"; row.ChipKind = 2; }
            else if (CloudFolderMode())
            {
                if (st.Backups.Count == 0)
                {
                    if (st.CloudBackups.Count > 0) { row.Chip = "Cloud: ✓ " + st.CloudBackups.Count + " in Drive"; row.ChipKind = 1; }
                    else { row.Chip = "Cloud: —"; row.ChipKind = 3; }
                }
                else if (st.Uploaded >= st.Backups.Count) { row.Chip = "Cloud: ✓ all in Drive"; row.ChipKind = 1; }
                else if (st.Uploaded <= 0) { row.Chip = "Cloud: not uploaded"; row.ChipKind = 2; }
                else { row.Chip = "Cloud: " + st.Uploaded + "/" + st.Backups.Count + " in Drive"; row.ChipKind = 2; }
            }
            else if (st.Backups.Count == 0 && st.CloudBackups.Count > 0)
            { row.Chip = "Cloud: ✓ " + st.CloudBackups.Count + " in Drive"; row.ChipKind = 1; }
            else { row.Chip = "Cloud: ✓ signed in"; row.ChipKind = 1; }
            if (st.Quarantine != null)
            {
                row.Sub += "  ·  ⚠ automatic backup blocked";
                row.LocalKind = 2;
            }
            row.LocalTextW = TextRenderer.MeasureText(row.Sub, Theme.Small, new Size(600, 16), TextFormatFlags.NoPadding).Width;
            return row;
        }

        private BackupRow BackupListRow(BackupInfo b, ProfileStatus st)
        {
            BackupRow row = new BackupRow();
            row.Status = st;
            row.Backup = b;
            row.Title = b.DisplayTitle;
            row.Sub = b.SizeText + " • " + b.Files + (b.Files == 1 ? " file" : " files");
            if (b.IsQuarantine)
            {
                row.Sub += " • held on this PC only, not synced";
                row.Chip = "⚠ BLOCKED"; row.ChipKind = 2;
            }
            else if (b.CloudOnly) { row.Chip = "CLOUD ONLY"; row.ChipKind = 1; }
            else if (CloudFolderMode())
            {
                if (BackupInCloud(b, st != null ? st.Name : b.Profile)) { row.Chip = "CLOUD ✓"; row.ChipKind = 1; }
                else { row.Chip = "NOT IN CLOUD"; row.ChipKind = 2; }
            }
            if (row.Chip.Length > 0)
                row.ChipW = TextRenderer.MeasureText(row.Chip, Theme.SmallBold, new Size(600, 20), TextFormatFlags.NoPadding).Width + 18;
            return row;
        }

        private BackupRow PlaceholderRow(ProfileStatus st)
        {
            BackupRow row = new BackupRow();
            row.Status = st;
            row.IsPlaceholder = true;
            row.Title = st.Exists ? "No backups yet — press Back up now" : "No backups";
            return row;
        }

        private string RowToolTip(BackupRow row)
        {
            if (row == null) return "";
            if (row.Backup != null)
            {
                string text = (row.Status != null ? "\"" + row.Status.Name + "\" · " : "") + row.Backup.Summary;
                if (row.Backup.IsQuarantine)
                    text += " · ⚠ blocked: this copy of the current saves was NOT allowed to replace the last good backup, and is not synced anywhere. Restore Latest to discard it, press Back up now to promote it anyway, or Delete backup to discard it.";
                else if (row.Backup.CloudOnly)
                    text += " · in Google Drive only — Restore downloads it first";
                else if (CloudFolderMode())
                    text += BackupInCloud(row.Backup, row.Status != null ? row.Status.Name : row.Backup.Profile)
                        ? " · in Google Drive ✓" : " · not in Google Drive yet";
                return text;
            }
            if (row.Status != null && !row.IsPlaceholder)
                return row.Title + " — " + row.Sub + " · " + CloudSummary(row.Status);
            return row.Title;
        }

        private void ExpandProfile(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (expandedProfiles.Exists(delegate(string n)
                { return string.Equals(n, name, StringComparison.OrdinalIgnoreCase); })) return;
            expandedProfiles.Add(name);
        }

        private ListViewItem MakeItem(BackupRow row)
        {
            ListViewItem item = new ListViewItem("");
            item.Tag = row;
            item.ToolTipText = RowToolTip(row);
            return item;
        }

        /// <summary>Snapshot rows under a profile header, from the last full build (no disk rescan).</summary>
        private List<BackupRow> ChildRowsFor(ProfileStatus st)
        {
            List<BackupRow> rows = new List<BackupRow>();
            if (st == null) return rows;
            List<BackupInfo> all = AllSnapshots(st);
            if (all.Count == 0)
                rows.Add(PlaceholderRow(st));
            else
                foreach (BackupInfo b in all) rows.Add(BackupListRow(b, st));
            return rows;
        }

        /// <summary>
        /// Expand/collapse by inserting/removing just this profile's rows. The old path
        /// rebuilt (and rescanned) the whole tree on every double-click.
        /// </summary>
        private void ToggleProfile(string name)
        {
            if (string.IsNullOrEmpty(name) || list == null) return;
            int idx = expandedProfiles.FindIndex(delegate(string n)
                { return string.Equals(n, name, StringComparison.OrdinalIgnoreCase); });
            bool expanding = idx < 0;
            if (expanding) expandedProfiles.Add(name);
            else expandedProfiles.RemoveAt(idx);

            int profileIdx = -1;
            for (int i = 0; i < list.Items.Count; i++)
            {
                BackupRow r = list.Items[i].Tag as BackupRow;
                if (r != null && r.Backup == null && r.Status != null && !r.IsPlaceholder &&
                    string.Equals(r.Status.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    profileIdx = i;
                    break;
                }
            }
            if (profileIdx < 0) { RefreshTree(); return; }

            ListViewItem profileItem = list.Items[profileIdx];
            BackupRow profileRow = profileItem.Tag as BackupRow;
            if (profileRow != null) profileRow.Expanded = expanding;

            rebuildingTree = true;
            list.BeginUpdate();
            try
            {
                if (expanding)
                {
                    ProfileStatus st = profileRow != null ? profileRow.Status : null;
                    List<BackupRow> children = ChildRowsFor(st);
                    for (int k = children.Count - 1; k >= 0; k--)
                        list.Items.Insert(profileIdx + 1, MakeItem(children[k]));
                }
                else
                {
                    int j = profileIdx + 1;
                    while (j < list.Items.Count)
                    {
                        BackupRow r = list.Items[j].Tag as BackupRow;
                        if (r == null || r.Status == null ||
                            !string.Equals(r.Status.Name, name, StringComparison.OrdinalIgnoreCase) ||
                            (r.Backup == null && !r.IsPlaceholder)) break;
                        list.Items.RemoveAt(j);
                    }
                    if (list.SelectedItems.Count == 0)
                    {
                        profileItem.Selected = true;
                        profileItem.Focused = true;
                    }
                }
            }
            finally
            {
                list.EndUpdate();
                rebuildingTree = false;
            }
            UpdateSubtitle();
            RefreshButtons();
        }

        private bool ProfileExistsFromCache(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            ProfileStatus st;
            if (lastStatusByName != null && lastStatusByName.TryGetValue(name, out st)) return st.Exists;
            try { return manager.HasProfile(name); } catch { return false; }
        }

        /// <summary>Game-running state for polling/labels, cached briefly. Action guards call ProcessUtil directly.</summary>
        private bool PolledGameRunning()
        {
            DateTime now = DateTime.Now;
            if ((now - lastGameCheck).TotalMilliseconds > 1500)
            {
                lastGameCheck = now;
                try { cachedGameRunning = ProcessUtil.GameIsRunning(); } catch { cachedGameRunning = false; }
            }
            return cachedGameRunning;
        }

        private BackupRow SelectedRow()
        {
            if (list == null || list.SelectedItems.Count == 0) return null;
            return list.SelectedItems[0].Tag as BackupRow;
        }

        private void OnListSelection()
        {
            if (rebuildingTree) return;
            ProfileStatus st = SelectedProfileStatus();
            if (st != null) profileName = st.Name;
            UpdateSubtitle();
            RefreshButtons();
        }

        private void OnListDoubleClick()
        {
            BackupRow row = SelectedRow();
            if (row == null) return;
            if (row.Backup != null) { RestoreSelected(); return; }
            if (row.Status != null && !row.IsPlaceholder) ToggleProfile(row.Status.Name);
        }

        private string LiveFingerprint(List<ProfileStatus> statuses)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append(CloudSync.IsSignedIn(config) ? "S" : "-").Append("|");
            sb.Append(config.CloudEmail ?? "").Append("|");
            sb.Append(config.CloudDrivePath ?? "").Append("|");
            sb.Append(config.BackupsEnabled ? "1" : "0");
            foreach (ProfileStatus st in statuses)
            {
                sb.Append("|").Append(st.Name).Append(st.Exists ? ":E" : ":x").Append(st.IsActive ? "A" : "");
                sb.Append(":").Append(st.Backups.Count).Append(":").Append(st.Uploaded);
                if (st.Backups.Count > 0) sb.Append(":").Append(st.Backups[0].Dir);
                sb.Append(":").Append(st.TotalBytes);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Live status: every few seconds re-check cloud connection, folder-mirror upload
        /// progress and snapshot changes, refreshing the pill and profile rows when (and
        /// only when) something actually changed. A Drive folder that appears while this
        /// dialog is open auto-connects, unless the user explicitly disconnected.
        /// </summary>
        private void LiveTick()
        {
            if (rebuildingTree || operationBusy || IsDisposed) return;

            if (!CloudConnected() && !userDisconnected)
            {
                string folder = null;
                try { folder = CloudSync.FindGoogleDriveFolder(); } catch { }
                if (folder != null &&
                    !string.Equals(folder, driveFolderAtOpen, StringComparison.OrdinalIgnoreCase))
                {
                    driveFolderAtOpen = folder;
                    config.CloudDrivePath = folder;
                    config.CloudEnabled = true;
                    config.Save(AppPaths.ConfigFile);
                    RefreshCloudUi();
                    SetStatus("✓ Connected to your Google Drive folder. Existing backups sync automatically in the background.", Theme.Green);
                    CloudSync.EnqueueAllUploads(config, manager.BackupRoot);
                    return;
                }
            }

            // Cheap filesystem fingerprint first: directory names + meta timestamps only.
            // The old tick rebuilt every profile status (full save scans) every 4 seconds
            // even when nothing had changed.
            if (!string.Equals(CheapFingerprint(), cheapFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                RefreshCloudUi();
                CloudSync.EnqueueExternalSync(config, manager.BackupRoot);
                // Folder/profile names changed (e.g. a rename on the Profiles tab):
                // the cached OAuth listing predates the change — drop it so the
                // refetch below (a managing listing) heals and re-labels correctly
                // instead of showing the old name as a phantom cloud-only entry.
                cloudBackupsCache = null;
            }
            RefreshExternalUi(); // drive plugged/unplugged detection is cheap and fingerprint-independent
            if (CloudSync.IsSignedIn(config) && cloudBackupsCache == null && !cloudFetchBusy)
                EnsureOAuthCloudList();

            bool running = PolledGameRunning();
            if (running != lastLiveGameRunning)
            {
                lastLiveGameRunning = running;
                RefreshButtons();
            }
        }

        /// <summary>
        /// Fast change detector: config cloud fields, snapshot folder names + backup.ini
        /// timestamps, live profile folder names, the active-profile junction target, and
        /// (folder mode) Drive mirror folder names. Stats only — no meta parsing, no save scans.
        /// </summary>
        private string CheapFingerprint()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            try
            {
                sb.Append(CloudSync.IsSignedIn(config) ? "S" : "-").Append("|");
                sb.Append(config.CloudEmail ?? "").Append("|");
                sb.Append(config.CloudDrivePath ?? "").Append("|");
                sb.Append(config.BackupsEnabled ? "1" : "0");

                AppendDirNames(sb, SaveBackups.SnapshotsRoot(manager.BackupRoot), true);
                AppendDirNames(sb, manager.ProfilesDir, false);
                try { sb.Append("|A:").Append(manager.ActiveProfile() ?? ""); } catch { }

                if (CloudFolderMode())
                    AppendDirNames(sb, Path.Combine(config.CloudDrivePath, CloudSync.RootFolderName), false);
            }
            catch { }
            return sb.ToString();
        }

        private static void AppendDirNames(System.Text.StringBuilder sb, string root, bool withMetaTimes)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
            try
            {
                foreach (string profDir in Directory.GetDirectories(root))
                {
                    sb.Append("|").Append(Path.GetFileName(profDir));
                    try
                    {
                        foreach (string snapDir in Directory.GetDirectories(profDir))
                        {
                            string snapName = Path.GetFileName(snapDir);
                            if (snapName.EndsWith(".partial", StringComparison.OrdinalIgnoreCase)) continue;
                            sb.Append(":").Append(snapName);
                            if (!withMetaTimes) continue;
                            try
                            {
                                sb.Append("@").Append(File.GetLastWriteTimeUtc(
                                    Path.Combine(snapDir, SaveBackups.MetaName)).Ticks.ToString());
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private void UpdateDetail()
        {
            if (detailTitle == null || detailInfo == null) return;
            BackupInfo b = SelectedBackup();
            ProfileStatus st = SelectedProfileStatus();
            if (b != null && b.IsQuarantine)
            {
                detailTitle.Text = b.DisplayTitle;
                string suspect = "";
                try { suspect = manager.SuspiciousSaveChange(profileName); } catch { }
                detailInfo.Text = "\"" + profileName + "\"\r\n\r\n" +
                                  "An automatic backup was blocked because the current saves look " +
                                  "damaged compared with the last good backup" +
                                  (suspect.Length > 0 ? ":\r\n" + suspect + "." : ".") +
                                  "\r\n\r\nYour good Latest and Previous backups are unchanged, " +
                                  "and this copy was not synced to Google Drive or the external drive." +
                                  "\r\n\r\nChoose:\r\n" +
                                  "• Restore the Latest (or Previous) backup to discard this state.\r\n" +
                                  "• Press Back up now to promote this state anyway (you will be asked to confirm).\r\n" +
                                  "• Press Delete backup to discard this quarantined copy.";
                return;
            }
            if (b != null)
            {
                detailTitle.Text = b.DisplayTitle;
                detailInfo.Text = "\"" + profileName + "\"\r\n\r\n" +
                                  b.SizeText + "  •  " + b.Files + (b.Files == 1 ? " file" : " files") +
                                  "\r\n\r\nLocal status\r\n" +
                                  (b.CloudOnly
                                      ? "No copy on this PC yet - Restore downloads it from Google Drive first."
                                      : "On this PC, in your managed backups folder.") +
                                  "\r\n\r\nCloud status\r\n" + CloudDetail(st, b);
                return;
            }
            if (st != null)
            {
                detailTitle.Text = st.Name;
                string cloudLine = CloudDetail(st, null);
                string localLine;
                if (st.Backups.Count == 0)
                {
                    localLine = st.CloudBackups.Count > 0
                        ? "No backups on this PC yet - " + st.CloudBackups.Count + (st.CloudBackups.Count == 1 ? " backup is" : " backups are") + " in Google Drive below."
                        : "No backups yet" + (st.Exists ? " — press Back up now to make the first one." : ".");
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
                string blockedLine = st.Quarantine != null
                    ? "⚠ Automatic backup blocked: the current saves look damaged compared " +
                      "with the last good backup. The quarantined copy is listed below — " +
                      "restore Latest/Previous to discard it, press Back up now to promote " +
                      "it anyway, or Delete backup on the quarantined entry to discard it.\r\n\r\n"
                    : "";
                detailInfo.Text = blockedLine + "Local status\r\n" + localLine +
                                  "\r\n\r\nCloud status\r\n" + cloudLine +
                                  "\r\n\r\n" + profileLine;
                return;
            }
            detailTitle.Text = "No backup selected";
            detailInfo.Text = "Select a profile or a backup to see its details here.\r\n\r\nDouble-click a profile to expand its backups.";
        }

        private void RefreshButtons()
        {
            UpdateDetail();
            bool running = PolledGameRunning();
            bool exists = !string.IsNullOrEmpty(profileName) && ProfileExistsFromCache(profileName);
            BackupInfo selectedBackup = SelectedBackup();
            bool cloudOnlySelected = selectedBackup != null && selectedBackup.CloudOnly;
            bool has = selectedBackup != null && !running;
            backupButton.Enabled = !running && exists;
            // A quarantined candidate is never a restore source.
            restoreButton.Enabled = has && !selectedBackup.IsQuarantine;
            // Delete removes local AND cloud copies. It is available for a snapshot
            // (local or cloud-only) and for a whole profile row (all of its backups).
            ProfileStatus selectedStatus = SelectedProfileStatus();
            BackupRow selectedRow = SelectedRow();
            bool isProfileRow = selectedRow != null && selectedRow.Backup == null &&
                                selectedStatus != null && !selectedRow.IsPlaceholder;
            bool hasProfileBackups = isProfileRow &&
                (selectedStatus.Backups.Count + selectedStatus.CloudOnlyBackups.Count +
                 (selectedStatus.Quarantine != null ? 1 : 0)) > 0;
            deleteButton.Enabled = !running && (has || hasProfileBackups);
            if (tips != null && deleteButton != null)
            {
                if (hasProfileBackups && selectedBackup == null)
                    tips.SetToolTip(deleteButton, "Permanently delete ALL backups of \"" + selectedStatus.Name +
                        "\" (local + cloud) - a passcode is required");
                else if (cloudOnlySelected)
                    tips.SetToolTip(deleteButton, "Permanently delete this backup from Google Drive - a passcode is required");
                else if (selectedBackup != null)
                    tips.SetToolTip(deleteButton, "Permanently delete this backup locally and in Google Drive - a passcode is required");
            }
            if (tips != null && restoreButton != null)
            {
                if (cloudOnlySelected)
                    tips.SetToolTip(restoreButton, "Download this cloud backup from Google Drive, then restore it");
                else if (selectedBackup != null && FindCloudCounterpart(SelectedProfileStatus(), selectedBackup) != null)
                    tips.SetToolTip(restoreButton, "Restore this backup - you will choose Local or Cloud");
                else
                    tips.SetToolTip(restoreButton, "Restore the selected backup");
            }
            autoToggle.Enabled = !running;
            if (tips != null && backupButton != null)
                tips.SetToolTip(backupButton, exists
                    ? "Back up \"" + profileName + "\" now"
                    : "Select a profile that still exists to back it up");
            if (cloudSignButton != null) cloudSignButton.Enabled = !running;
            if (externalButton != null)
                externalButton.Enabled = externalWanted && !running && !operationBusy;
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
            BackupRow row = SelectedRow();
            return row != null ? row.Backup : null;
        }

        /// <summary>The cloud copy matching a local snapshot (or the snapshot itself when cloud-only).</summary>
        private static BackupInfo FindCloudCounterpart(ProfileStatus st, BackupInfo b)
        {
            if (b == null) return null;
            if (b.CloudOnly) return b;
            if (st == null) return null;
            foreach (BackupInfo c in st.CloudBackups)
                if (SameSnapshot(b, c)) return c;
            return null;
        }

        private void BackupNow()
        {
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(UiOwner, "Close the game before backing up its saves.", "Save backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrEmpty(profileName) || !manager.HasProfile(profileName))
            {
                MessageBox.Show(UiOwner, "That profile no longer exists. Restore a snapshot to recreate it, " +
                    "or switch to a profile that still exists.", "Save backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string suspect = "";
            try { suspect = manager.SuspiciousSaveChange(profileName); } catch { }
            if (suspect.Length > 0)
            {
                if (MessageBox.Show(UiOwner,
                        "The current saves of \"" + profileName + "\" look damaged compared " +
                        "with the last good backup:\n\n" + suspect + ".\n\n" +
                        "Automatic backups are blocked and your good backups are unchanged. " +
                        "Backing up now will replace the good backup with this state " +
                        "(the current good one moves to Previous).\n\nBack up anyway?",
                        "Suspicious saves", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    SetStatus("Backup left unchanged — restore the good backup, or press " +
                              "Back up now again to promote this state.", Theme.Amber);
                    return;
                }
            }

            SetStatus("Backing up \"" + profileName + "\"...", Theme.Cyan);
            Exception error;
            BackupInfo info = ProgressDialog.Run<BackupInfo>(UiOwner, "Backing up saves",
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

            ExpandProfile(profileName);
            RefreshTree();
            if (info != null) SelectDir(info.Dir);
            SetStatus("Backed up \"" + profileName + "\" (" + (info == null ? "0 B" : info.SizeText) + ").", Theme.Green);
        }

        private void RestoreSelected()
        {
            BackupInfo backup = SelectedBackup();
            if (backup == null) return;
            if (backup.IsQuarantine)
            {
                MessageBox.Show(UiOwner,
                    "This quarantined copy cannot be restored — it is a suspicious copy of " +
                    "the current saves that was blocked from replacing your good backup.\n\n" +
                    "Restore the Latest or Previous backup to discard this state, press " +
                    "Back up now to promote it anyway, or Delete backup to discard it.",
                    "Quarantined backup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(UiOwner, "Close the game before restoring a backup.", "Save backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ProfileStatus st = SelectedProfileStatus();
            bool exists = ProfileExistsFromCache(profileName);
            bool cloudOnly = backup.CloudOnly;
            BackupInfo cloudCopy = FindCloudCounterpart(st, backup);
            bool hasLocal = !cloudOnly;
            bool hasCloud = cloudCopy != null;

            int choice; // 1 = local, 2 = cloud
            if (hasCloud)
            {
                choice = RestoreSourceDialog.Show(UiOwner, profileName, backup, hasLocal, true, exists);
                if (choice == 0) return;
            }
            else
            {
                string text = "Restore this backup?\n\nProfile:\n" + profileName +
                    "\n\nSnapshot:\n" + backup.Summary + "\n" + backup.Dir +
                    (exists
                        ? "\n\nThe current saves are copied to a new safety snapshot first, then replaced by this backup. Your current settings.ini is not changed."
                        : "\n\nThis profile no longer exists. It will be recreated from the snapshot, including its preserved settings.ini.");
                if (MessageBox.Show(UiOwner, text, "Restore save backup",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                choice = 1;
            }
            bool fromCloud = choice == 2;

            SetStatus(fromCloud
                ? "Restoring \"" + profileName + "\" from Google Drive..."
                : "Restoring \"" + profileName + "\"...", Theme.Cyan);
            Exception error;
            RestoreResult result = ProgressDialog.Run<RestoreResult>(UiOwner,
                fromCloud ? "Restoring from Google Drive" : "Restoring save backup",
                delegate(Action<string> report)
                {
                    return fromCloud
                        ? manager.RestoreFromCloud(profileName, cloudCopy, report)
                        : manager.RestoreBackup(profileName, backup, report);
                }, out error);

            RefreshTree();
            if (error != null)
            {
                SetStatus("Restore failed: " + error.Message, Theme.Red);
                ShowError("Restore failed", error);
                return;
            }

            bool settingsBack = result != null && result.SettingsRestored;
            bool titleBack = result != null && result.TitleMigrated;
            SetStatus("Restored " + FileUtil.FormatBytes(result == null ? 0 : result.Bytes) +
                " from " + backup.CreatedText + (settingsBack ? " (settings.ini restored too)" : "") +
                (titleBack ? " (taken under title " + result.FromTitleId + ", restored into the current title)." : "."),
                Theme.Green);
            if (afterChange != null) afterChange();
            MessageBox.Show(UiOwner,
                "Restored \"" + profileName + "\" from " + backup.CreatedText + ".\n\n" +
                FileUtil.FormatBytes(result == null ? 0 : result.Bytes) + " copied. " +
                (fromCloud ? "It was downloaded from Google Drive first. " : "") +
                "The previous saves were kept as a new safety snapshot." +
                (titleBack ? "\nThis backup was taken under title \"" + result.FromTitleId +
                    "\" (an older runner version); it was restored into the current title folder - the save content itself is unchanged by a title rename." : "") +
                (settingsBack ? "\nThe profile's preserved settings.ini was restored with it." : ""),
                "Restore save backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>
        /// The Local-or-Cloud choice proposed before every restore that has a cloud copy:
        /// restoring from the cloud downloads that snapshot into the local backups first,
        /// then runs the same guarded restore as a local snapshot.
        /// </summary>
        private sealed class RestoreSourceDialog : Form
        {
            private int choice;

            public static int Show(IWin32Window owner, string profile, BackupInfo backup,
                bool hasLocal, bool hasCloud, bool profileExists)
            {
                RestoreSourceDialog dialog = new RestoreSourceDialog(profile, backup, hasLocal, hasCloud, profileExists);
                using (dialog)
                {
                    dialog.ShowDialog(owner);
                    return dialog.choice;
                }
            }

            private RestoreSourceDialog(string profile, BackupInfo backup, bool hasLocal, bool hasCloud, bool profileExists)
            {
                Text = "Restore this backup";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                MaximizeBox = false;
                MinimizeBox = false;
                ShowInTaskbar = false;
                KeyPreview = true;
                BackColor = Theme.Bg;
                ForeColor = Theme.Text;
                Font = Theme.Body;
                ClientSize = new Size(480, 310);
                DoubleBuffered = true;

                Label title = new Label();
                title.Text = backup != null && backup.CloudOnly ? "Restore from the cloud?" : "Restore from local or cloud?";
                title.Font = Theme.H2;
                title.ForeColor = Theme.Text;
                title.BackColor = Color.Transparent;
                title.SetBounds(24, 18, 432, 28);
                Controls.Add(title);

                Label body = new Label();
                body.Font = Theme.Small;
                body.ForeColor = Theme.Muted;
                body.BackColor = Color.Transparent;
                body.SetBounds(24, 52, 432, 128);
                body.Text =
                    "\"" + profile + "\"  •  " + (backup == null ? "" : backup.Summary) + "\r\n\r\n" +
                    "Local copy:  " + (hasLocal ? "on this PC" : "none on this PC") + "\r\n" +
                    "Cloud copy:  " + (hasCloud ? "in Google Drive" : "none in Google Drive") +
                    (backup != null && backup.CloudOnly ? " only - it will be downloaded first" : "") + "\r\n\r\n" +
                    (profileExists
                        ? "Either way, your current saves are copied to a new safety snapshot first, then replaced. Your current settings.ini is not changed."
                        : "This profile no longer exists. Either way it will be recreated from the snapshot, including its preserved settings.ini.");
                Controls.Add(body);

                ModernButton localButton = new ModernButton();
                localButton.Text = "Restore from Local";
                localButton.Kind = ButtonKind.Primary;
                localButton.Accent = Theme.Cyan;
                localButton.Font = Theme.SmallBold;
                localButton.SetBounds(24, 192, 208, 44);
                localButton.Enabled = hasLocal;
                localButton.Click += delegate { choice = 1; Close(); };
                Controls.Add(localButton);

                ModernButton cloudButton = new ModernButton();
                cloudButton.Text = "Restore from Cloud";
                cloudButton.Kind = ButtonKind.Success;
                cloudButton.Accent = Theme.Green;
                cloudButton.Font = Theme.SmallBold;
                cloudButton.SetBounds(248, 192, 208, 44);
                cloudButton.Enabled = hasCloud;
                cloudButton.Click += delegate { choice = 2; Close(); };
                Controls.Add(cloudButton);

                ModernButton cancelButton = new ModernButton();
                cancelButton.Text = "Cancel";
                cancelButton.Kind = ButtonKind.Secondary;
                cancelButton.Accent = Theme.Muted;
                cancelButton.Font = Theme.SmallBold;
                cancelButton.SetBounds(346, 248, 110, 36);
                cancelButton.Click += delegate { choice = 0; Close(); };
                Controls.Add(cancelButton);

                ActiveControl = (backup != null && backup.CloudOnly) ? (Control)cloudButton
                    : (hasLocal ? (Control)localButton : (Control)cloudButton);

                KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; choice = 0; Close(); }
                };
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

        private void DeleteSelected()
        {
            BackupRow row = SelectedRow();
            if (row == null) return;
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(UiOwner, "Close the game before deleting a backup.", "Save backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ProfileStatus st = row.Status;
            BackupInfo backup = row.Backup;
            bool profileScope = backup == null && st != null && !row.IsPlaceholder;
            if (backup == null && !profileScope) return;

            string body;
            if (profileScope)
            {
                int localCount = st.Backups.Count + (st.Quarantine != null ? 1 : 0);
                int cloudOnlyCount = st.CloudOnlyBackups.Count;
                int cloudCount = st.CloudBackups != null ? st.CloudBackups.Count : 0;
                if (localCount + cloudOnlyCount == 0) return;
                body = "Permanently delete ALL backups of \"" + st.Name + "\"?\n\n" +
                       "Local backups on this PC: " + localCount + "\r\n" +
                       "Backups only in Google Drive: " + cloudOnlyCount +
                       (CloudConnected()
                           ? "\r\n" + (cloudCount > 0
                               ? "Google Drive copies to delete: " + cloudCount + " (includes copies of local backups)."
                               : "Google Drive copies of these backups (if any) will also be deleted.")
                           : "") +
                       "\r\n\r\n" +
                       (st.Exists
                           ? "The profile itself will also be removed from the Profiles tab."
                           : "This deleted profile will disappear from this list.") +
                       "\r\n\r\nThis cannot be undone.";
            }
            else
            {
                bool hasCloud = backup.CloudOnly ||
                                FindCloudCounterpart(st, backup) != null ||
                                (CloudFolderMode() && BackupInCloud(backup, st != null ? st.Name : backup.Profile));
                body = "Permanently delete this backup?\n\n" +
                       "\"" + profileName + "\"\n" + backup.Summary + "\n\n" +
                       (backup.CloudOnly
                           ? "Cloud copy in Google Drive: will be deleted."
                           : "Local copy on this PC: will be deleted.") +
                       (hasCloud && !backup.CloudOnly ? "\r\nCloud copy in Google Drive: will be deleted too." : "") +
                       (CloudConnected() && !hasCloud ? "\r\nIts Google Drive copy (if one exists) will also be deleted." : "") +
                       (!CloudConnected() && !backup.CloudOnly ? "\r\nGoogle Drive is not connected, so a cloud copy (if one exists) cannot be deleted now - sign in first if you want it gone from Drive too." : "") +
                       ((st != null && st.Backups.Count + st.CloudOnlyBackups.Count <= 1)
                           ? "\r\nThis is the profile's last backup, so the profile itself will also be removed from the Profiles tab."
                           : "") +
                       "\r\n\r\nThis cannot be undone.";
            }

            if (!DeleteConfirmDialog.Show(UiOwner, body)) return;

            string victim = profileScope ? st.Name
                : (!string.IsNullOrEmpty(backup.Profile) ? backup.Profile : profileName);
            bool victimExisted = !string.IsNullOrEmpty(victim) && manager.GetProfile(victim) != null;

            SetStatus(profileScope
                ? "Deleting all backups of \"" + st.Name + "\"..."
                : "Deleting backup...", Theme.Cyan);
            Exception error;
            operationBusy = true;
            int removed = ProgressDialog.Run<int>(UiOwner, "Deleting backups",
                delegate(Action<string> report)
                {
                    if (profileScope)
                    {
                        report("Deleting every backup of \"" + st.Name + "\" (local + cloud)...");
                        return manager.DeleteAllBackups(st.Name);
                    }
                    report("Deleting the backup (local + cloud)...");
                    manager.DeleteBackup(backup);
                    return 1;
                }, out error);
            operationBusy = false;
            cloudBackupsCache = null; // the cloud changed; refetch its listing
            RefreshTree();
            EnsureOAuthCloudList();
            if (error != null)
            {
                SetStatus("Delete failed: " + error.Message, Theme.Red);
                ShowError("Delete backup failed", error);
                return;
            }
            string goneNote = victimExisted && manager.GetProfile(victim) == null
                ? " The profile \"" + victim + "\" was also removed from the Profiles tab."
                : "";
            SetStatus((profileScope
                ? "Deleted " + removed + (removed == 1 ? " backup" : " backups") + " of \"" + st.Name + "\" everywhere (local + cloud)."
                : "Deleted the backup from " + backup.CreatedText + " (local + cloud).") + goneNote, Theme.Cyan);
        }

        /// <summary>
        /// Passcode confirmation for permanent deletion: a fresh 6-digit code is
        /// generated each time and the Delete button stays disabled until the user
        /// types exactly that code. Deliberate friction against accidental clicks.
        /// </summary>
        private sealed class DeleteConfirmDialog : Form
        {
            private bool confirmed;

            public static bool Show(IWin32Window owner, string bodyText)
            {
                DeleteConfirmDialog dialog = new DeleteConfirmDialog(bodyText);
                using (dialog)
                {
                    dialog.ShowDialog(owner);
                    return dialog.confirmed;
                }
            }

            private DeleteConfirmDialog(string bodyText)
            {
                string code;
                using (System.Security.Cryptography.RandomNumberGenerator rng =
                    System.Security.Cryptography.RandomNumberGenerator.Create())
                {
                    byte[] bytes = new byte[4];
                    rng.GetBytes(bytes);
                    int value = Math.Abs(BitConverter.ToInt32(bytes, 0) % 900000) + 100000;
                    code = value.ToString("D6");
                }

                Text = "Delete permanently";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                MaximizeBox = false;
                MinimizeBox = false;
                ShowInTaskbar = false;
                KeyPreview = true;
                BackColor = Theme.Bg;
                ForeColor = Theme.Text;
                Font = Theme.Body;
                // Same generous geometry as CodeConfirmDialog: warning text
                // must never clip mid-sentence at large display scaling.
                ClientSize = new Size(520, 424);
                DoubleBuffered = true;

                Label title = new Label();
                title.Text = "Permanently delete?";
                title.Font = Theme.H2;
                title.ForeColor = Theme.Red;
                title.BackColor = Color.Transparent;
                title.SetBounds(24, 18, 472, 28);
                Controls.Add(title);

                Label body = new Label();
                body.Font = Theme.Small;
                body.ForeColor = Theme.Muted;
                body.BackColor = Color.Transparent;
                body.SetBounds(24, 52, 472, 196);
                body.Text = bodyText;
                Controls.Add(body);

                Label prompt = new Label();
                prompt.Text = "To confirm, type this code:";
                prompt.Font = Theme.SmallBold;
                prompt.ForeColor = Theme.Text;
                prompt.BackColor = Color.Transparent;
                prompt.SetBounds(24, 256, 472, 18);
                Controls.Add(prompt);

                Label codeLabel = new Label();
                codeLabel.Text = code;
                codeLabel.Font = new Font("Consolas", 20f, FontStyle.Bold, GraphicsUnit.Point);
                codeLabel.ForeColor = Theme.Cyan;
                codeLabel.BackColor = Color.Transparent;
                codeLabel.SetBounds(24, 278, 472, 32);
                Controls.Add(codeLabel);

                TextBox entry = new TextBox();
                entry.Font = new Font("Consolas", 14f, FontStyle.Regular, GraphicsUnit.Point);
                entry.BackColor = Theme.CardAlt;
                entry.ForeColor = Theme.Text;
                entry.BorderStyle = BorderStyle.FixedSingle;
                entry.SetBounds(24, 318, 220, 32);
                Controls.Add(entry);

                ModernButton deleteButton = new ModernButton();
                deleteButton.Text = "Delete permanently";
                deleteButton.Kind = ButtonKind.Danger;
                deleteButton.Accent = Theme.Red;
                deleteButton.Font = Theme.SmallBold;
                deleteButton.SetBounds(24, 364, 228, 44);
                deleteButton.Enabled = false;
                deleteButton.Click += delegate { confirmed = true; Close(); };
                Controls.Add(deleteButton);

                ModernButton cancelButton = new ModernButton();
                cancelButton.Text = "Cancel";
                cancelButton.Kind = ButtonKind.Secondary;
                cancelButton.Accent = Theme.Muted;
                cancelButton.Font = Theme.SmallBold;
                cancelButton.SetBounds(268, 364, 228, 44);
                cancelButton.Click += delegate { confirmed = false; Close(); };
                Controls.Add(cancelButton);

                entry.TextChanged += delegate
                {
                    deleteButton.Enabled = string.Equals(entry.Text.Trim(), code, StringComparison.Ordinal);
                };
                entry.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Enter && deleteButton.Enabled)
                    {
                        e.SuppressKeyPress = true;
                        confirmed = true;
                        Close();
                    }
                };
                ActiveControl = entry;

                KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; confirmed = false; Close(); }
                };
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                using (LinearGradientBrush br = new LinearGradientBrush(
                    new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                    Theme.BgTop, Theme.Bg, 90f))
                    e.Graphics.FillRectangle(br, ClientRectangle);
                using (LinearGradientBrush strip = new LinearGradientBrush(
                    new Rectangle(0, 0, Math.Max(1, Width), 4), Theme.Red, Theme.Cyan, 0f))
                    e.Graphics.FillRectangle(strip, new Rectangle(0, 0, Width, 4));
                base.OnPaint(e);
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
            if (string.IsNullOrEmpty(dir) || list == null) return;
            for (int i = 0; i < list.Items.Count; i++)
            {
                BackupRow row = list.Items[i].Tag as BackupRow;
                if (row != null && row.Backup != null &&
                    string.Equals(row.Backup.Dir, dir, StringComparison.OrdinalIgnoreCase))
                {
                    list.Items[i].Selected = true;
                    list.Items[i].Focused = true;
                    list.EnsureVisible(i);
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
            MessageBox.Show(UiOwner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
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
/// <summary>
    /// Owner-drawn backups list in the same card language as the main profile list:
    /// profile header cards (avatar, counts, Drive status chip, expander) with snapshot
    /// cards indented underneath while expanded. Replaces the stock WinForms tree so the
    /// dialog matches the dark glass GUI.
    /// </summary>
    public sealed class BackupTreeListView : ListView
    {
        private int hover = -1;
        private static readonly Font AvatarFont = new Font("Segoe UI Semibold", 10f, FontStyle.Bold);

        public BackupTreeListView()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            DoubleBuffered = true;
            OwnerDraw = true;
            View = View.Details;
            FullRowSelect = true;
            HideSelection = false;
            MultiSelect = false;
            BorderStyle = BorderStyle.None;
            HeaderStyle = ColumnHeaderStyle.None;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            ShowItemToolTips = true;

            ImageList spacer = new ImageList();
            spacer.ImageSize = new Size(1, 52);
            SmallImageList = spacer;
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Dark-mode Explorer chrome (incl. scrollbar) so the list matches the GUI
            // instead of showing the stock light scrollbar.
            try { SetWindowTheme(Handle, "DarkMode_Explorer", null); } catch { }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            ListViewItem hit = GetItemAt(e.X, e.Y);
            int index = hit == null ? -1 : hit.Index;
            if (index != hover)
            {
                int old = hover;
                hover = index;
                InvalidateRows(old, index);
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            int old = hover;
            hover = -1;
            InvalidateRows(old, -1);
            base.OnMouseLeave(e);
        }

        /// <summary>Repaints only the two affected rows instead of the whole list on hover.</summary>
        private void InvalidateRows(int a, int b)
        {
            int lo = int.MaxValue;
            int hi = int.MinValue;
            int[] indexes = new int[] { a, b };
            foreach (int idx in indexes)
            {
                if (idx < 0 || idx >= Items.Count) continue;
                try
                {
                    Rectangle r = Items[idx].Bounds;
                    if (r.Height <= 0) continue;
                    if (r.Top < lo) lo = r.Top;
                    if (r.Bottom > hi) hi = r.Bottom;
                }
                catch { }
            }
            if (hi == int.MinValue) { Invalidate(); return; }
            Invalidate(new Rectangle(0, lo, ClientSize.Width, hi - lo));
        }

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            e.DrawDefault = false;
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            e.DrawDefault = false;
        }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            if (e.ColumnIndex != 0) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            BackupsDialog.BackupRow rowData = e.Item.Tag as BackupsDialog.BackupRow;
            if (rowData == null) return;

            Rectangle row;
            try { row = e.Item.GetBounds(ItemBoundsPortion.Entire); }
            catch { row = new Rectangle(0, e.Bounds.Y, Width, e.Bounds.Height); }
            if (row.Width < 40 || row.Height < 12) return;

            bool selected = e.Item.Selected;
            bool isHover = e.Item.Index == hover;
            bool isProfile = rowData.Backup == null && rowData.Status != null && !rowData.IsPlaceholder;
            bool isBackup = rowData.Backup != null;

            if (rowData.Status == null && !isBackup)
            {
                // Empty-state row (no profiles yet): plain text, no card.
                TextRenderer.DrawText(g, rowData.Title, Theme.BodyBold,
                    new Rectangle(row.X + 14, row.Y, row.Width - 28, row.Height / 2 + 4),
                    Theme.Muted, TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, rowData.Sub, Theme.Small,
                    new Rectangle(row.X + 14, row.Y + row.Height / 2 + 2, row.Width - 28, row.Height / 2 - 4),
                    Theme.Faint, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                return;
            }

            if (rowData.IsPlaceholder)
            {
                TextRenderer.DrawText(g, rowData.Title, Theme.Small,
                    new Rectangle(row.X + 38, row.Y, row.Width - 52, row.Height),
                    Theme.Faint, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                return;
            }

            Rectangle card;
            Color back;
            if (isProfile)
            {
                card = new Rectangle(row.X + 6, row.Y + 4, Math.Max(10, row.Width - 12), Math.Max(10, row.Height - 8));
                back = Theme.CardAlt;
                if (isHover) back = Theme.Mix(back, Theme.SurfaceHover, 0.45f);
                if (selected) back = Theme.Mix(back, Theme.Tint(Theme.Cyan, 255), 0.10f);
            }
            else
            {
                card = new Rectangle(row.X + 30, row.Y + 3, Math.Max(10, row.Width - 40), Math.Max(10, row.Height - 6));
                back = Theme.Mix(Theme.Card, Theme.CardAlt, 0.55f);
                if (isHover) back = Theme.Mix(back, Theme.SurfaceHover, 0.35f);
                if (selected) back = Theme.Mix(back, Theme.Tint(Theme.Cyan, 255), 0.10f);
            }

            Theme.FillRound(g, Theme.Brush(back), card, isProfile ? 12 : 10);
            using (Pen p = new Pen(selected ? Theme.Tint(Theme.Cyan, 120) : Theme.BorderSoft))
                Theme.DrawRound(g, p, card, isProfile ? 12 : 10);

            if (selected)
            {
                using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.Cyan, 55)))
                    g.FillRectangle(b, new Rectangle(card.X + 4, card.Y + 6, 3, card.Height - 12));
            }
            else if (isProfile && rowData.Status.IsActive)
            {
                using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.Green, 160)))
                    g.FillRectangle(b, new Rectangle(card.X + 4, card.Y + 6, 3, card.Height - 12));
            }

            string name = rowData.Status != null ? rowData.Status.Name : "";
            Color accent = Theme.NameColor(name);

            // Snapshot rows carry a small cloud chip on the right. Profile rows instead
            // show both labelled statuses (Local / Cloud) in their second line, so no chip.
            int chipW = 0;
            if (!isProfile && !string.IsNullOrEmpty(rowData.Chip))
            {
                chipW = rowData.ChipW > 0 ? rowData.ChipW
                    : TextRenderer.MeasureText(rowData.Chip, Theme.SmallBold, new Size(600, 20), TextFormatFlags.NoPadding).Width + 18;
                Rectangle chip = new Rectangle(card.Right - chipW - 10, card.Y + (card.Height - 20) / 2, chipW, 20);
                Color tone = rowData.ChipKind == 1 ? Theme.Green
                    : rowData.ChipKind == 2 ? Theme.Amber
                    : rowData.ChipKind == 3 ? Theme.Faint : Theme.Muted;
                Theme.FillRound(g, Theme.Brush(Theme.Tint(tone, 26)), chip, 10);
                using (Pen p = new Pen(Theme.Tint(tone, 110))) Theme.DrawRound(g, p, chip, 10);
                TextRenderer.DrawText(g, rowData.Chip, Theme.SmallBold, chip, tone,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            }
            int textRight = card.Right - chipW - 18;

            if (isProfile)
            {
                // Expander chevron.
                int cx = card.X + 16;
                int cy = card.Y + card.Height / 2;
                Point[] tri;
                if (rowData.Expanded)
                    tri = new Point[] { new Point(cx - 6, cy - 3), new Point(cx + 6, cy - 3), new Point(cx, cy + 5) };
                else
                    tri = new Point[] { new Point(cx - 3, cy - 6), new Point(cx - 3, cy + 6), new Point(cx + 6, cy) };
                using (SolidBrush b = new SolidBrush(Theme.Muted)) g.FillPolygon(b, tri);

                // Avatar with the profile initial, same treatment as the main list.
                int d = 34;
                Rectangle av = new Rectangle(card.X + 28, card.Y + (card.Height - d) / 2, d, d);
                using (LinearGradientBrush br = new LinearGradientBrush(av,
                    Theme.Mix(accent, Theme.Indigo, 0.3f), Theme.Mix(accent, Color.Black, 0.2f), 45f))
                    g.FillEllipse(br, av);
                string initial = string.IsNullOrEmpty(name) ? "?" : name.Substring(0, 1).ToUpperInvariant();
                TextRenderer.DrawText(g, initial, AvatarFont, av, Color.FromArgb(10, 16, 28),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

                int textX = av.Right + 10;
                if (textRight - textX > 30)
                {
                    Color titleColor = rowData.Status.Exists ? Theme.Text : Theme.Amber;
                    TextRenderer.DrawText(g, rowData.Title, Theme.BodyBold,
                        new Rectangle(textX, card.Y + 5, textRight - textX, 20), titleColor,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    DrawProfileStatusLine(g, textX, card.Y + 25, textRight, rowData);
                }
            }
            else if (isBackup)
            {
                // Snapshot dot in the profile accent colour.
                Rectangle dot = new Rectangle(card.X + 14, card.Y + card.Height / 2 - 4, 8, 8);
                using (SolidBrush b = new SolidBrush(accent)) g.FillEllipse(b, dot);

                int textX = card.X + 30;
                if (textRight - textX > 30)
                {
                    TextRenderer.DrawText(g, rowData.Title, Theme.SmallBold,
                        new Rectangle(textX, card.Y + 4, textRight - textX, 17), Theme.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, rowData.Sub, Theme.Small,
                        new Rectangle(textX, card.Y + 22, textRight - textX, 15), Theme.Muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                }
            }
        }

        /// <summary>
        /// The two live statuses every profile row carries, side by side under its name:
        /// "● Local: 10 backups · newest 12-09 15:00   ● Cloud: ✓ signed in". The local
        /// segment keeps priority; the cloud segment ellipsizes if the row is narrow.
        /// </summary>
        private static void DrawProfileStatusLine(Graphics g, int x, int y, int right, BackupsDialog.BackupRow rowData)
        {
            int available = right - x;
            if (available <= 40) return;

            string local = rowData.Sub ?? "";
            string cloud = rowData.Chip ?? "";

            int localTextW = rowData.LocalTextW > 0 ? rowData.LocalTextW
                : TextRenderer.MeasureText(local, Theme.Small, new Size(600, 16), TextFormatFlags.NoPadding).Width;
            int localW = Math.Min(localTextW + 14, Math.Max(60, (int)(available * 0.62)));
            DrawStatusSegment(g, x, y, localW, local, rowData.LocalKind);

            int cloudX = x + localW + 14;
            if (cloudX < right - 30)
                DrawStatusSegment(g, cloudX, y, right - cloudX, cloud, rowData.ChipKind);
        }

        private static void DrawStatusSegment(Graphics g, int x, int y, int w, string text, int kind)
        {
            if (w <= 14 || string.IsNullOrEmpty(text)) return;
            Color tone = kind == 1 ? Theme.Green
                : kind == 2 ? Theme.Amber
                : kind == 3 ? Theme.Faint : Theme.Muted;
            Rectangle dot = new Rectangle(x, y + 5, 7, 7);
            using (SolidBrush b = new SolidBrush(tone)) g.FillEllipse(b, dot);
            TextRenderer.DrawText(g, text, Theme.Small,
                new Rectangle(x + 12, y, w - 12, 16), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }
}
