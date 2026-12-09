// SaveDeck - modern folder picker (path bar, quick access, save preview).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace SaveDeck
{
    public enum FolderPickMode { Generic, Runner, Import }

    public sealed partial class FolderPickerDialog : Form
    {
        private readonly FolderPickMode mode;
        private readonly string titleId;
        private readonly Color accent;

        private Avatar headerIcon;
        private Label titleLabel;
        private Label subtitleLabel;
        private Pill modePill;

        private ModernButton backButton;
        private ModernButton upButton;
        private ModernTextBox pathBox;
        private ModernButton goButton;

        private CardPanel quickCard;
        private FlowLayoutPanel quickFlow;
        private CardPanel listCard;
        private Label listTitle;
        private FolderListView folderList;

        private Pill hintPill;
        private Label hintLabel;
        private ModernButton cancelButton;
        private ModernButton selectButton;

        public string SelectedPath = "";

        private FolderPickerDialog(string title, string startPath, FolderPickMode pickMode, string titleId)
        {
            mode = pickMode;
            this.titleId = string.IsNullOrEmpty(titleId) ? "7952987A" : titleId;
            accent = pickMode == FolderPickMode.Import ? Theme.Cyan :
                     pickMode == FolderPickMode.Runner ? Theme.Green : Theme.Indigo;

            Text = title;
            Font = Theme.Body;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            ClientSize = new Size(900, 620);
            MinimumSize = new Size(780, 540);
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

            BuildUi();
            WireUi();
            InitializePath(startPath);

            Resize += delegate { LayoutContent(); };
            LayoutContent();
        }

        public static string Pick(IWin32Window owner, string title, string startPath,
            FolderPickMode mode, string titleId)
        {
            using (FolderPickerDialog d = new FolderPickerDialog(title, startPath, mode, titleId))
            {
                if (d.ShowDialog(owner) != DialogResult.OK) return null;
                return d.SelectedPath;
            }
        }

        private void BuildUi()
        {
            headerIcon = new Avatar();
            headerIcon.Text = "S";
            headerIcon.Accent = accent;
            headerIcon.SetBounds(24, 20, 46, 46);
            Controls.Add(headerIcon);

            titleLabel = new Label();
            titleLabel.Text = Text;
            titleLabel.Font = new Font("Segoe UI Semibold", 15f, FontStyle.Bold);
            titleLabel.ForeColor = Theme.Text;
            titleLabel.BackColor = Color.Transparent;
            titleLabel.SetBounds(84, 18, 560, 28);
            Controls.Add(titleLabel);

            subtitleLabel = new Label();
            subtitleLabel.Text = mode == FolderPickMode.Import
                ? "Pick the save folder, or a folder above it. You can paste a path below."
                : mode == FolderPickMode.Runner
                    ? "Pick the folder that contains the runner executable. You can paste a path below."
                    : "Browse to a folder, or type / paste a path below and press Enter.";
            subtitleLabel.Font = Theme.Small;
            subtitleLabel.ForeColor = Theme.Muted;
            subtitleLabel.BackColor = Color.Transparent;
            subtitleLabel.SetBounds(86, 46, 620, 20);
            Controls.Add(subtitleLabel);

            modePill = new Pill();
            modePill.SetState(
                mode == FolderPickMode.Import ? "IMPORT SAVE" :
                mode == FolderPickMode.Runner ? "RUNNER FOLDER" : "BROWSE",
                accent, Theme.Tint(accent, 24), accent);
            modePill.SetBounds(700, 28, 170, 24);
            Controls.Add(modePill);

            backButton = new ModernButton();
            backButton.Kind = ButtonKind.Ghost;
            backButton.Glyph = "\uE72B";
            backButton.SetBounds(24, 90, 40, 40);
            Controls.Add(backButton);

            upButton = new ModernButton();
            upButton.Kind = ButtonKind.Ghost;
            upButton.Glyph = "\uE74A";
            upButton.SetBounds(70, 90, 40, 40);
            Controls.Add(upButton);

            pathBox = new ModernTextBox();
            pathBox.Placeholder = "Type or paste a folder path, then press Enter";
            pathBox.SetBounds(118, 90, 600, 40);
            pathBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(pathBox);

            goButton = new ModernButton();
            goButton.Text = "Go";
            goButton.Kind = ButtonKind.Primary;
            goButton.Accent = accent;
            goButton.SetBounds(800, 90, 76, 40);
            goButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            Controls.Add(goButton);

            quickCard = new CardPanel();
            quickCard.Accent = Theme.Tint(Theme.Indigo, 180);
            quickCard.SetBounds(24, 146, 190, 380);
            Controls.Add(quickCard);

            TableLayoutPanel quickLayout = new TableLayoutPanel();
            quickLayout.Dock = DockStyle.Fill;
            quickLayout.BackColor = Color.Transparent;
            quickLayout.ColumnCount = 1;
            quickLayout.RowCount = 2;
            quickLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            quickLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            quickLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Label quickTitle = new Label();
            quickTitle.Text = "QUICK ACCESS";
            quickTitle.Font = Theme.SmallBold;
            quickTitle.ForeColor = Theme.Faint;
            quickTitle.BackColor = Color.Transparent;
            quickTitle.Dock = DockStyle.Fill;
            quickTitle.TextAlign = ContentAlignment.MiddleLeft;
            quickLayout.Controls.Add(quickTitle, 0, 0);

            quickFlow = new FlowLayoutPanel();
            quickFlow.FlowDirection = FlowDirection.TopDown;
            quickFlow.WrapContents = false;
            quickFlow.AutoScroll = true;
            quickFlow.BackColor = Color.Transparent;
            quickFlow.Dock = DockStyle.Fill;
            quickLayout.Controls.Add(quickFlow, 0, 1);
            quickCard.Controls.Add(quickLayout);

            AddQuick("Home", SafeFolder(Environment.SpecialFolder.UserProfile), "\uE80F");
            AddQuick("Desktop", SafeFolder(Environment.SpecialFolder.DesktopDirectory), "\uE7F4");
            AddQuick("Documents", SafeFolder(Environment.SpecialFolder.MyDocuments), "\uE8A5");
            AddQuick("Downloads", Path.Combine(SafeFolder(Environment.SpecialFolder.UserProfile), "Downloads"), "\uE896");
            AddQuick("Local AppData", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "\uE8B7");
            string runner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CNF-Larp");
            if (Directory.Exists(runner)) AddQuick("Runner folder", runner, "\uE8B7");

            Label drivesTitle = new Label();
            drivesTitle.Text = "DRIVES";
            drivesTitle.Font = Theme.SmallBold;
            drivesTitle.ForeColor = Theme.Faint;
            drivesTitle.BackColor = Color.Transparent;
            drivesTitle.Width = 146;
            drivesTitle.Height = 22;
            drivesTitle.Margin = new Padding(2, 10, 0, 2);
            quickFlow.Controls.Add(drivesTitle);

            try
            {
                foreach (DriveInfo di in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!di.IsReady) continue;
                        string label = string.IsNullOrEmpty(di.VolumeLabel) ? "Drive " + di.Name.TrimEnd('\\') : di.VolumeLabel + " (" + di.Name.TrimEnd('\\') + ")";
                        AddQuick(label, di.RootDirectory.FullName, "\uEDA2");
                    }
                    catch { }
                }
            }
            catch { }

            listCard = new CardPanel();
            listCard.Accent = Theme.Tint(accent, 180);
            listCard.SetBounds(230, 146, 646, 380);
            Controls.Add(listCard);

            TableLayoutPanel listLayout = new TableLayoutPanel();
            listLayout.Dock = DockStyle.Fill;
            listLayout.BackColor = Color.Transparent;
            listLayout.ColumnCount = 1;
            listLayout.RowCount = 2;
            listLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            listLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            listLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            listTitle = new Label();
            listTitle.Text = "FOLDERS";
            listTitle.Font = Theme.SmallBold;
            listTitle.ForeColor = Theme.Faint;
            listTitle.BackColor = Color.Transparent;
            listTitle.Dock = DockStyle.Fill;
            listTitle.TextAlign = ContentAlignment.MiddleLeft;
            listLayout.Controls.Add(listTitle, 0, 0);

            folderList = new FolderListView();
            folderList.Dock = DockStyle.Fill;
            folderList.Columns.Add("Name", 420);
            folderList.Columns.Add("Kind", 90);
            folderList.Columns.Add("Modified", 150);
            listLayout.Controls.Add(folderList, 0, 1);
            listCard.Controls.Add(listLayout);

            hintPill = new Pill();
            hintPill.SetState("READY", Theme.Green, Theme.Tint(Theme.Green, 24), Theme.Green);
            hintPill.SetBounds(24, 536, 130, 24);
            Controls.Add(hintPill);

            hintLabel = new Label();
            hintLabel.Font = Theme.Small;
            hintLabel.ForeColor = Theme.Muted;
            hintLabel.BackColor = Color.Transparent;
            hintLabel.SetBounds(24, 566, 600, 44);
            Controls.Add(hintLabel);

            cancelButton = new ModernButton();
            cancelButton.Text = "Cancel";
            cancelButton.Kind = ButtonKind.Ghost;
            cancelButton.SetBounds(600, 546, 110, 42);
            cancelButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            Controls.Add(cancelButton);

            selectButton = new ModernButton();
            selectButton.Text = "Select this folder";
            selectButton.Kind = ButtonKind.Primary;
            selectButton.Accent = accent;
            selectButton.SetBounds(722, 546, 154, 42);
            selectButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            Controls.Add(selectButton);
        }

        private static string SafeFolder(Environment.SpecialFolder folder)
        {
            try { return Environment.GetFolderPath(folder); }
            catch { return ""; }
        }

        private void AddQuick(string label, string path, string glyph)
        {
            if (string.IsNullOrEmpty(path)) return;
            ModernButton b = new ModernButton();
            b.Text = label;
            b.Kind = ButtonKind.Ghost;
            b.AlignLeft = true;
            b.Glyph = glyph;
            b.Font = Theme.Body;
            b.Height = 32;
            b.Width = 146;
            b.Margin = new Padding(0, 0, 0, 4);
            string target = path;
            b.Click += delegate { Navigate(target, true); };
            quickFlow.Controls.Add(b);
        }

        private void WireUi()
        {
            backButton.Click += delegate { GoBack(); };
            upButton.Click += delegate { GoUp(); };
            goButton.Click += delegate { Navigate(pathBox.Text, true); };
            pathBox.Inner.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Navigate(pathBox.Text, true); }
                else if (e.KeyCode == Keys.Escape) { pathBox.Text = currentPath; folderList.Focus(); }
            };
            folderList.DoubleClick += delegate { OpenSelected(); };
            folderList.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenSelected(); }
                else if (e.KeyCode == Keys.Back) { e.SuppressKeyPress = true; GoUp(); }
            };
            folderList.SelectedIndexChanged += delegate { SyncPendingFromSelection(); };
            selectButton.Click += delegate
            {
                if (string.IsNullOrEmpty(pendingPath)) return;
                SelectedPath = pendingPath;
                DialogResult = DialogResult.OK;
                Close();
            };
            cancelButton.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
        }

        private void LayoutContent()
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int top = 146;
            int footer = 132;
            int contentH = Math.Max(220, h - top - footer);
            quickCard.SetBounds(24, top, 190, contentH);
            listCard.SetBounds(230, top, Math.Max(300, w - 254), contentH);

            int fy = h - footer + 14;
            hintPill.SetBounds(24, fy, Math.Min(240, Math.Max(90, hintPill.PreferredWidth())), 24);
            hintLabel.SetBounds(24, fy + 30, Math.Max(200, w - 24 - 320), 48);
            cancelButton.SetBounds(Math.Max(24, w - 24 - 154 - 12 - 110), fy + 8, 110, 42);
            selectButton.SetBounds(Math.Max(150, w - 24 - 154), fy + 8, 154, 42);
            modePill.SetBounds(Math.Max(84, w - 24 - 170), 28, 170, 24);
            titleLabel.Width = Math.Max(200, w - 24 - 170 - 96);
            subtitleLabel.Width = Math.Max(200, w - 24 - 170 - 86 - 12);
            pathBox.SetBounds(118, 90, Math.Max(180, w - 24 - 76 - 8 - 118), 40);
            goButton.SetBounds(w - 24 - 76, 90, 76, 40);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                Theme.BgTop, Theme.Bg, 90f))
                g.FillRectangle(br, ClientRectangle);

            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), 4), Theme.Cyan, Theme.Violet, 0f))
                g.FillRectangle(br, new Rectangle(0, 0, Width, 4));

            int fy = ClientSize.Height - 132 + 14;
            using (Pen p = new Pen(Theme.BorderSoft)) g.DrawLine(p, 24, fy - 12, ClientSize.Width - 24, fy - 12);
            base.OnPaint(e);
        }
    }
}
