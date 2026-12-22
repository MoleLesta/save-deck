// SaveDeck - main window (modern shell, profile table, status).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace SaveDeck
{
    public sealed partial class MainForm : Form
    {
        private static readonly string[] Modes = new string[] { "windowed", "fullscreen" };
        private const int RightColumnWidth = 420;
        private const int StatusHeight = 44;

        private AppConfig config;
        private Manager manager;
        private bool loading = true;
        private bool launching = false;
        private int sizeToken = 0;
        private Process gameProcess;
        private bool lastGameRunning = false;
        private bool toolPillOn = false;

        private Avatar appIcon;
        private Label titleLabel;
        private Label subtitleLabel;
        private Pill toolPill;
        private Pill gamePill;
        private Pill activeHeaderPill;
        private Pill runnerPill;
        private ModernButton checkUpdateButton;
        private ModernButton installUpdateButton;
        private ToolTip runnerTip;
        private RunnerInfo runnerInfo;
        private RunnerUpdate runnerUpdate;
        private bool updateCheckBusy;
        private bool updateCheckManual;

        private CardPanel profilesCard;
        private Label profilesTitle;
        private Label profilesSubtitle;
        private Pill countPill;
        private ModernButton newButton;
        private ModernButton importButton;
        private ModernButton duplicateButton;
        private ModernButton renameButton;
        private ModernButton deleteButton;
        private ModernButton purgeButton;
        private ModernButton profilesLaunchButton;
        private ProfileListView list;

        private Panel sidebar;
        private Panel profilesPage;
        private Panel launchPage;
        private Panel backupsPage;
        private Panel portWatchPage;
        private BackupsDialog backupsView;
        private CardPanel activeBanner;
        private Panel activeDivider;
        private ModernButton profilesNavButton;
        private ModernButton launchNavButton;
        private ModernButton portWatchNavButton;
        private ToolTip tips;
        private Avatar activeAvatar;
        private Label activeSectionLabel;
        private Label activeLabel;
        private Label activePathLabel;
        private Pill activeStatePill;
        private Pill savesPill;
        private Pill storagePill;
        private Label activeSizeLabel;
        private Label activeHint;
        private ModernButton setActiveButton;
        private ModernButton openDataButton;
        private ModernButton backupsButton;

        private CardPanel launchCard;
        private CardPanel displayGroup;
        private CardPanel perfGroup;
        private CardPanel overlayGroup;
        private CardPanel activeGroup;
        private Label launchActiveSection;
        private Label launchActiveLabel;
        private Label launchActiveSub;
        private ModernButton launchChangeButton;
        private Label displayHintLabel;
        private Label launchTitle;
        private Label consoleFieldLabel;
        private Label displayFieldLabel;
        private Label frameGenFieldLabel;
        private Label fpsCapFieldLabel;
        private SegmentedControl consoleSeg;
        private SegmentedControl displaySeg;
        private SegmentedControl frameGenSeg;
        private Label frameGenStatusLabel;
        private ModernButton repairComponentsButton;
        private SelectControl fpsCapSelect;
        private ToggleSwitch fpsToggle;
        private ToggleSwitch hideMapCursorToggle;
        private ToggleSwitch controllerPromptsToggle;
        private ToolTip launchTip;
        private Label launchHint;
        private ModernButton launchButton;

        private CardPanel cacheGroup;
        private Label cacheSectionLabel;
        private Pill cacheTotalPill;
        private Label cacheBreakdownLabel;
        private Label cacheStaleLabel;
        private Label cacheFreeLabel;
        private ModernButton cleanCacheButton;
        private ModernButton refreshCacheButton;
        private ModernButton openCacheButton;
        private CacheScan cacheScan;
        private DateTime cacheScannedAt = DateTime.MinValue;
        private bool cacheScanBusy;
        private bool cacheCleanPending;
        private bool cachePromptAfterUpdate;
        private bool cacheRescanPending;
        private int cacheToken = 0;

        private LiveStatusBar statusBar;
        private Timer liveTimer;

        private Panel runnerRow;
        private ModernTextBox runnerBox;
        private ModernButton browseRunnerButton;
        private Label runnerStatusLabel;

        private CardPanel portWatchCard;
        private Pill portWatchPill;
        private Label portWatchSourcesLabel;
        private Label portWatchUpdated;
        private Label portWatchStats;
        private Label portWatchInstalledLabel;
        private Label portWatchInstalledDetail;
        private Label portWatchVodkaLabel;
        private Label portWatchNote;
        private Label portWatchHint;
        private ModernButton openPortWatchButton;
        private ModernButton refreshPortWatchButton;
        private ModernButton openVodkaButton;
        private bool portWatchBusy;
        private bool portWatchLoaded;

        public MainForm()
        {
            config = AppConfig.Load(AppPaths.ConfigFile);
            manager = new Manager(config);

            BuildShell();
            BuildProfilesCard();
            BuildSidebar();
            BuildActiveSection();
            BuildLaunchCard();
            BuildPortWatchCard();

            BuildHeader();
            BuildStatusBar();

            WireActions();
            SyncControlsFromConfig();
            RefreshRunnerInfo();
            RefreshProfiles(config.ActiveProfile);

            if (!manager.IsReady)
                SetStatus("Runner folder not found. Click Browse and pick the folder that contains the runner executable.", Theme.Amber, false);
            else if (manager.ActiveProfile() == null)
                SetStatus("Ready. No profile is linked yet - choose one and press \"Use selected profile\".", Theme.Amber, false);
            else
                SetStatus("Ready. Active profile: " + manager.ActiveProfile(), Theme.Green, false);

            LayoutShell();
            RefreshLiveState();
            Shown += delegate
            {
                AutoRepairMissingComponentsFromBackup();
                CheckRunnerUpdates();
                RefreshCacheScan();
                SyncAllBackups("startup", true);
            };
        }

        private void BuildShell()
        {
            SuspendLayout();
            Text = "SaveDeck";
            Font = Theme.Body;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            ClientSize = new Size(1400, 940);
            MinimumSize = new Size(1040, 860);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

            profilesPage = new Panel();
            profilesPage.BackColor = Color.Transparent;
            Controls.Add(profilesPage);

            launchPage = new Panel();
            launchPage.BackColor = Color.Transparent;
            launchPage.Visible = false;
            Controls.Add(launchPage);

            backupsPage = new Panel();
            backupsPage.BackColor = Color.Transparent;
            backupsPage.Visible = false;
            Controls.Add(backupsPage);

            portWatchPage = new Panel();
            portWatchPage.BackColor = Color.Transparent;
            portWatchPage.Visible = false;
            Controls.Add(portWatchPage);

            activeBanner = new CardPanel();
            activeBanner.Accent = Theme.Tint(Theme.Green, 190);
            profilesPage.Controls.Add(activeBanner);
        }

        private void BuildHeader()
        {
            appIcon = new Avatar();
            appIcon.Text = "S";
            appIcon.Accent = Theme.Cyan;
            appIcon.SetBounds(28, 22, 56, 56);
            Controls.Add(appIcon);

            titleLabel = new Label();
            titleLabel.Text = "SaveDeck";
            titleLabel.Font = Theme.H1;
            titleLabel.ForeColor = Theme.Text;
            titleLabel.BackColor = Color.Transparent;
            titleLabel.SetBounds(100, 22, 460, 38);
            Controls.Add(titleLabel);

            subtitleLabel = new Label();
            subtitleLabel.Text = "Your save profiles, backups and launch settings";
            subtitleLabel.Font = Theme.Small;
            subtitleLabel.ForeColor = Theme.Muted;
            subtitleLabel.BackColor = Color.Transparent;
            subtitleLabel.SetBounds(102, 62, 460, 20);
            Controls.Add(subtitleLabel);

            toolPill = new Pill();
            toolPill.SetState("OTHER TOOL RUNNING", Theme.Amber, Theme.Tint(Theme.Amber, 24), Theme.Amber);
            toolPill.Visible = false;
            Controls.Add(toolPill);

            gamePill = new Pill();
            gamePill.SetState("GAME IDLE", Theme.Green, Theme.Tint(Theme.Green, 22), Theme.Green);
            Controls.Add(gamePill);

            activeHeaderPill = new Pill();
            activeHeaderPill.SetState("NO ACTIVE PROFILE", Theme.Amber, Theme.Tint(Theme.Amber, 22), Theme.Amber);
            Controls.Add(activeHeaderPill);

            runnerPill = new Pill();
            runnerPill.SetState("RUNNER", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Muted);
            runnerPill.Cursor = Cursors.Hand;
            runnerPill.Visible = false;
            Controls.Add(runnerPill);

            checkUpdateButton = new ModernButton();
            checkUpdateButton.Text = "Check update";
            checkUpdateButton.Kind = ButtonKind.Secondary;
            checkUpdateButton.Font = Theme.SmallBold;
            checkUpdateButton.Visible = false;
            Controls.Add(checkUpdateButton);

            installUpdateButton = new ModernButton();
            installUpdateButton.Text = "Update runner";
            installUpdateButton.Kind = ButtonKind.Primary;
            installUpdateButton.Accent = Theme.Amber;
            installUpdateButton.Font = Theme.SmallBold;
            installUpdateButton.Visible = false;
            Controls.Add(installUpdateButton);
        }

        private void BuildProfilesCard()
        {
            profilesCard = new CardPanel();
            profilesCard.Accent = Theme.Tint(Theme.Cyan, 190);
            profilesCard.Padding = new Padding(20, 18, 20, 18);
            profilesCard.SetBounds(24, 100, 700, 560);
            profilesPage.Controls.Add(profilesCard);

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.BackColor = Color.Transparent;
            layout.ColumnCount = 1;
            layout.RowCount = 2;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 142));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Panel top = new Panel();
            top.Dock = DockStyle.Fill;
            top.BackColor = Color.Transparent;
            layout.Controls.Add(top, 0, 0);

            profilesTitle = new Label();
            profilesTitle.Text = "Your profiles";
            profilesTitle.Font = Theme.H2;
            profilesTitle.ForeColor = Theme.Text;
            profilesTitle.BackColor = Color.Transparent;
            profilesTitle.SetBounds(2, 0, 260, 26);
            top.Controls.Add(profilesTitle);

            profilesSubtitle = new Label();
            profilesSubtitle.Text = "One profile = one person's saves. Click a profile, then press Use selected. Double-click a row to switch instantly.";
            profilesSubtitle.Font = Theme.Small;
            profilesSubtitle.ForeColor = Theme.Muted;
            profilesSubtitle.BackColor = Color.Transparent;
            profilesSubtitle.AutoEllipsis = true;
            profilesSubtitle.SetBounds(2, 26, 430, 36);
            top.Controls.Add(profilesSubtitle);

            countPill = new Pill();
            countPill.SetState("0 PROFILES", Theme.Cyan, Theme.Tint(Theme.Cyan, 22), Theme.Cyan);
            countPill.SetBounds(560, 2, 120, 24);
            top.Controls.Add(countPill);
            top.Resize += delegate
            {
                countPill.Left = Math.Max(0, top.ClientSize.Width - countPill.Width - 2);
                profilesSubtitle.Width = Math.Max(200, top.ClientSize.Width - 140);
                if (profilesLaunchButton != null)
                    profilesLaunchButton.Left = Math.Max(0, top.ClientSize.Width - profilesLaunchButton.Width - 2);
            };

            newButton = MakeToolButton(top, "New profile", "New profile", 0, 66, 118, ButtonKind.Secondary, Theme.Cyan);
            importButton = MakeToolButton(top, "Import save", "Import save...", 124, 66, 118, ButtonKind.Primary, Theme.Cyan);
            duplicateButton = MakeToolButton(top, "Duplicate", "Duplicate", 248, 66, 98, ButtonKind.Secondary, Theme.Indigo);
            renameButton = MakeToolButton(top, "Rename", "Rename", 352, 66, 96, ButtonKind.Secondary, Theme.Violet);
            deleteButton = MakeToolButton(top, "Delete", "Delete", 454, 66, 80, ButtonKind.Danger, Theme.Red);
            purgeButton = MakeToolButton(top, "Purge deleted", "Purge deleted", 540, 66, 124, ButtonKind.Ghost, Theme.Amber);
            purgeButton.Visible = false;
            // Small shortcut to the Launch tab's main button: same handler, same
            // settings, launches the ACTIVE profile without changing tabs.
            profilesLaunchButton = MakeToolButton(top, "Launch", "Launch", 680, 66, 150, ButtonKind.Primary, Theme.Cyan);
            profilesLaunchButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            newButton.Glyph = "\uE710";
            importButton.Glyph = "\uE8B7";
            duplicateButton.Glyph = "\uE8C8";
            renameButton.Glyph = "\uE70F";
            deleteButton.Glyph = "\uE74D";
            purgeButton.Glyph = "\uE74D";
            profilesLaunchButton.Glyph = "\uE768";

            list = new ProfileListView();
            list.Dock = DockStyle.Fill;
            list.Columns.Add("Profile", 210);
            list.Columns.Add("In use", 84);
            list.Columns.Add("Saves", 96);
            list.Columns.Add("Storage", 104);
            list.Columns.Add("Size", 84);
            list.Columns.Add("Last story save", 220);
            list.Resize += delegate
            {
                int fixedWidth = 210 + 84 + 96 + 104 + 84;
                int last = list.ClientSize.Width - fixedWidth - 4;
                if (last > 140) list.Columns[5].Width = last;
            };
            layout.Controls.Add(list, 0, 1);
            profilesCard.Controls.Add(layout);
        }

        private static ModernButton MakeToolButton(Control parent, string text, string name, int x, int y, int w, ButtonKind kind, Color accent)
        {
            ModernButton b = new ModernButton();
            b.Text = text;
            b.Name = name;
            b.Kind = kind;
            b.Accent = accent;
            b.SetBounds(x, y, w, 42);
            b.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            parent.Controls.Add(b);
            return b;
        }

        // Active-profile summary at the top of the launch panel (same controls,
        // merged into one coherent panel instead of a separate crowded card).
        private void BuildActiveSection()
        {
            Label section = MakeSectionLabel("ACTIVE PROFILE", 20, 16);
            section.Width = 460;
            activeSectionLabel = section;
            activeBanner.Controls.Add(section);

            activeAvatar = new Avatar();
            activeAvatar.Text = "?";
            activeAvatar.Accent = Theme.Cyan;
            activeAvatar.SetBounds(18, 36, 64, 64);
            activeBanner.Controls.Add(activeAvatar);

            activeLabel = new Label();
            activeLabel.Text = "No active profile";
            activeLabel.Font = new Font("Segoe UI Semibold", 13f, FontStyle.Bold);
            activeLabel.ForeColor = Theme.Text;
            activeLabel.BackColor = Color.Transparent;
            activeLabel.AutoEllipsis = true;
            activeLabel.SetBounds(98, 38, 320, 30);
            activeBanner.Controls.Add(activeLabel);

            activePathLabel = new Label();
            activePathLabel.Text = "Choose a profile and press Use selected.";
            activePathLabel.Font = Theme.Small;
            activePathLabel.ForeColor = Theme.Muted;
            activePathLabel.BackColor = Color.Transparent;
            activePathLabel.AutoEllipsis = true;
            activePathLabel.SetBounds(98, 70, 320, 32);
            activeBanner.Controls.Add(activePathLabel);

            activeStatePill = new Pill();
            activeStatePill.SetState("NOT LINKED", Theme.Amber, Theme.Tint(Theme.Amber, 22), Theme.Amber);
            activeStatePill.SetBounds(18, 118, 120, 26);
            activeBanner.Controls.Add(activeStatePill);

            savesPill = new Pill();
            savesPill.SetState("SAVES -", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Faint);
            savesPill.SetBounds(18, 154, 150, 26);
            activeBanner.Controls.Add(savesPill);

            storagePill = new Pill();
            storagePill.SetState("STORAGE -", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Faint);
            storagePill.SetBounds(176, 154, 208, 26);
            activeBanner.Controls.Add(storagePill);

            activeSizeLabel = new Label();
            activeSizeLabel.Text = "";
            activeSizeLabel.Font = Theme.Small;
            activeSizeLabel.ForeColor = Theme.Muted;
            activeSizeLabel.BackColor = Color.Transparent;
            activeSizeLabel.AutoEllipsis = true;
            activeSizeLabel.SetBounds(18, 168, 364, 34);
            activeBanner.Controls.Add(activeSizeLabel);

            activeHint = new Label();
            activeHint.Text = "Switching repoints the runner data folder. Close the game first.";
            activeHint.Font = Theme.Small;
            activeHint.ForeColor = Theme.Faint;
            activeHint.BackColor = Color.Transparent;
            activeHint.SetBounds(18, 206, 364, 18);
            activeBanner.Controls.Add(activeHint);

            setActiveButton = new ModernButton();
            setActiveButton.Text = "Use selected profile";
            setActiveButton.Kind = ButtonKind.Primary;
            setActiveButton.Accent = Theme.Green;
            setActiveButton.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            activeBanner.Controls.Add(setActiveButton);

            openDataButton = new ModernButton();
            openDataButton.Text = "Open active save folder";
            openDataButton.Kind = ButtonKind.Ghost;
            openDataButton.Glyph = "\uE8B7";
            openDataButton.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            activeBanner.Controls.Add(openDataButton);

            activeDivider = new Panel();
            activeDivider.BackColor = Theme.BorderSoft;
            activeDivider.SetBounds(20, 344, 384, 1);
            activeDivider.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            activeBanner.Controls.Add(activeDivider);

            if (tips != null)
            {
                tips.SetToolTip(setActiveButton, "Use the selected profile");
                tips.SetToolTip(openDataButton, "Open the active profile folder");
            }
        }

        private void BuildSidebar()
        {
            sidebar = new Panel();
            sidebar.BackColor = Color.FromArgb(23, 26, 33);
            sidebar.SetBounds(0, 122, 124, 600);
            Controls.Add(sidebar);

            profilesNavButton = MakeSideButton("Profiles", "\uE77B", 16);
            profilesNavButton.Kind = ButtonKind.Primary;
            backupsButton = MakeSideButton("Backups", "\uE81C", 96);
            backupsButton.Kind = ButtonKind.Ghost; // filled only while the Backups page is showing
            backupsButton.Accent = Theme.Green;
            launchNavButton = MakeSideButton("Launch", "\uE768", 176);
            launchNavButton.Kind = ButtonKind.Ghost;
            portWatchNavButton = MakeSideButton("PortWatch", "\uE8AD", 256);
            portWatchNavButton.Kind = ButtonKind.Ghost;
            portWatchNavButton.Accent = Theme.Cyan;

            profilesNavButton.Click += delegate { ShowPage(false); };
            launchNavButton.Click += delegate { ShowPage(true); };
            portWatchNavButton.Click += delegate { ShowPageKind(PagePortWatch); };

            tips = new ToolTip();
            tips.InitialDelay = 1200;
            tips.AutomaticDelay = 1200;
            tips.ReshowDelay = 300;
            tips.SetToolTip(profilesNavButton, "Profiles - pick who is playing");
            tips.SetToolTip(backupsButton, "Backups - restore or upload saved copies");
            tips.SetToolTip(launchNavButton, "Launch settings for the next game session");
            tips.SetToolTip(portWatchNavButton, "PortWatch status and runner source checks");
            tips.SetToolTip(newButton, "Create a new empty profile");
            tips.SetToolTip(importButton, "Import a save folder into a new profile");
            tips.SetToolTip(duplicateButton, "Copy the selected profile");
            tips.SetToolTip(renameButton, "Rename the selected profile");
            tips.SetToolTip(deleteButton, "Permanently delete the selected profile");
            tips.SetToolTip(profilesLaunchButton, "Launch the game with the active profile, using your Launch settings");
            tips.SetToolTip(purgeButton, "Permanently remove hidden deleted-profile backups");
        }

        private ModernButton MakeSideButton(string text, string glyph, int y)
        {
            ModernButton b = new ModernButton();
            b.Text = text;
            b.Glyph = glyph;
            b.Font = Theme.SmallBold;
            b.AlignLeft = true;
            b.ForeColor = Color.FromArgb(199, 205, 216);
            b.SetBounds(12, y, 100, 56);
            b.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            sidebar.Controls.Add(b);
            return b;
        }

        private void BuildLaunchCard()
        {
            launchCard = new CardPanel();
            launchCard.Accent = Theme.Tint(Theme.Indigo, 190);
            launchCard.Padding = new Padding(0);
            launchCard.SetBounds(700, 426, RightColumnWidth, 290);
            launchPage.Controls.Add(launchCard);

            displayGroup = new CardPanel();
            displayGroup.Elevated = false;
            displayGroup.Radius = 12;
            launchCard.Controls.Add(displayGroup);
            perfGroup = new CardPanel();
            perfGroup.Elevated = false;
            perfGroup.Radius = 12;
            launchCard.Controls.Add(perfGroup);
            overlayGroup = new CardPanel();
            overlayGroup.Elevated = false;
            overlayGroup.Radius = 12;
            launchCard.Controls.Add(overlayGroup);
            activeGroup = new CardPanel();
            activeGroup.Elevated = false;
            activeGroup.Radius = 12;
            launchCard.Controls.Add(activeGroup);
            cacheGroup = new CardPanel();
            cacheGroup.Elevated = false;
            cacheGroup.Radius = 12;
            launchCard.Controls.Add(cacheGroup);

            launchActiveSection = MakeSectionLabel("PROFILE FOR NEXT LAUNCH", 16, 12);
            launchActiveSection.Width = 320;
            activeGroup.Controls.Add(launchActiveSection);

            launchActiveLabel = new Label();
            launchActiveLabel.Text = "No active profile";
            launchActiveLabel.Font = new Font("Segoe UI Semibold", 13f, FontStyle.Bold);
            launchActiveLabel.ForeColor = Theme.Text;
            launchActiveLabel.BackColor = Color.Transparent;
            launchActiveLabel.AutoEllipsis = true;
            launchActiveLabel.SetBounds(16, 34, 300, 26);
            activeGroup.Controls.Add(launchActiveLabel);

            launchActiveSub = new Label();
            launchActiveSub.Font = Theme.Small;
            launchActiveSub.ForeColor = Theme.Muted;
            launchActiveSub.BackColor = Color.Transparent;
            launchActiveSub.AutoEllipsis = true;
            launchActiveSub.SetBounds(16, 64, 300, 18);
            activeGroup.Controls.Add(launchActiveSub);

            launchChangeButton = new ModernButton();
            launchChangeButton.Text = "Change profile";
            launchChangeButton.Kind = ButtonKind.Secondary;
            launchChangeButton.SetBounds(16, 88, 160, 28);
            launchChangeButton.Click += delegate { ShowPage(false); };
            activeGroup.Controls.Add(launchChangeButton);

            Label title = MakeSectionLabel("LAUNCH", 18, 12);
            launchTitle = title;
            launchCard.Controls.Add(title);

            Label consoleLabel = MakeFieldLabel("Console", 18, 34);
            consoleFieldLabel = consoleLabel;
            displayGroup.Controls.Add(consoleLabel);

            consoleSeg = new SegmentedControl();
            consoleSeg.Items = new string[] { "Xbox Series X", "Xbox Series S" };
            consoleSeg.Accent = Theme.Cyan;
            consoleSeg.SetBounds(18, 52, 336, 34);
            consoleSeg.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            displayGroup.Controls.Add(consoleSeg);

            Label displayLabel = MakeFieldLabel("Start display mode", 18, 96);
            displayFieldLabel = displayLabel;
            displayGroup.Controls.Add(displayLabel);

            displaySeg = new SegmentedControl();
            displaySeg.Items = new string[] { "Windowed", "Fullscreen" };
            displaySeg.Accent = Theme.Violet;
            displaySeg.SetBounds(18, 114, 336, 34);
            displaySeg.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            displayGroup.Controls.Add(displaySeg);

            displayHintLabel = new Label();
            displayHintLabel.Text = "Fullscreen covers the whole monitor. Windowed keeps a resizable window.";
            displayHintLabel.Font = Theme.Small;
            displayHintLabel.ForeColor = Theme.Faint;
            displayHintLabel.BackColor = Color.Transparent;
            displayHintLabel.AutoEllipsis = true;
            displayHintLabel.SetBounds(18, 152, 336, 18);
            displayHintLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            displayGroup.Controls.Add(displayHintLabel);

            Label fgLabel = MakeFieldLabel("DLSS Frame Generation", 18, 154);
            frameGenFieldLabel = fgLabel;
            perfGroup.Controls.Add(fgLabel);

            frameGenSeg = new SegmentedControl();
            frameGenSeg.Items = new string[] { "Off", "x2", "x3", "x4" };
            frameGenSeg.Accent = Theme.Green;
            frameGenSeg.SetBounds(18, 172, 336, 30);
            frameGenSeg.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            perfGroup.Controls.Add(frameGenSeg);

            frameGenStatusLabel = new Label();
            frameGenStatusLabel.Text = "Off. The runner will use the normal frame rate.";
            frameGenStatusLabel.Font = Theme.Small;
            frameGenStatusLabel.ForeColor = Theme.Faint;
            frameGenStatusLabel.BackColor = Color.Transparent;
            frameGenStatusLabel.AutoEllipsis = true;
            frameGenStatusLabel.SetBounds(18, 206, 336, 18);
            frameGenStatusLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            perfGroup.Controls.Add(frameGenStatusLabel);

            // One-click automatic repair for component folders an UPDATE package
            // does not carry (bin\dlss, bin\fsr, bin\D3D12): restores them from
            // the previous-runner backup, or downloads the FULL package of the
            // installed version (checksum-verified) and extracts only what's missing.
            repairComponentsButton = new ModernButton();
            repairComponentsButton.Text = "Install DLSS files";
            repairComponentsButton.Kind = ButtonKind.Primary;
            repairComponentsButton.Accent = Theme.Green;
            repairComponentsButton.Glyph = "\uE896";
            repairComponentsButton.Font = Theme.SmallBold;
            repairComponentsButton.SetBounds(18, 228, 170, 26);
            repairComponentsButton.Visible = false;
            perfGroup.Controls.Add(repairComponentsButton);

            Label capLabel = MakeFieldLabel("FPS cap (max frames/sec)", 18, 178);
            fpsCapFieldLabel = capLabel;
            perfGroup.Controls.Add(capLabel);

            fpsCapSelect = new SelectControl();
            fpsCapSelect.Accent = Theme.Cyan;
            fpsCapSelect.Items = new string[] { "Default", "30", "40", "60", "72", "90", "120", "144", "165", "240" };
            fpsCapSelect.SetBounds(194, 174, 160, 30);
            fpsCapSelect.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            perfGroup.Controls.Add(fpsCapSelect);

            fpsToggle = new ToggleSwitch();
            fpsToggle.Text = "FPS counter";
            fpsToggle.Accent = Theme.Cyan;
            fpsToggle.SetBounds(18, 258, 160, 28);
            overlayGroup.Controls.Add(fpsToggle);

            hideMapCursorToggle = new ToggleSwitch();
            hideMapCursorToggle.Text = "Hide map cursor";
            hideMapCursorToggle.Accent = Theme.Cyan;
            hideMapCursorToggle.SetBounds(186, 258, 168, 28);
            overlayGroup.Controls.Add(hideMapCursorToggle);

            controllerPromptsToggle = new ToggleSwitch();
            controllerPromptsToggle.Text = "Controller prompts";
            controllerPromptsToggle.Accent = Theme.Cyan;
            controllerPromptsToggle.SetBounds(18, 290, 168, 28);
            overlayGroup.Controls.Add(controllerPromptsToggle);

            launchTip = new ToolTip();
            launchTip.InitialDelay = 1200;
            launchTip.AutomaticDelay = 1200;
            launchTip.ReshowDelay = 300;
            launchTip.SetToolTip(frameGenSeg,
                "DLSS Frame Generation (NVIDIA RTX 40/50). Needs DLSS upscaling.\n" +
                "x2 is the safest default. x3/x4 need the MFG unlocker/runtime.\n" +
                "This sets the frame-generation, upscaler and Reflex options.");
            launchTip.SetToolTip(repairComponentsButton,
                "Restore runner runtime files that are missing (DLSS, FSR, D3D12).\n" +
                "Uses your previous-runner backup if it has them, otherwise downloads\n" +
                "the FULL package of the installed runner version (SHA-256 verified)\n" +
                "and installs only the missing files. Nothing else changes.");
            launchTip.SetToolTip(fpsToggle,
                "Show The runner's one-line FPS counter in the upper-left corner:\n" +
                "frame rate, frame time and 1% low. Press F9 in game to\n" +
                "cycle small / medium / off.");
            launchTip.SetToolTip(hideMapCursorToggle,
                "Hide the world-map cursor and disable map mouse click / drag / zoom;\n" +
                "set a destination with a controller instead. On = cursor hidden.");
            launchTip.SetToolTip(controllerPromptsToggle,
                "Force Xbox button prompts. The game sometimes shows keyboard key-caps\n" +
                "even with a controller connected (especially after a fresh boot);\n" +
                "this keeps controller prompts on from launch. Keyboard still works.");
            launchTip.SetToolTip(fpsCapSelect,
                "Frame-rate cap. Default uses options.ini / 60.\n" +
                "Higher caps need more CPU/GPU; 60 is stable on this runner.");

            launchHint = new Label();
            launchHint.Text = "The FPS counter cycles with F9 in game. Settings apply on the next launch.";
            launchHint.Font = Theme.Small;
            launchHint.ForeColor = Theme.Faint;
            launchHint.BackColor = Color.Transparent;
            launchHint.SetBounds(18, 286, 336, 18);
            launchHint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            overlayGroup.Controls.Add(launchHint);

            // Runner cache card: per-class sizes, the stale tail left behind by
            // runner updates, and the guarded one-click cleanup (preview +
            // passcode). The actual scan/clean logic lives in CacheCare.
            cacheSectionLabel = MakeSectionLabel("RUNNER CACHE", 16, 12);
            cacheSectionLabel.Width = 300;
            cacheGroup.Controls.Add(cacheSectionLabel);

            cacheTotalPill = new Pill();
            cacheTotalPill.SetState("CACHE -", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Faint);
            cacheTotalPill.SetBounds(16, 10, 150, 24);
            cacheTotalPill.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            cacheGroup.Controls.Add(cacheTotalPill);

            cacheBreakdownLabel = new Label();
            cacheBreakdownLabel.Text = "Measuring the runner cache...";
            cacheBreakdownLabel.Font = Theme.Small;
            cacheBreakdownLabel.ForeColor = Theme.Muted;
            cacheBreakdownLabel.BackColor = Color.Transparent;
            cacheBreakdownLabel.AutoEllipsis = true;
            cacheBreakdownLabel.SetBounds(16, 38, 336, 18);
            cacheBreakdownLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            cacheGroup.Controls.Add(cacheBreakdownLabel);

            cacheStaleLabel = new Label();
            cacheStaleLabel.Text = "";
            cacheStaleLabel.Font = Theme.Small;
            cacheStaleLabel.ForeColor = Theme.Amber;
            cacheStaleLabel.BackColor = Color.Transparent;
            cacheStaleLabel.AutoEllipsis = true;
            cacheStaleLabel.SetBounds(16, 58, 336, 18);
            cacheStaleLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            cacheGroup.Controls.Add(cacheStaleLabel);

            cacheFreeLabel = new Label();
            cacheFreeLabel.Text = "";
            cacheFreeLabel.Font = Theme.Small;
            cacheFreeLabel.ForeColor = Theme.Faint;
            cacheFreeLabel.BackColor = Color.Transparent;
            cacheFreeLabel.AutoEllipsis = true;
            cacheFreeLabel.SetBounds(16, 78, 336, 18);
            cacheFreeLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            cacheGroup.Controls.Add(cacheFreeLabel);

            cleanCacheButton = new ModernButton();
            cleanCacheButton.Text = "Clean stale cache";
            cleanCacheButton.Kind = ButtonKind.Primary;
            cleanCacheButton.Accent = Theme.Cyan;
            cleanCacheButton.Glyph = "\uE74D";
            cleanCacheButton.Font = Theme.SmallBold;
            cleanCacheButton.SetBounds(16, 100, 170, 28);
            cleanCacheButton.Visible = false;
            cacheGroup.Controls.Add(cleanCacheButton);

            refreshCacheButton = new ModernButton();
            refreshCacheButton.Text = "Refresh";
            refreshCacheButton.Kind = ButtonKind.Secondary;
            refreshCacheButton.Glyph = "\uE72C";
            refreshCacheButton.Font = Theme.SmallBold;
            refreshCacheButton.SetBounds(194, 100, 100, 28);
            cacheGroup.Controls.Add(refreshCacheButton);

            openCacheButton = new ModernButton();
            openCacheButton.Text = "Open folder";
            openCacheButton.Kind = ButtonKind.Ghost;
            openCacheButton.Glyph = "\uE8B7";
            openCacheButton.Font = Theme.SmallBold;
            openCacheButton.SetBounds(302, 100, 120, 28);
            cacheGroup.Controls.Add(openCacheButton);

            launchButton = new ModernButton();
            launchButton.Text = "Launch game";
            launchButton.Kind = ButtonKind.Primary;
            launchButton.Accent = Theme.Cyan;
            launchButton.Glyph = "\uE768";
            launchButton.Font = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold);
            launchButton.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            launchCard.Controls.Add(launchButton);
        }

        private void BuildPortWatchCard()
        {
            portWatchCard = new CardPanel();
            portWatchCard.Accent = Theme.Tint(Theme.Cyan, 190);
            portWatchCard.Padding = new Padding(0);
            portWatchPage.Controls.Add(portWatchCard);

            Label title = MakeSectionLabel("PORTWATCH", 20, 18);
            title.Font = Theme.H3;
            title.ForeColor = Theme.Text;
            portWatchCard.Controls.Add(title);

            portWatchPill = new Pill();
            portWatchPill.SetState("CHECKING", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Muted);
            portWatchCard.Controls.Add(portWatchPill);

            portWatchUpdated = MakePortWatchLabel("Tracker: checking...", Theme.BodyBold, Theme.Text);
            portWatchCard.Controls.Add(portWatchUpdated);

            portWatchStats = MakePortWatchLabel("Tracked builds: -   News: -   Recent removals: -", Theme.Body, Theme.Muted);
            portWatchCard.Controls.Add(portWatchStats);

            portWatchSourcesLabel = MakeSectionLabel("RUNNER SOURCES", 20, 168);
            portWatchCard.Controls.Add(portWatchSourcesLabel);

            portWatchInstalledLabel = MakePortWatchLabel("Installed runner source: checking...", Theme.BodyBold, Theme.Text);
            portWatchCard.Controls.Add(portWatchInstalledLabel);

            portWatchInstalledDetail = MakePortWatchLabel("", Theme.Small, Theme.Muted);
            portWatchCard.Controls.Add(portWatchInstalledDetail);

            portWatchVodkaLabel = MakePortWatchLabel("VODKA source: checking...", Theme.BodyBold, Theme.Text);
            portWatchCard.Controls.Add(portWatchVodkaLabel);

            portWatchNote = MakePortWatchLabel("", Theme.Small, Theme.Amber);
            portWatchCard.Controls.Add(portWatchNote);

            portWatchHint = MakePortWatchLabel(
                "PortWatch reports live community build status and recent removals. It is a status page, not an update source.",
                Theme.Small, Theme.Faint);
            portWatchHint.AutoEllipsis = false;
            portWatchCard.Controls.Add(portWatchHint);

            openPortWatchButton = new ModernButton();
            openPortWatchButton.Text = "Open PortWatch";
            openPortWatchButton.Kind = ButtonKind.Primary;
            openPortWatchButton.Accent = Theme.Cyan;
            openPortWatchButton.Glyph = "\uE8A7";
            openPortWatchButton.Font = Theme.SmallBold;
            openPortWatchButton.Click += delegate { OpenExternalUrl(Runners.PortWatchUrl, "Open PortWatch"); };
            portWatchCard.Controls.Add(openPortWatchButton);

            refreshPortWatchButton = new ModernButton();
            refreshPortWatchButton.Text = "Refresh";
            refreshPortWatchButton.Kind = ButtonKind.Secondary;
            refreshPortWatchButton.Glyph = "\uE72C";
            refreshPortWatchButton.Font = Theme.SmallBold;
            refreshPortWatchButton.Click += delegate { RefreshPortWatch(true); };
            portWatchCard.Controls.Add(refreshPortWatchButton);

            openVodkaButton = new ModernButton();
            openVodkaButton.Text = "VODKA releases";
            openVodkaButton.Kind = ButtonKind.Ghost;
            openVodkaButton.Glyph = "\uE8A7";
            openVodkaButton.Font = Theme.SmallBold;
            openVodkaButton.Click += delegate { OpenExternalUrl(PortWatchProbe.VodkaReleasesUrl, "Open VODKA releases"); };
            portWatchCard.Controls.Add(openVodkaButton);

            if (tips != null)
            {
                tips.SetToolTip(openPortWatchButton, "Open https://portwatch-vi.xyz/ in your default browser");
                tips.SetToolTip(refreshPortWatchButton, "Check PortWatch and runner sources again");
                tips.SetToolTip(openVodkaButton, "Open https://github.com/skuza-oss/vodka/releases in your default browser");
            }
        }

        private static Label MakePortWatchLabel(string text, Font font, Color color)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = font;
            l.ForeColor = color;
            l.BackColor = Color.Transparent;
            l.AutoEllipsis = true;
            return l;
        }

        private static Label MakeSectionLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Theme.SmallBold;
            l.ForeColor = Theme.Faint;
            l.BackColor = Color.Transparent;
            l.SetBounds(x, y, 220, 18);
            return l;
        }

        private static Label MakeFieldLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Theme.SmallBold;
            l.ForeColor = Theme.Muted;
            l.BackColor = Color.Transparent;
            l.SetBounds(x, y, 240, 18);
            return l;
        }

        private void BuildStatusBar()
        {
            runnerRow = new Panel();
            runnerRow.BackColor = Color.Transparent;
            runnerRow.SetBounds(24, 700, 700, 42);
            runnerRow.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            Controls.Add(runnerRow);

            Label runnerLabel = new Label();
            runnerLabel.Text = "Runner folder:";
            runnerLabel.Font = Theme.Small;
            runnerLabel.ForeColor = Theme.Faint;
            runnerLabel.BackColor = Color.Transparent;
            runnerLabel.SetBounds(0, 0, 180, 16);
            runnerRow.Controls.Add(runnerLabel);

            runnerBox = new ModernTextBox();
            runnerBox.SetBounds(188, 3, 440, 36);
            runnerBox.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            runnerRow.Controls.Add(runnerBox);

            browseRunnerButton = new ModernButton();
            browseRunnerButton.Text = "Browse...";
            browseRunnerButton.Kind = ButtonKind.Ghost;
            browseRunnerButton.Glyph = "\uE838";
            browseRunnerButton.SetBounds(636, 3, 96, 36);
            browseRunnerButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            runnerRow.Controls.Add(browseRunnerButton);

            if (tips != null)
            {
                tips.SetToolTip(runnerBox, "Folder that contains the runner executable. Paste a path and press Enter, or use Browse.");
                tips.SetToolTip(browseRunnerButton, "Choose the runner folder");
            }

            runnerStatusLabel = new Label();
            runnerStatusLabel.Text = "checking...";
            runnerStatusLabel.Font = Theme.Small;
            runnerStatusLabel.ForeColor = Theme.Muted;
            runnerStatusLabel.BackColor = Color.Transparent;
            runnerStatusLabel.AutoEllipsis = true;
            runnerStatusLabel.SetBounds(0, 18, 180, 18);
            runnerRow.Controls.Add(runnerStatusLabel);

            statusBar = new LiveStatusBar();
            statusBar.SetBounds(0, ClientSize.Height - StatusHeight, ClientSize.Width, StatusHeight);
            Controls.Add(statusBar);
        }

        private const int PageProfiles = 0;
        private const int PageLaunch = 1;
        private const int PageBackups = 2;
        private const int PagePortWatch = 3;

        private void ShowPage(bool launch)
        {
            ShowPageKind(launch ? PageLaunch : PageProfiles);
        }

        /// <summary>One card at a time (Profiles / Backups / Launch / PortWatch), nav buttons act
        /// like ordinary page switches: the current page's button is filled.</summary>
        private void ShowPageKind(int kind)
        {
            if (profilesPage == null || launchPage == null) return;
            profilesPage.Visible = kind == PageProfiles;
            launchPage.Visible = kind == PageLaunch;
            if (backupsPage != null) backupsPage.Visible = kind == PageBackups;
            if (portWatchPage != null) portWatchPage.Visible = kind == PagePortWatch;
            if (profilesNavButton != null)
                profilesNavButton.Kind = kind == PageProfiles ? ButtonKind.Primary : ButtonKind.Ghost;
            if (launchNavButton != null)
                launchNavButton.Kind = kind == PageLaunch ? ButtonKind.Primary : ButtonKind.Ghost;
            if (backupsButton != null)
                backupsButton.Kind = kind == PageBackups ? ButtonKind.Primary : ButtonKind.Ghost;
            if (portWatchNavButton != null)
                portWatchNavButton.Kind = kind == PagePortWatch ? ButtonKind.Primary : ButtonKind.Ghost;
            if (kind == PageLaunch) RefreshCacheScan();
            if (kind == PagePortWatch && !portWatchLoaded) RefreshPortWatch(true);
        }

        /// <summary>Creates the Backups card content once (embedded, borderless) and
        /// reuses it for every visit, so its lists, cloud state and timers persist
        /// exactly like the Profiles and Launch pages do.</summary>
        private void EnsureBackupsView(string name)
        {
            if (backupsView != null) return;
            backupsView = new BackupsDialog(this, manager, config, name, delegate
            {
                RefreshProfiles(null);
                RefreshLiveState();
            });
            backupsView.TopLevel = false;
            backupsView.FormBorderStyle = FormBorderStyle.None;
            backupsView.Dock = DockStyle.Fill;
            backupsView.CloseRequested = delegate { ShowPageKind(PageProfiles); };
            backupsPage.Controls.Add(backupsView);
            backupsView.Show();
        }

        /// <summary>Switches the main card to Backups, aimed at the given profile.</summary>
        private void ShowBackupsPage(string name)
        {
            EnsureBackupsView(name);
            ShowPageKind(PageBackups);
            backupsView.ShowForProfile(name);
        }

        private void LayoutShell()
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int bodyTop = 122;
            int bodyBottom = h - StatusHeight - 60;
            int pageH = Math.Max(180, bodyBottom - bodyTop);
            int pageW = Math.Max(300, w - 132 - 24);

            statusBar.SetBounds(0, h - StatusHeight, w, StatusHeight);
            if (sidebar != null) sidebar.SetBounds(0, bodyTop, 124, pageH);
            if (profilesPage != null) profilesPage.SetBounds(132, bodyTop, pageW, pageH);
            if (launchPage != null) launchPage.SetBounds(132, bodyTop, pageW, pageH);
            if (backupsPage != null) backupsPage.SetBounds(132, bodyTop, pageW, pageH);
            if (portWatchPage != null) portWatchPage.SetBounds(132, bodyTop, pageW, pageH);

            bool compact = pageH < 620;
            int bannerH = compact ? 164 : 206;
            if (activeBanner != null) activeBanner.SetBounds(0, 0, pageW, bannerH);
            profilesCard.SetBounds(0, bannerH + 12, pageW, Math.Max(120, pageH - bannerH - 12));

            int iw = pageW - 40;
            if (activeDivider != null) activeDivider.Visible = false;
            if (compact)
            {
                activeAvatar.SetBounds(20, 36, 48, 48);
                activeLabel.SetBounds(80, 38, Math.Max(120, iw - 270), 26);
                activePathLabel.SetBounds(80, 66, Math.Max(120, iw - 270), 28);
                activeStatePill.SetBounds(20, 94, 110, 24);
                savesPill.SetBounds(138, 94, 130, 24);
                storagePill.SetBounds(274, 94, 190, 24);
                activeSizeLabel.SetBounds(20, 124, iw, 34);
                activeHint.Visible = false;
                setActiveButton.SetBounds(pageW - 230, 38, 210, 36);
                if (activeSectionLabel != null) activeSectionLabel.Width = Math.Max(200, iw - 240);
                openDataButton.SetBounds(pageW - 230, 80, 210, 30);
            }
            else
            {
                activeAvatar.SetBounds(20, 42, 64, 64);
                activeLabel.SetBounds(100, 44, Math.Max(160, iw - 290), 30);
                activePathLabel.SetBounds(100, 76, Math.Max(160, iw - 290), 32);
                activeStatePill.SetBounds(20, 112, 120, 26);
                savesPill.SetBounds(148, 112, 150, 26);
                storagePill.SetBounds(304, 112, 208, 26);
                activeSizeLabel.SetBounds(20, 146, iw, 34);
                activeHint.Visible = true;
                activeHint.SetBounds(20, 182, iw, 18);
                if (activeSectionLabel != null) activeSectionLabel.Width = Math.Max(200, iw - 240);
                setActiveButton.SetBounds(pageW - 230, 44, 210, 40);
                openDataButton.SetBounds(pageW - 230, 92, 210, 34);
            }
            if (profilesNavButton != null) profilesNavButton.SetBounds(12, 16, 100, 56);
            if (backupsButton != null) backupsButton.SetBounds(12, 96, 100, 56);
            if (launchNavButton != null) launchNavButton.SetBounds(12, 176, 100, 56);
            if (portWatchNavButton != null) portWatchNavButton.SetBounds(12, 256, 100, 56);

            launchCard.SetBounds(0, 0, pageW, pageH);
            int lw = pageW - 40;
            if (!compact && pageW >= 900)
            {
                int lw2 = (lw - 16) / 2;
                int x2 = 20 + lw2 + 16;
                launchTitle.SetBounds(20, 16, 220, 18);
                int cacheY = 44 + 176 + 12;
                int row2Y = cacheY + 140 + 12;
                displayGroup.SetBounds(20, 44, lw2, 176);
                perfGroup.SetBounds(x2, 44, lw2, 176);
                cacheGroup.Visible = true;
                cacheGroup.SetBounds(20, cacheY, lw, 140);
                overlayGroup.SetBounds(20, row2Y, lw2, 150);
                activeGroup.SetBounds(x2, row2Y, lw2, 150);
                launchActiveSection.SetBounds(16, 12, lw2 - 32, 18);
                launchActiveLabel.SetBounds(16, 34, lw2 - 32, 26);
                launchActiveSub.SetBounds(16, 64, lw2 - 32, 18);
                launchChangeButton.SetBounds(16, 88, 160, 28);
                consoleFieldLabel.SetBounds(16, 12, 240, 18);
                consoleSeg.SetBounds(16, 34, lw2 - 32, 34);
                displayFieldLabel.SetBounds(16, 82, 240, 18);
                displaySeg.SetBounds(16, 102, lw2 - 32, 34);
                displayHintLabel.SetBounds(16, 142, lw2 - 32, 18);
                frameGenFieldLabel.SetBounds(16, 12, 240, 18);
                frameGenSeg.SetBounds(16, 34, lw2 - 32, 34);
                frameGenStatusLabel.SetBounds(16, 74, Math.Max(120, lw2 - 210), 16);
                repairComponentsButton.SetBounds(lw2 - 186, 72, 170, 22);
                fpsCapFieldLabel.SetBounds(16, 104, 240, 18);
                fpsCapSelect.SetBounds(16, 124, lw2 - 32, 34);
                fpsToggle.SetBounds(16, 12, lw2 - 32, 32);
                hideMapCursorToggle.SetBounds(16, 48, lw2 - 32, 32);
                controllerPromptsToggle.SetBounds(16, 84, lw2 - 32, 32);
                launchHint.SetBounds(16, 122, lw2 - 32, 18);
                launchHint.Visible = true;
            }
            else
            {
                launchTitle.SetBounds(20, 16, 220, 18);
                displayGroup.SetBounds(20, 44, lw, 150);
                perfGroup.SetBounds(20, 206, lw, 168);
                int halfW = (lw - 16) / 2;
                // The cache card joins the stacked layout only when the page is
                // tall enough that the bottom row still clears the Launch
                // button; on a short window it steps aside entirely.
                int cacheY2 = 386;
                int maxCacheH = (pageH - 64 - 12 - 118) - cacheY2 - 12;
                bool showCache = maxCacheH >= 100;
                int cacheH2 = showCache ? Math.Min(140, maxCacheH) : 0;
                int rowY = showCache ? cacheY2 + cacheH2 + 12 : cacheY2;
                cacheGroup.Visible = showCache;
                if (showCache) cacheGroup.SetBounds(20, cacheY2, lw, cacheH2);
                overlayGroup.SetBounds(20, rowY, halfW, 118);
                activeGroup.SetBounds(20 + halfW + 16, rowY, halfW, 118);
                launchActiveSection.SetBounds(16, 12, halfW - 32, 18);
                launchActiveLabel.SetBounds(16, 34, halfW - 32, 26);
                launchActiveSub.SetBounds(16, 64, halfW - 32, 18);
                launchChangeButton.SetBounds(16, 86, 150, 26);
                consoleFieldLabel.SetBounds(16, 12, 240, 18);
                consoleSeg.SetBounds(16, 34, lw - 32, 32);
                displayFieldLabel.SetBounds(16, 78, 240, 18);
                displaySeg.SetBounds(16, 98, lw - 32, 32);
                displayHintLabel.SetBounds(16, 132, lw - 32, 16);
                frameGenFieldLabel.SetBounds(16, 12, 240, 18);
                frameGenSeg.SetBounds(16, 34, lw - 32, 32);
                frameGenStatusLabel.SetBounds(16, 72, Math.Max(120, lw - 210), 16);
                repairComponentsButton.SetBounds(lw - 186, 70, 170, 22);
                fpsCapFieldLabel.SetBounds(16, 96, 240, 18);
                fpsCapSelect.SetBounds(16, 116, lw - 32, 32);
                fpsToggle.SetBounds(16, 8, halfW - 32, 26);
                hideMapCursorToggle.SetBounds(16, 38, halfW - 32, 26);
                controllerPromptsToggle.SetBounds(16, 68, halfW - 32, 26);
                launchHint.SetBounds(16, 98, halfW - 32, 18);
                launchHint.Visible = pageH >= 560;
            }
            if (cacheGroup != null && cacheSectionLabel != null)
            {
                int cw = Math.Max(200, cacheGroup.Width - 32);
                cacheSectionLabel.SetBounds(16, 12, Math.Max(140, cw - 200), 18);
                int pillW = Math.Min(240, Math.Max(110, cacheTotalPill.PreferredWidth()));
                cacheTotalPill.SetBounds(16 + cw - pillW, 10, pillW, 24);
                cacheBreakdownLabel.SetBounds(16, 38, cw, 18);
                cacheStaleLabel.SetBounds(16, 58, cw, 18);
                cacheFreeLabel.SetBounds(16, 78, cw, 18);
                cleanCacheButton.SetBounds(16, 100, 170, 28);
                refreshCacheButton.SetBounds(194, 100, 100, 28);
                openCacheButton.SetBounds(302, 100, 120, 28);
            }
            launchButton.SetBounds(20, pageH - 64, pageW - 40, 48);

            LayoutPortWatchCard(pageW, pageH);
            LayoutHeader();
            LayoutRunnerRow(h);
        }

        private void LayoutPortWatchCard(int pageW, int pageH)
        {
            if (portWatchCard == null) return;
            portWatchCard.SetBounds(0, 0, pageW, pageH);
            int cw = Math.Max(200, pageW - 40);
            bool wide = cw >= 700 && pageH >= 480;
            int colW = wide ? (cw - 20) / 2 : cw;

            portWatchPill.Width = Math.Min(220, Math.Max(110, portWatchPill.PreferredWidth()));
            portWatchPill.SetBounds(20 + cw - portWatchPill.Width, 15, portWatchPill.Width, 24);

            if (wide)
            {
                portWatchUpdated.SetBounds(20, 62, colW, 24);
                portWatchStats.SetBounds(20, 92, colW, 22);
                portWatchNote.SetBounds(20, 122, colW, 46);
                portWatchSourcesLabel.SetBounds(40 + colW, 56, colW, 18);
                portWatchInstalledLabel.SetBounds(40 + colW, 82, colW, 22);
                portWatchInstalledDetail.SetBounds(40 + colW, 108, colW, 20);
                portWatchVodkaLabel.SetBounds(40 + colW, 136, colW, 22);
            }
            else
            {
                portWatchUpdated.SetBounds(20, 58, cw, 22);
                portWatchStats.SetBounds(20, 84, cw, 20);
                portWatchNote.SetBounds(20, 110, cw, 40);
                portWatchSourcesLabel.SetBounds(20, 160, cw, 18);
                portWatchInstalledLabel.SetBounds(20, 184, cw, 22);
                portWatchInstalledDetail.SetBounds(20, 208, cw, 20);
                portWatchVodkaLabel.SetBounds(20, 234, cw, 22);
            }

            int buttonY = Math.Max(wide ? 240 : 280, pageH - 118);
            portWatchHint.SetBounds(20, buttonY - 44, cw, 34);
            openPortWatchButton.SetBounds(20, buttonY, 176, 36);
            refreshPortWatchButton.SetBounds(204, buttonY, 120, 36);
            openVodkaButton.SetBounds(332, buttonY, 160, 36);
        }

        private void LayoutRunnerRow(int h)
        {
            if (runnerRow == null) return;
            runnerRow.SetBounds(132, h - StatusHeight - 48, Math.Max(300, profilesCard.Width), 42);
            if (runnerRow.Controls.Count < 4) return;
            Control label = runnerRow.Controls[0];
            Control box = runnerRow.Controls[1];
            Control browse = runnerRow.Controls[2];
            Control status = runnerRow.Controls[3];
            label.SetBounds(0, 2, 176, 16);
            status.SetBounds(0, 22, 176, 16);
            browse.SetBounds(runnerRow.Width - 96, 3, 96, 36);
            box.SetBounds(184, 3, Math.Max(60, runnerRow.Width - 184 - 104), 36);
        }

        private void LayoutHeader()
        {
            int right = ClientSize.Width - 26;
            activeHeaderPill.Width = Math.Min(240, Math.Max(110, activeHeaderPill.PreferredWidth()));
            activeHeaderPill.SetBounds(right - activeHeaderPill.Width, 44, activeHeaderPill.Width, 24);
            right -= activeHeaderPill.Width + 10;

            gamePill.Width = Math.Min(200, Math.Max(96, gamePill.PreferredWidth()));
            gamePill.SetBounds(right - gamePill.Width, 44, gamePill.Width, 24);
            right -= gamePill.Width + 10;

            if (toolPillOn)
            {
                toolPill.Width = Math.Min(240, Math.Max(120, toolPill.PreferredWidth()));
                toolPill.SetBounds(right - toolPill.Width, 44, toolPill.Width, 24);
            }

            if (runnerPill != null && runnerPill.Visible)
            {
                int rw = Math.Min(320, Math.Max(120, runnerPill.PreferredWidth()));
                int rx = ClientSize.Width - 26 - rw;
                runnerPill.SetBounds(rx, 74, rw, 24);

                int bx = rx - 8;
                if (installUpdateButton != null && installUpdateButton.Visible)
                {
                    installUpdateButton.SetBounds(bx - 124, 72, 124, 32);
                    bx -= 124 + 8;
                }
                if (checkUpdateButton != null && checkUpdateButton.Visible)
                {
                    checkUpdateButton.SetBounds(bx - 104, 72, 104, 32);
                    bx -= 104 + 8;
                }
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(this);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (profilesCard != null) LayoutShell();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                Theme.BgTop, Theme.Bg, 90f))
                g.FillRectangle(br, ClientRectangle);

            using (SolidBrush glow = new SolidBrush(Theme.Tint(Theme.Cyan, 16)))
                g.FillEllipse(glow, ClientSize.Width - 420, -180, 620, 420);
            using (SolidBrush glow = new SolidBrush(Theme.Tint(Theme.Indigo, 14)))
                g.FillEllipse(glow, -220, ClientSize.Height - 320, 620, 460);

            using (LinearGradientBrush strip = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), 4), Theme.Cyan, Theme.Violet, 0f))
                g.FillRectangle(strip, new Rectangle(0, 0, Width, 4));

            base.OnPaint(e);
        }
    }
}
