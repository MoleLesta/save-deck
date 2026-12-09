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
        private ModernButton privateButton;
        private ModernButton purgeButton;
        private ProfileListView list;

        private Panel sidebar;
        private Panel profilesPage;
        private Panel launchPage;
        private CardPanel activeBanner;
        private Panel activeDivider;
        private ModernButton profilesNavButton;
        private ModernButton launchNavButton;
        private ToolTip tips;
        private Avatar activeAvatar;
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
        private Label launchTitle;
        private Label consoleFieldLabel;
        private Label displayFieldLabel;
        private Label frameGenFieldLabel;
        private Label fpsCapFieldLabel;
        private SegmentedControl consoleSeg;
        private SegmentedControl displaySeg;
        private SegmentedControl frameGenSeg;
        private Label frameGenStatusLabel;
        private SelectControl fpsCapSelect;
        private ToggleSwitch fpsToggle;
        private ToggleSwitch mapMouseToggle;
        private ToolTip launchTip;
        private Label launchHint;
        private ModernButton launchButton;

        private LiveStatusBar statusBar;
        private Timer liveTimer;
        private int syncTicks;

        private Panel runnerRow;
        private ModernTextBox runnerBox;
        private ModernButton browseRunnerButton;
        private Label runnerStatusLabel;

        public MainForm()
        {
            config = AppConfig.Load(AppPaths.ConfigFile);
            manager = new Manager(config);

            BuildShell();
            BuildProfilesCard();
            BuildSidebar();
            BuildActiveSection();
            BuildLaunchCard();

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
                CheckRunnerUpdates();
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
            subtitleLabel.Text = "Save profiles, clean imports and instant switching";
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
            profilesTitle.Text = "Save profiles";
            profilesTitle.Font = Theme.H2;
            profilesTitle.ForeColor = Theme.Text;
            profilesTitle.BackColor = Color.Transparent;
            profilesTitle.SetBounds(2, 0, 260, 26);
            top.Controls.Add(profilesTitle);

            profilesSubtitle = new Label();
            profilesSubtitle.Text = "One profile = one person's saves. Switching is instant; no copying.";
            profilesSubtitle.Font = Theme.Small;
            profilesSubtitle.ForeColor = Theme.Muted;
            profilesSubtitle.BackColor = Color.Transparent;
            profilesSubtitle.SetBounds(2, 26, 430, 20);
            top.Controls.Add(profilesSubtitle);

            countPill = new Pill();
            countPill.SetState("0 PROFILES", Theme.Cyan, Theme.Tint(Theme.Cyan, 22), Theme.Cyan);
            countPill.SetBounds(560, 2, 120, 24);
            top.Controls.Add(countPill);
            top.Resize += delegate { countPill.Left = Math.Max(0, top.ClientSize.Width - countPill.Width - 2); };

            newButton = MakeToolButton(top, "New", "New", 0, 66, 64, ButtonKind.Secondary, Theme.Cyan);
            importButton = MakeToolButton(top, "Import folder", "Import folder...", 70, 66, 128, ButtonKind.Primary, Theme.Cyan);
            duplicateButton = MakeToolButton(top, "Duplicate", "Duplicate", 204, 66, 98, ButtonKind.Secondary, Theme.Indigo);
            renameButton = MakeToolButton(top, "Rename", "Rename", 308, 66, 84, ButtonKind.Secondary, Theme.Violet);
            deleteButton = MakeToolButton(top, "Delete", "Delete", 398, 66, 78, ButtonKind.Danger, Theme.Red);
            privateButton = MakeToolButton(top, "Make private", "Make private", 482, 66, 124, ButtonKind.Ghost, Theme.Violet);
            purgeButton = MakeToolButton(top, "Clean deleted", "Clean deleted", 612, 66, 116, ButtonKind.Ghost, Theme.Amber);
            purgeButton.Visible = false;
            newButton.Glyph = "\uE710";
            importButton.Glyph = "\uE8B7";
            duplicateButton.Glyph = "\uE8C8";
            renameButton.Glyph = "\uE70F";
            deleteButton.Glyph = "\uE74D";
            privateButton.Glyph = "\uE72E";
            purgeButton.Glyph = "\uE74D";

            list = new ProfileListView();
            list.Dock = DockStyle.Fill;
            list.Columns.Add("Profile", 170);
            list.Columns.Add("Active", 72);
            list.Columns.Add("Saves", 72);
            list.Columns.Add("Storage", 84);
            list.Columns.Add("Size", 64);
            list.Columns.Add("Newest story save", 220);
            list.Resize += delegate
            {
                int fixedWidth = 170 + 72 + 72 + 84 + 64;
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
            backupsButton = MakeSideButton("Backups", "\uE81C", 96);
            backupsButton.Kind = ButtonKind.Primary;
            backupsButton.Accent = Theme.Cyan;
            launchNavButton = MakeSideButton("Launch", "\uE768", 176);

            profilesNavButton.Click += delegate { ShowPage(false); };
            launchNavButton.Click += delegate { ShowPage(true); };

            tips = new ToolTip();
            tips.InitialDelay = 1200;
            tips.AutomaticDelay = 1200;
            tips.ReshowDelay = 300;
            tips.SetToolTip(profilesNavButton, "Profiles - choose who is playing");
            tips.SetToolTip(backupsButton, "Backups - restore or upload your copies");
            tips.SetToolTip(launchNavButton, "Launch - scroll to the launch button");
            tips.SetToolTip(newButton, "Create a new empty profile");
            tips.SetToolTip(importButton, "Import a save folder into a new profile");
            tips.SetToolTip(duplicateButton, "Copy the selected profile");
            tips.SetToolTip(renameButton, "Rename the selected profile");
            tips.SetToolTip(deleteButton, "Permanently delete the selected profile");
            tips.SetToolTip(privateButton, "Copy linked files into this profile so it becomes independent");
            tips.SetToolTip(purgeButton, "Remove hidden deleted profiles for good");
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

            Label capLabel = MakeFieldLabel("FPS cap", 18, 178);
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
            fpsToggle.Accent = Theme.Green;
            fpsToggle.SetBounds(18, 258, 160, 28);
            overlayGroup.Controls.Add(fpsToggle);

            mapMouseToggle = new ToggleSwitch();
            mapMouseToggle.Text = "Map mouse";
            mapMouseToggle.Accent = Theme.Cyan;
            mapMouseToggle.SetBounds(186, 258, 168, 28);
            overlayGroup.Controls.Add(mapMouseToggle);

            launchTip = new ToolTip();
            launchTip.InitialDelay = 1200;
            launchTip.AutomaticDelay = 1200;
            launchTip.ReshowDelay = 300;
            launchTip.SetToolTip(frameGenSeg,
                "DLSS Frame Generation (NVIDIA RTX 40/50). Needs DLSS upscaling.\n" +
                "x2 is the safest default. x3/x4 need the MFG unlocker/runtime.\n" +
                "This sets the frame-generation, upscaler and Reflex options.");
            launchTip.SetToolTip(fpsToggle,
                "Show The runner's one-line FPS counter in the upper-left corner:\n" +
                "frame rate, frame time and 1% low. Press F9 in game to\n" +
                "cycle small / medium / off.");
            launchTip.SetToolTip(mapMouseToggle,
                "World-map mouse and its cursor. Off hides the map cursor and disables\n" +
                "map click / drag / zoom; set a destination with a controller instead.");
            launchTip.SetToolTip(fpsCapSelect,
                "Frame-rate cap. Default uses options.ini / 60.\n" +
                "Higher caps need more CPU/GPU; 60 is stable on this runner.");

            launchHint = new Label();
            launchHint.Text = "Fullscreen covers the monitor. Windowed keeps a resizable window.";
            launchHint.Font = Theme.Small;
            launchHint.ForeColor = Theme.Faint;
            launchHint.BackColor = Color.Transparent;
            launchHint.SetBounds(18, 286, 336, 18);
            launchHint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            overlayGroup.Controls.Add(launchHint);

            launchButton = new ModernButton();
            launchButton.Text = "Launch game";
            launchButton.Kind = ButtonKind.Primary;
            launchButton.Accent = Theme.Cyan;
            launchButton.Glyph = "\uE768";
            launchButton.Font = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold);
            launchButton.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            launchCard.Controls.Add(launchButton);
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
            runnerLabel.Text = "runner folder";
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

            runnerStatusLabel = new Label();
            runnerStatusLabel.Text = "Runner: checking...";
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

        private void ShowPage(bool launch)
        {
            if (profilesPage == null || launchPage == null) return;
            profilesPage.Visible = !launch;
            launchPage.Visible = launch;
            if (profilesNavButton != null)
                profilesNavButton.Kind = launch ? ButtonKind.Secondary : ButtonKind.Primary;
            if (launchNavButton != null)
                launchNavButton.Kind = launch ? ButtonKind.Primary : ButtonKind.Secondary;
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

            bool compact = pageH < 620;
            int bannerH = compact ? 164 : 184;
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
                activeHint.Visible = false;
                setActiveButton.SetBounds(pageW - 230, 44, 210, 40);
                openDataButton.SetBounds(pageW - 230, 92, 210, 34);
            }
            if (profilesNavButton != null) profilesNavButton.SetBounds(12, 16, 100, 56);
            if (backupsButton != null) backupsButton.SetBounds(12, 96, 100, 56);
            if (launchNavButton != null) launchNavButton.SetBounds(12, 176, 100, 56);

            launchCard.SetBounds(0, 0, pageW, pageH);
            int lw = pageW - 40;
            if (!compact && pageW >= 900)
            {
                int lw2 = (lw - 16) / 2;
                int x2 = 20 + lw2 + 16;
                launchTitle.SetBounds(20, 16, 220, 18);
                displayGroup.SetBounds(20, 44, lw2, 164);
                perfGroup.SetBounds(x2, 44, lw2, 164);
                overlayGroup.SetBounds(20, 224, lw2, 124);
                consoleFieldLabel.SetBounds(16, 12, 240, 18);
                consoleSeg.SetBounds(16, 34, lw2 - 32, 34);
                displayFieldLabel.SetBounds(16, 82, 240, 18);
                displaySeg.SetBounds(16, 102, lw2 - 32, 34);
                frameGenFieldLabel.SetBounds(16, 12, 240, 18);
                frameGenSeg.SetBounds(16, 34, lw2 - 32, 34);
                frameGenStatusLabel.SetBounds(16, 74, lw2 - 32, 16);
                fpsCapFieldLabel.SetBounds(16, 104, 150, 18);
                fpsCapSelect.SetBounds(16, 124, lw2 - 32, 34);
                fpsToggle.SetBounds(16, 14, lw2 - 32, 32);
                mapMouseToggle.SetBounds(16, 54, lw2 - 32, 32);
                launchHint.SetBounds(16, 94, lw2 - 32, 18);
                launchHint.Visible = true;
            }
            else
            {
                launchTitle.SetBounds(20, 16, 220, 18);
                displayGroup.SetBounds(20, 44, lw, 150);
                perfGroup.SetBounds(20, 206, lw, 168);
                overlayGroup.SetBounds(20, 386, lw, 96);
                consoleFieldLabel.SetBounds(16, 12, 240, 18);
                consoleSeg.SetBounds(16, 34, lw - 32, 32);
                displayFieldLabel.SetBounds(16, 78, 240, 18);
                displaySeg.SetBounds(16, 98, lw - 32, 32);
                frameGenFieldLabel.SetBounds(16, 12, 240, 18);
                frameGenSeg.SetBounds(16, 34, lw - 32, 32);
                frameGenStatusLabel.SetBounds(16, 72, lw - 32, 16);
                fpsCapFieldLabel.SetBounds(16, 96, 150, 18);
                fpsCapSelect.SetBounds(16, 116, lw - 32, 32);
                fpsToggle.SetBounds(16, 14, (lw - 40) / 2, 30);
                mapMouseToggle.SetBounds(16 + (lw - 40) / 2 + 8, 14, (lw - 40) / 2, 30);
                launchHint.SetBounds(16, 54, lw - 32, 18);
                launchHint.Visible = pageH >= 560;
            }
            launchButton.SetBounds(20, pageH - 64, pageW - 40, 48);

            LayoutHeader();
            LayoutRunnerRow(h);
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
            label.SetBounds(0, 0, 180, 16);
            status.SetBounds(0, 18, 180, 18);
            browse.SetBounds(runnerRow.Width - 96, 3, 96, 36);
            box.SetBounds(188, 3, Math.Max(60, runnerRow.Width - 188 - 104), 36);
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
