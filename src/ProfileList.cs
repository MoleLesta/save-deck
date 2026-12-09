// SaveDeck - owner-drawn profile table.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SaveDeck
{
    public sealed class ProfileListView : ListView
    {
        private int hover = -1;

        public ProfileListView()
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
            spacer.ImageSize = new Size(1, 56);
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
            int cy = Height / 2 - 10;
            Rectangle icon = new Rectangle(cx - 26, cy - 58, 52, 40);
            Glyphs.Folder(g, icon, Theme.Faint);
            TextRenderer.DrawText(g, "No save profiles yet", Theme.H3,
                new Rectangle(10, cy - 6, Width - 20, 24), Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "Press New profile, or Import save to bring in an existing save.",
                Theme.Small, new Rectangle(10, cy + 18, Width - 20, 20), Theme.Faint,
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
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.EndEllipsis);
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            // Row background is painted from OnDrawSubItem so it covers the full width.
            e.DrawDefault = false;
        }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            ProfileInfo pi = e.Item.Tag as ProfileInfo;
            Rectangle row;
            try { row = e.Item.GetBounds(ItemBoundsPortion.Entire); }
            catch { row = new Rectangle(0, e.Bounds.Y, Width, e.Bounds.Height); }

            bool selected = e.Item.Selected;
            bool isHover = e.Item.Index == hover;
            Color back = Theme.Card;
            if (e.Item.Index % 2 == 1) back = Theme.Mix(Theme.Card, Theme.CardAlt, 0.45f);
            if (isHover) back = Theme.Mix(back, Theme.SurfaceHover, 0.35f);
            if (selected) back = Theme.Mix(Theme.Card, Theme.Tint(Theme.Cyan, 255), 0.10f);

            // Each row is an inset rounded card, painted once by the first column
            // (later columns draw text only, over the same card background).
            if (e.ColumnIndex == 0 && row.X >= 0)
            {
                Rectangle card = new Rectangle(row.X + 8, row.Y + 4,
                    Math.Max(10, row.Width - 16), Math.Max(10, row.Height - 8));
                Theme.FillRound(g, new SolidBrush(back), card, 12);
                using (Pen p = new Pen(selected ? Theme.Tint(Theme.Cyan, 120) : Theme.BorderSoft))
                    Theme.DrawRound(g, p, card, 12);
                if (selected)
                {
                    using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.Cyan, 55)))
                        g.FillRectangle(b, new Rectangle(card.X + 4, card.Y + 6, 3, card.Height - 12));
                }
                else if (pi != null && pi.IsActive)
                {
                    using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.Green, 160)))
                        g.FillRectangle(b, new Rectangle(card.X + 4, card.Y + 6, 3, card.Height - 12));
                }
            }

            Rectangle cell = e.Bounds;
            Color primary = pi != null && pi.IsBackup ? Theme.Faint : Theme.Text;
            Color muted = Theme.Muted;

            switch (e.ColumnIndex)
            {
                case 0:
                {
                    if (pi == null) break;
                    Color accent = Theme.NameColor(pi.Name);
                    int d = 40;
                    Rectangle av = new Rectangle(cell.X + 20, row.Y + (row.Height - d) / 2, d, d);
                    using (LinearGradientBrush br = new LinearGradientBrush(av,
                        Theme.Mix(accent, Theme.Indigo, 0.3f), Theme.Mix(accent, Color.Black, 0.2f), 45f))
                        g.FillEllipse(br, av);
                    string initial = string.IsNullOrEmpty(pi.Name) ? "?" : pi.Name.Substring(0, 1).ToUpperInvariant();
                    using (Font f = new Font("Segoe UI Semibold", 10f, FontStyle.Bold))
                        TextRenderer.DrawText(g, initial, f, av, Color.FromArgb(10, 16, 28),
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

                    int nameX = av.Right + 12;
                    int nameW = cell.Right - nameX - 10;
                    TextRenderer.DrawText(g, pi.Name, Theme.BodyBold,
                        new Rectangle(nameX, row.Y, nameW, row.Height), primary,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    break;
                }
                case 1:
                {
                    if (pi != null && pi.IsActive)
                    {
                        Size ts = TextRenderer.MeasureText("ACTIVE", Theme.SmallBold, new Size(200, 20), TextFormatFlags.NoPadding);
                        Rectangle pill = new Rectangle(cell.X + 4, row.Y + (row.Height - 20) / 2, ts.Width + 20, 20);
                        Theme.FillRound(g, new SolidBrush(Theme.Tint(Theme.Green, 28)), pill, 10);
                        using (Pen p = new Pen(Theme.Tint(Theme.Green, 100))) Theme.DrawRound(g, p, pill, 10);
                        TextRenderer.DrawText(g, "ACTIVE", Theme.SmallBold, pill, Theme.Green,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    }
                    else
                    {
                        TextRenderer.DrawText(g, "-", Theme.Body, cell, Theme.Faint,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    }
                    break;
                }
                case 2:
                case 3:
                {
                    bool isSaves = e.ColumnIndex == 2;
                    bool has = pi != null && (isSaves ? pi.HasSaves : pi.HasStorage);
                    bool have = pi != null && (isSaves ? pi.SavesHaveFiles : pi.StorageHaveFiles);
                    bool broken = pi != null && (isSaves ? pi.SavesBroken : pi.StorageBroken);
                    bool linked = pi != null && (isSaves ? (pi.SavesLinked || pi.TitleLinked)
                                                          : (pi.StorageLinked || pi.TitleLinked));
                    bool shared = pi != null && pi.IsShared;
                    bool known = pi != null && pi.HasTitle;
                    Rectangle dot = new Rectangle(cell.X + 6, row.Y + row.Height / 2 - 3, 7, 7);
                    Color tone = !known ? Theme.Faint : broken ? Theme.Red : shared ? Theme.Red
                               : linked ? Theme.Violet
                               : (has && have) ? Theme.Green : Theme.Amber;
                    using (SolidBrush b = new SolidBrush(tone)) g.FillEllipse(b, dot);
                    string label = !known ? "-" : broken ? "Broken link" : shared ? "Shared"
                                 : linked ? "Linked"
                                 : !has ? "Missing" : have ? "Ready" : "Empty";
                    TextRenderer.DrawText(g, label, Theme.Small,
                        new Rectangle(dot.Right + 6, row.Y, cell.Right - dot.Right - 8, row.Height),
                        !known ? Theme.Faint : broken ? Theme.Red : shared ? Theme.Red
                            : linked ? Theme.Violet
                            : (has && have) ? Theme.Muted : Theme.Amber,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    break;
                }
                case 4:
                    TextRenderer.DrawText(g, pi == null ? "" : pi.SizeText, Theme.Small,
                        new Rectangle(cell.X + 10, row.Y, cell.Width - 14, row.Height), muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    break;
                case 5:
                    TextRenderer.DrawText(g, e.Item.SubItems.Count > 5 ? e.Item.SubItems[5].Text : "",
                        Theme.Small, new Rectangle(cell.X + 10, row.Y, cell.Width - 14, row.Height), muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    break;
            }
        }
    }
}
