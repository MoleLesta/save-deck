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
        private const int ActiveCardHeight = 320;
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

        private CardPanel activeCard;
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
            BuildActiveCard();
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
            MinimumSize = new Size(1040, 700);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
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
            Controls.Add(profilesCard);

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

        private void BuildActiveCard()
        {
            activeCard = new CardPanel();
            activeCard.Accent = Theme.Tint(Theme.Green, 190);
            activeCard.Padding = new Padding(0);
            activeCard.SetBounds(700, 100, RightColumnWidth, ActiveCardHeight);
            Controls.Add(activeCard);

            Label section = MakeSectionLabel("ACTIVE PROFILE", 18, 12);
            activeCard.Controls.Add(section);

            activeAvatar = new Avatar();
            activeAvatar.Text = "?";
            activeAvatar.Accent = Theme.Cyan;
            activeAvatar.SetBounds(18, 36, 64, 64);
            activeCard.Controls.Add(activeAvatar);

            activeLabel = new Label();
            activeLabel.Text = "No active profile";
            activeLabel.Font = new Font("Segoe UI Semibold", 13f, FontStyle.Bold);
            activeLabel.ForeColor = Theme.Text;
            activeLabel.BackColor = Color.Transparent;
            activeLabel.AutoEllipsis = true;
            activeLabel.SetBounds(98, 38, 320, 30);
            activeCard.Controls.Add(activeLabel);

            activePathLabel = new Label();
            activePathLabel.Text = "Choose a profile and press Use selected.";
            activePathLabel.Font = Theme.Small;
            activePathLabel.ForeColor = Theme.Muted;
            activePathLabel.BackColor = Color.Transparent;
            activePathLabel.AutoEllipsis = true;
            activePathLabel.SetBounds(98, 70, 320, 32);
            activeCard.Controls.Add(activePathLabel);

            activeStatePill = new Pill();
            activeStatePill.SetState("NOT LINKED", Theme.Amber, Theme.Tint(Theme.Amber, 22), Theme.Amber);
            activeStatePill.SetBounds(18, 118, 120, 26);
            activeCard.Controls.Add(activeStatePill);

            savesPill = new Pill();
            savesPill.SetState("SAVES -", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Faint);
            savesPill.SetBounds(18, 154, 150, 26);
            activeCard.Controls.Add(savesPill);

            storagePill = new Pill();
            storagePill.SetState("STORAGE -", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Faint);
            storagePill.SetBounds(176, 154, 208, 26);
            activeCard.Controls.Add(storagePill);

            activeSizeLabel = new Label();
            activeSizeLabel.Text = "";
            activeSizeLabel.Font = Theme.Small;
            activeSizeLabel.ForeColor = Theme.Muted;
            activeSizeLabel.BackColor = Color.Transparent;
            activeSizeLabel.AutoEllipsis = true;
            activeSizeLabel.SetBounds(18, 168, 364, 34);
            activeCard.Controls.Add(activeSizeLabel);

            activeHint = new Label();
            activeHint.Text = "Switching repoints the runner data folder. Close the game first.";
            activeHint.Font = Theme.Small;
            activeHint.ForeColor = Theme.Faint;
            activeHint.BackColor = Color.Transparent;
            activeHint.SetBounds(18, 206, 364, 18);
            activeCard.Controls.Add(activeHint);

            setActiveButton = new ModernButton();
            setActiveButton.Text = "Use selected profile";
            setActiveButton.Kind = ButtonKind.Primary;
            setActiveButton.Accent = Theme.Green;
            setActiveButton.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            activeCard.Controls.Add(setActiveButton);

            openDataButton = new ModernButton();
            openDataButton.Text = "Open active save folder";
            openDataButton.Kind = ButtonKind.Ghost;
            openDataButton.Glyph = "\uE8B7";
            openDataButton.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            activeCard.Controls.Add(openDataButton);

            backupsButton = new ModernButton();
            backupsButton.Text = "Backups";
            backupsButton.Kind = ButtonKind.Ghost;
            backupsButton.Font = Theme.SmallBold;
            backupsButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            activeCard.Controls.Add(backupsButton);
            backupsButton.BringToFront();
        }

        private void BuildLaunchCard()
        {
            launchCard = new CardPanel();
            launchCard.Accent = Theme.Tint(Theme.Indigo, 190);
            launchCard.Padding = new Padding(0);
            launchCard.SetBounds(700, 426, RightColumnWidth, 290);
            Controls.Add(launchCard);

            Label title = MakeSectionLabel("LAUNCH", 18, 12);
            launchTitle = title;
            launchCard.Controls.Add(title);

            Label consoleLabel = MakeFieldLabel("Console", 18, 34);
            consoleFieldLabel = consoleLabel;
            launchCard.Controls.Add(consoleLabel);

            consoleSeg = new SegmentedControl();
            consoleSeg.Items = new string[] { "Xbox Series X", "Xbox Series S" };
            consoleSeg.Accent = Theme.Cyan;
            consoleSeg.SetBounds(18, 52, 336, 34);
            consoleSeg.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            launchCard.Controls.Add(consoleSeg);

            Label displayLabel = MakeFieldLabel("Start display mode", 18, 96);
            displayFieldLabel = displayLabel;
            launchCard.Controls.Add(displayLabel);

            displaySeg = new SegmentedControl();
            displaySeg.Items = new string[] { "Windowed", "Fullscreen" };
            displaySeg.Accent = Theme.Violet;
            displaySeg.SetBounds(18, 114, 336, 34);
            displaySeg.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            launchCard.Controls.Add(displaySeg);

            Label fgLabel = MakeFieldLabel("DLSS Frame Generation", 18, 154);
            frameGenFieldLabel = fgLabel;
            launchCard.Controls.Add(fgLabel);

            frameGenSeg = new SegmentedControl();
            frameGenSeg.Items = new string[] { "Off", "x2", "x3", "x4" };
            frameGenSeg.Accent = Theme.Green;
            frameGenSeg.SetBounds(18, 172, 336, 30);
            frameGenSeg.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            launchCard.Controls.Add(frameGenSeg);

            frameGenStatusLabel = new Label();
            frameGenStatusLabel.Text = "Off. The runner will use the normal frame rate.";
            frameGenStatusLabel.Font = Theme.Small;
            frameGenStatusLabel.ForeColor = Theme.Faint;
            frameGenStatusLabel.BackColor = Color.Transparent;
            frameGenStatusLabel.AutoEllipsis = true;
            frameGenStatusLabel.SetBounds(18, 206, 336, 18);
            frameGenStatusLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            launchCard.Controls.Add(frameGenStatusLabel);

            Label capLabel = MakeFieldLabel("FPS cap", 18, 178);
            fpsCapFieldLabel = capLabel;
            launchCard.Controls.Add(capLabel);

            fpsCapSelect = new SelectControl();
            fpsCapSelect.Accent = Theme.Cyan;
            fpsCapSelect.Items = new string[] { "Default", "30", "40", "60", "72", "90", "120", "144", "165", "240" };
            fpsCapSelect.SetBounds(194, 174, 160, 30);
            fpsCapSelect.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            launchCard.Controls.Add(fpsCapSelect);

            fpsToggle = new ToggleSwitch();
            fpsToggle.Text = "FPS counter";
            fpsToggle.Accent = Theme.Green;
            fpsToggle.SetBounds(18, 258, 160, 28);
            launchCard.Controls.Add(fpsToggle);

            mapMouseToggle = new ToggleSwitch();
            mapMouseToggle.Text = "Map mouse";
            mapMouseToggle.Accent = Theme.Cyan;
            mapMouseToggle.SetBounds(186, 258, 168, 28);
            launchCard.Controls.Add(mapMouseToggle);

            launchTip = new ToolTip();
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
            launchCard.Controls.Add(launchHint);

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

        private void LayoutShell()
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int rightX = w - 24 - RightColumnWidth;
            int bodyTop = 122;
            int bodyBottom = h - StatusHeight - 60;

            statusBar.SetBounds(0, h - StatusHeight, w, StatusHeight);
            profilesCard.SetBounds(24, bodyTop, Math.Max(520, rightX - 20 - 24), bodyBottom - bodyTop);
            activeCard.SetBounds(rightX, bodyTop, RightColumnWidth, ActiveCardHeight);

            int launchY = bodyTop + ActiveCardHeight + 14;
            int launchH = Math.Max(180, bodyBottom - launchY);
            launchCard.SetBounds(rightX, launchY, RightColumnWidth, launchH);

            int iw = RightColumnWidth - 36;
            activeAvatar.SetBounds(18, 36, 64, 64);
            activeLabel.SetBounds(98, 42, iw - 80, 30);
            activePathLabel.SetBounds(98, 74, iw - 80, 32);
            activeSizeLabel.SetBounds(18, 188, iw, 34);
            activeHint.SetBounds(18, 226, iw, 18);
            setActiveButton.SetBounds(18, ActiveCardHeight - 76, iw, 38);
            openDataButton.SetBounds(18, ActiveCardHeight - 38, iw, 32);
            backupsButton.SetBounds(RightColumnWidth - 18 - 96, 10, 96, 26);

            int lw = RightColumnWidth - 36;
            bool compact = launchH < 360;
            launchTitle.SetBounds(18, compact ? 6 : 12, 220, 18);
            consoleFieldLabel.SetBounds(18, compact ? 24 : 34, 240, compact ? 16 : 18);
            consoleSeg.SetBounds(18, compact ? 40 : 54, lw, compact ? 24 : 34);
            displayFieldLabel.SetBounds(18, compact ? 68 : 96, 240, compact ? 16 : 18);
            displaySeg.SetBounds(18, compact ? 84 : 116, lw, compact ? 24 : 34);
            frameGenFieldLabel.SetBounds(18, compact ? 112 : 158, 240, compact ? 16 : 18);
            frameGenSeg.SetBounds(18, compact ? 128 : 176, lw, compact ? 24 : 34);
            frameGenStatusLabel.SetBounds(18, compact ? 154 : 214, lw, 16);
            fpsCapFieldLabel.SetBounds(18, compact ? 176 : 234, 150, compact ? 16 : 18);
            fpsCapSelect.SetBounds(18 + lw - 160, compact ? 172 : 228, 160, compact ? 28 : 34);
            int toggleY = compact ? 206 : 268;
            int toggleH = compact ? 24 : 32;
            int toggleW = (lw - 8) / 2;
            fpsToggle.SetBounds(18, toggleY, toggleW, toggleH);
            mapMouseToggle.SetBounds(18 + toggleW + 8, toggleY, toggleW, toggleH);
            launchHint.SetBounds(18, compact ? 234 : 306, lw, 18);
            launchHint.Visible = !compact;
            launchButton.SetBounds(18, launchH - (compact ? 44 : 52), lw, compact ? 36 : 44);

            LayoutHeader();
            LayoutRunnerRow(h);
        }

        private void LayoutRunnerRow(int h)
        {
            if (runnerRow == null) return;
            runnerRow.SetBounds(24, h - StatusHeight - 48, Math.Max(300, profilesCard.Width), 42);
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
