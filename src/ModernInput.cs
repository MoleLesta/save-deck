// SaveDeck - segmented selector and themed text input.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SaveDeck
{
    public sealed class SegmentedControl : Control
    {
        private string[] items = new string[0];
        private int selected = 0;
        private int hovered = -1;

        public Color Accent = Theme.Cyan;

        public event EventHandler SelectionChanged;

        public SegmentedControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.BodyBold;
            Height = 36;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public string[] Items
        {
            get { return items; }
            set { items = value ?? new string[0]; if (selected >= items.Length) selected = 0; Invalidate(); }
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                int v = items.Length == 0 ? 0 : Math.Max(0, Math.Min(items.Length - 1, value));
                if (v == selected) return;
                selected = v;
                Invalidate();
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
            }
        }

        public void SetSelectedSilent(int value)
        {
            int v = items.Length == 0 ? 0 : Math.Max(0, Math.Min(items.Length - 1, value));
            if (v == selected) return;
            selected = v;
            Invalidate();
        }

        private int HitTest(Point p)
        {
            if (items.Length == 0) return -1;
            int pad = 4;
            int w = (Width - pad * 2) / items.Length;
            if (w <= 0) return -1;
            int i = (p.X - pad) / w;
            if (i < 0 || i >= items.Length) return -1;
            return i;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = HitTest(e.Location);
            if (i != hovered) { hovered = i; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hovered = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                int i = HitTest(e.Location);
                if (i >= 0) SelectedIndex = i;
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            Rectangle outer = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, new SolidBrush(Theme.Tint(Theme.Bg, 190)), outer, Height / 2);
            using (Pen p = new Pen(Theme.BorderSoft)) Theme.DrawRound(g, p, outer, Height / 2);

            if (items.Length == 0) return;
            int pad = 4;
            int w = (Width - pad * 2) / items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                Rectangle seg = new Rectangle(pad + i * w, pad, w, Height - pad * 2);
                if (i == items.Length - 1) seg.Width = Width - pad - seg.X;
                bool on = i == selected;
                if (on)
                {
                    Theme.FillGradient(g, seg,
                        Theme.Tint(Theme.Mix(Accent, Theme.Indigo, 0.25f), 75),
                        Theme.Tint(Theme.Indigo, 45), Height / 2);
                    using (Pen p = new Pen(Theme.Tint(Accent, 150)))
                        Theme.DrawRound(g, p, seg, Height / 2);
                }
                else if (i == hovered && Enabled)
                {
                    Theme.FillRound(g, new SolidBrush(Theme.Tint(Theme.Text, 10)), seg, Height / 2);
                }

                string label = items[i] ?? "";
                Color c = !Enabled ? Theme.Faint : on ? Theme.Text : Theme.Muted;
                TextRenderer.DrawText(g, label, on ? Theme.BodyBold : Theme.Body,
                    seg, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }
        }
    }

    /// <summary>A compact themed dropdown for short option lists.</summary>
    public sealed class SelectControl : Control
    {
        private string[] items = new string[0];
        private int selected = 0;
        private bool hover;
        private SelectPopup popup;
        private int closedAt;

        public Color Accent = Theme.Cyan;

        public event EventHandler SelectionChanged;

        public SelectControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.BodyBold;
            Height = 30;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public string[] Items
        {
            get { return items; }
            set { items = value ?? new string[0]; if (selected >= items.Length) selected = 0; Invalidate(); }
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                int v = items.Length == 0 ? 0 : Math.Max(0, Math.Min(items.Length - 1, value));
                if (v == selected) return;
                selected = v;
                Invalidate();
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
            }
        }

        public string SelectedText
        {
            get { return items.Length == 0 ? "" : (items[selected] ?? ""); }
        }

        public void SetSelectedSilent(int value)
        {
            int v = items.Length == 0 ? 0 : Math.Max(0, Math.Min(items.Length - 1, value));
            if (v == selected) return;
            selected = v;
            Invalidate();
        }

        public void CloseDropDown()
        {
            if (popup != null) popup.Close();
        }

        private void ToggleDropDown()
        {
            if (popup != null) { CloseDropDown(); return; }
            if (unchecked(Environment.TickCount - closedAt) < 180) return;
            Form owner = FindForm();
            if (owner == null || !owner.Visible || items.Length == 0) return;

            SelectPopup p = new SelectPopup(this);
            popup = p;
            p.FormClosed += delegate
            {
                if (ReferenceEquals(popup, p)) popup = null;
                closedAt = Environment.TickCount;
                Invalidate();
            };
            p.Show(owner);
            Invalidate();
        }

        internal void Commit(int index)
        {
            SelectedIndex = index;
            CloseDropDown();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                Focus();
                ToggleDropDown();
            }
            base.OnMouseDown(e);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Enabled && items.Length > 1 && popup == null)
            {
                int step = e.Delta > 0 ? -1 : 1;
                SelectedIndex = (selected + step + items.Length) % items.Length;
            }
            base.OnMouseWheel(e);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && items.Length > 0)
            {
                if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space ||
                    e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
                {
                    e.SuppressKeyPress = true;
                    ToggleDropDown();
                }
                else if (e.KeyCode == Keys.Left)
                {
                    e.SuppressKeyPress = true;
                    SelectedIndex = (selected - 1 + items.Length) % items.Length;
                }
                else if (e.KeyCode == Keys.Right)
                {
                    e.SuppressKeyPress = true;
                    SelectedIndex = (selected + 1) % items.Length;
                }
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            bool active = (popup != null || hover) && Enabled;
            Rectangle outer = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, new SolidBrush(Theme.Tint(Theme.Bg, 190)), outer, Height / 2);
            using (Pen p = new Pen(active ? Theme.Tint(Accent, 160) : Theme.BorderSoft))
                Theme.DrawRound(g, p, outer, Height / 2);

            Rectangle textRect = new Rectangle(14, 0, Math.Max(0, Width - 38), Height);
            TextRenderer.DrawText(g, SelectedText, Font, textRect,
                Enabled ? Theme.Text : Theme.Faint,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            int cx = Width - 17;
            int cy = Height / 2;
            using (Pen p = new Pen(active ? Theme.Tint(Accent, 230) : Theme.Muted, 1.6f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - 4, cy - 2, cx, cy + 2);
                g.DrawLine(p, cx, cy + 2, cx + 4, cy - 2);
            }
        }

        private sealed class SelectPopup : Form
        {
            private readonly SelectControl owner;
            private readonly float scale;
            private readonly int pad;
            private readonly int itemH;
            private readonly int radius;
            private int hovered;

            public SelectPopup(SelectControl owner)
            {
                this.owner = owner;
                scale = Math.Max(1f, owner.DeviceDpi / 96f);
                pad = (int)Math.Round(6f * scale);
                itemH = (int)Math.Round(30f * scale);
                radius = (int)Math.Round(11f * scale);

                int width = Math.Max(owner.Width, (int)Math.Round(150f * scale));
                int height = pad * 2 + itemH * Math.Max(1, owner.items.Length);
                hovered = owner.selected;

                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                AutoScaleMode = AutoScaleMode.None;
                BackColor = Theme.CardAlt;
                DoubleBuffered = true;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                ClientSize = new Size(width, height);
                using (GraphicsPath p = Theme.Round(new Rectangle(0, 0, width, height), radius))
                    Region = new Region(p);

                Rectangle wa = Screen.FromControl(owner).WorkingArea;
                int gap = (int)Math.Round(4f * scale);
                Point top = owner.PointToScreen(new Point(0, owner.Height));
                int x = top.X;
                if (x + width > wa.Right - gap) x = wa.Right - width - gap;
                if (x < wa.Left + gap) x = wa.Left + gap;
                int y = top.Y + gap;
                if (y + height > wa.Bottom - gap) y = owner.PointToScreen(Point.Empty).Y - height - gap;
                if (y < wa.Top + gap) y = wa.Top + gap;
                Location = new Point(x, y);
            }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                    return cp;
                }
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                Activate();
                Focus();
            }

            protected override void OnDeactivate(EventArgs e)
            {
                base.OnDeactivate(e);
                Close();
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData == Keys.Escape) { Close(); return true; }
                if (keyData == Keys.Up)
                {
                    hovered = (hovered - 1 + owner.items.Length) % owner.items.Length;
                    Invalidate();
                    return true;
                }
                if (keyData == Keys.Down)
                {
                    hovered = (hovered + 1) % owner.items.Length;
                    Invalidate();
                    return true;
                }
                if (keyData == Keys.Enter || keyData == Keys.Space)
                {
                    owner.Commit(hovered);
                    return true;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                int i = Hit(e.Location);
                if (i != hovered) { hovered = i; Invalidate(); }
                base.OnMouseMove(e);
            }
            protected override void OnMouseLeave(EventArgs e) { hovered = -1; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    int i = Hit(e.Location);
                    if (i >= 0) owner.Commit(i);
                    else Close();
                }
                base.OnMouseDown(e);
            }

            private int Hit(Point p)
            {
                if (owner.items.Length == 0) return -1;
                int i = (p.Y - pad) / itemH;
                return i >= 0 && i < owner.items.Length ? i : -1;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                Rectangle outer = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
                Theme.FillRound(g, new SolidBrush(Theme.CardAlt), outer, radius);
                using (Pen p = new Pen(Theme.Border)) Theme.DrawRound(g, p, outer, radius);

                int itemRadius = (int)Math.Round(8f * scale);
                for (int i = 0; i < owner.items.Length; i++)
                {
                    Rectangle r = new Rectangle(pad, pad + i * itemH, ClientSize.Width - pad * 2, itemH);
                    bool on = i == owner.selected;
                    bool hot = i == hovered;
                    if (on)
                    {
                        Theme.FillGradient(g, r,
                            Theme.Tint(Theme.Mix(owner.Accent, Theme.Indigo, 0.2f), 60),
                            Theme.Tint(Theme.Indigo, 30), itemRadius);
                        using (Pen p = new Pen(Theme.Tint(owner.Accent, 120)))
                            Theme.DrawRound(g, p, r, itemRadius);
                    }
                    else if (hot)
                    {
                        Theme.FillRound(g, new SolidBrush(Theme.Tint(Theme.Text, 12)), r, itemRadius);
                    }

                    Font f = on ? Theme.BodyBold : Theme.Body;
                    Color c = on || hot ? Theme.Text : Theme.Muted;
                    TextRenderer.DrawText(g, owner.items[i] ?? "", f,
                        new Rectangle(r.X + 13, r.Y, Math.Max(0, r.Width - 26), r.Height), c,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                }
            }
        }
    }

    /// <summary>A labelled on/off switch used for launch options.</summary>
    public sealed class ToggleSwitch : Control
    {
        private bool on;
        private bool hover;

        public Color Accent = Theme.Cyan;

        public event EventHandler CheckedChanged;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.Small;
            Height = 28;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public bool Checked
        {
            get { return on; }
            set
            {
                if (on == value) return;
                on = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        public void SetCheckedSilent(bool value)
        {
            on = value;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled) Focus();
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled && ClientRectangle.Contains(e.Location))
                Checked = !on;
            base.OnMouseUp(e);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
            {
                e.SuppressKeyPress = true;
                Checked = !on;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            int trackW = 38;
            int trackH = 20;
            Rectangle track = new Rectangle(Width - trackW - 6, (Height - trackH) / 2, trackW, trackH);
            Color label = !Enabled ? Theme.Faint : hover ? Theme.Text : Theme.Muted;
            TextRenderer.DrawText(g, Text ?? "", Font,
                new Rectangle(0, 0, Math.Max(0, track.Left - 6), Height), label,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            Color back = on ? Theme.Tint(Accent, Enabled ? 150 : 60) : Theme.Tint(Theme.Surface, 190);
            Theme.FillRound(g, new SolidBrush(back), track, trackH / 2);
            using (Pen p = new Pen(on ? Theme.Tint(Accent, Enabled ? 220 : 90) : Theme.Border))
                Theme.DrawRound(g, p, track, trackH / 2);

            int knob = trackH - 6;
            int kx = on ? track.Right - knob - 3 : track.Left + 3;
            using (SolidBrush b = new SolidBrush(on ? Color.White : Theme.Muted))
                g.FillEllipse(b, kx, track.Top + 3, knob, knob);
        }
    }

    public sealed class ModernTextBox : Control
    {
        private readonly TextBox inner;
        private bool focused;
        public string Placeholder = "";

        public TextBox Inner { get { return inner; } }

        public ModernTextBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = 38;

            inner = new TextBox();
            inner.BorderStyle = BorderStyle.None;
            inner.BackColor = Theme.Surface;
            inner.ForeColor = Theme.Text;
            inner.Font = Theme.Body;
            inner.TextChanged += delegate { Invalidate(); OnTextChanged(EventArgs.Empty); };
            inner.GotFocus += delegate { focused = true; Invalidate(); };
            inner.LostFocus += delegate { focused = false; Invalidate(); };
            Controls.Add(inner);
        }

        public override string Text
        {
            get { return inner.Text; }
            set { inner.Text = value ?? ""; }
        }

        public void FocusInput()
        {
            inner.Focus();
            inner.SelectAll();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutInner();
        }

        private void LayoutInner()
        {
            if (inner == null) return;
            int left = 14;
            int h = inner.PreferredHeight;
            inner.SetBounds(left, (Height - h) / 2, Math.Max(10, Width - left - 12), h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, new SolidBrush(Theme.Surface), r, 9);
            using (Pen p = new Pen(focused ? Theme.Tint(Theme.Cyan, 200) : Theme.Border, focused ? 1.6f : 1f))
                Theme.DrawRound(g, p, r, 9);

            if (!focused && string.IsNullOrEmpty(inner.Text) && !string.IsNullOrEmpty(Placeholder))
            {
                TextRenderer.DrawText(g, Placeholder, Theme.Body,
                    new Rectangle(15, 0, Width - 26, Height), Theme.Faint,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                    TextFormatFlags.EndEllipsis);
            }
        }

        // Make the placeholder disappear immediately when the box gets focus.
        protected override void OnEnter(EventArgs e) { focused = true; Invalidate(); base.OnEnter(e); }
        protected override void OnLeave(EventArgs e) { focused = false; Invalidate(); base.OnLeave(e); }
    }
}
