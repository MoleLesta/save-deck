// SaveDeck - owner-drawn folder browser list.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SaveDeck
{
    public sealed class FolderListView : ListView
    {
        private int hover = -1;

        public FolderListView()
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

            ImageList spacer = new ImageList();
            spacer.ImageSize = new Size(1, 30);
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

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            Rectangle r = e.Bounds;
            using (SolidBrush b = new SolidBrush(Theme.BgTop)) e.Graphics.FillRectangle(b, r);
            using (Pen p = new Pen(Theme.BorderSoft)) e.Graphics.DrawLine(p, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
            TextRenderer.DrawText(e.Graphics, (e.Header.Text ?? "").ToUpperInvariant(), Theme.SmallBold,
                new Rectangle(r.X + 12, r.Y, r.Width - 16, r.Height), Theme.Faint,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e) { e.DrawDefault = false; }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle row;
            try { row = e.Item.GetBounds(ItemBoundsPortion.Entire); }
            catch { row = new Rectangle(0, e.Bounds.Y, Width, e.Bounds.Height); }

            Color back = Theme.Card;
            if (e.Item.Index % 2 == 1) back = Theme.Mix(Theme.Card, Theme.CardAlt, 0.45f);
            if (e.Item.Index == hover) back = Theme.Mix(back, Theme.SurfaceHover, 0.35f);
            if (e.Item.Selected) back = Theme.Mix(Theme.Card, Theme.Cyan, 0.12f);

            // Fill only this cell. Filling the whole row would erase the folder name
            // and other text painted by the preceding columns.
            Rectangle fill = new Rectangle(e.Bounds.Left, row.Top, e.Bounds.Width, row.Height);
            using (SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, fill);
            if (e.ColumnIndex == 0 && e.Item.Selected)
                using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.Cyan, 60)))
                    g.FillRectangle(b, new Rectangle(row.X, row.Y, 3, row.Height));

            Color text = Theme.Text;
            if (e.ColumnIndex == 0)
            {
                int x = e.Bounds.X + 10;
                Rectangle icon = new Rectangle(x, row.Y + (row.Height - 15) / 2, 24, 15);
                bool link = e.Item.SubItems.Count > 1 && e.Item.SubItems[1].Text == "Link";
                Glyphs.Folder(g, icon, link ? Theme.Violet : Theme.Cyan);
                TextRenderer.DrawText(g, e.Item.Text, Theme.BodyBold,
                    new Rectangle(icon.Right + 10, row.Y, e.Bounds.Right - icon.Right - 12, row.Height),
                    text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }
            else if (e.ColumnIndex == 1)
            {
                bool link = e.Item.SubItems.Count > 1 && e.Item.SubItems[1].Text == "Link";
                TextRenderer.DrawText(g, e.Item.SubItems[1].Text, Theme.Small,
                    new Rectangle(e.Bounds.X + 10, row.Y, e.Bounds.Width - 14, row.Height),
                    link ? Theme.Violet : Theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            }
            else
            {
                TextRenderer.DrawText(g, e.Item.SubItems.Count > 2 ? e.Item.SubItems[2].Text : "", Theme.Small,
                    new Rectangle(e.Bounds.X + 10, row.Y, e.Bounds.Width - 14, row.Height), Theme.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            }
        }
    }
}
