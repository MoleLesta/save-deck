// SaveDeck - custom drawn controls (buttons, cards, pills, avatars).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SaveDeck
{
    public enum ButtonKind { Primary, Secondary, Ghost, Danger, Success, Warning }

    public sealed class ModernButton : Control
    {
        private bool hover;
        private bool down;
        private ButtonKind kind = ButtonKind.Secondary;

        public ButtonKind Kind
        {
            get { return kind; }
            set { kind = value; Invalidate(); }
        }

        public Color Accent = Theme.Cyan;
        public string Glyph = "";
        public int Radius = 10;
        public bool AlignLeft = false;
        /// <summary>Draws the multicolor Google "G" mark (white button) instead of the themed fill.</summary>
        public bool ShowGoogleIcon = false;

        public ModernButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            BackColor = Color.Transparent;
            Font = Theme.BodyBold;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
            Height = 36;
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled) { down = true; Invalidate(); Focus(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool wasDown = down;
            down = false;
            Invalidate();
            if (wasDown && Enabled && ClientRectangle.Contains(e.Location)) OnClick(EventArgs.Empty);
            base.OnMouseUp(e);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
            {
                e.SuppressKeyPress = true;
                OnClick(EventArgs.Empty);
            }
            base.OnKeyDown(e);
        }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            bool on = Enabled;
            Color text = ForeColor;

            if (ShowGoogleIcon)
            {
                Color back = !on ? Color.FromArgb(210, 210, 210)
                    : hover ? Color.FromArgb(250, 250, 250) : Color.FromArgb(255, 255, 255);
                if (down && on) back = Color.FromArgb(232, 232, 232);
                Theme.FillRound(g, new SolidBrush(back), r, Radius);
                using (Pen p = new Pen(Color.FromArgb(205, 205, 205)))
                    Theme.DrawRound(g, p, r, Radius);
                DrawGoogleG(g, r, on);
                return;
            }

            switch (kind)
            {
                case ButtonKind.Primary:
                {
                    Color a = on ? Theme.Mix(Accent, Color.White, hover ? 0.18f : 0.05f) : Theme.Tint(Accent, 60);
                    Color b = on ? Theme.Mix(Accent, Theme.Indigo, hover ? 0.55f : 0.35f) : Theme.Tint(Theme.Indigo, 50);
                    if (down && on) { a = Theme.Mix(a, Color.Black, 0.18f); b = Theme.Mix(b, Color.Black, 0.18f); }
                    Theme.FillGradient(g, r, a, b, Radius);
                    using (Pen p = new Pen(Theme.Tint(Color.White, 40)))
                        Theme.DrawRound(g, p, new Rectangle(r.X, r.Y, r.Width, r.Height), Radius);
                    text = on ? Color.FromArgb(9, 16, 28) : Color.FromArgb(120, 9, 16, 28);
                    break;
                }
                case ButtonKind.Danger:
                case ButtonKind.Success:
                case ButtonKind.Warning:
                {
                    Color tone = kind == ButtonKind.Danger ? Theme.Red : kind == ButtonKind.Success ? Theme.Green : Theme.Amber;
                    Color back = Theme.Tint(tone, on ? (hover ? 42 : 24) : 12);
                    Theme.FillRound(g, new SolidBrush(back), r, Radius);
                    using (Pen p = new Pen(Theme.Tint(tone, on ? (hover ? 170 : 110) : 45)))
                        Theme.DrawRound(g, p, r, Radius);
                    text = on ? tone : Theme.Tint(tone, 90);
                    break;
                }
                case ButtonKind.Ghost:
                {
                    if (on && hover)
                        Theme.FillRound(g, new SolidBrush(Theme.Tint(Theme.Text, down ? 22 : 12)), r, Radius);
                    text = on ? (hover ? Theme.Text : Theme.Muted) : Theme.Tint(Theme.Muted, 80);
                    break;
                }
                default:
                {
                    Color back = on ? (hover ? Theme.SurfaceHover : Theme.Surface) : Theme.Tint(Theme.Surface, 90);
                    Theme.FillRound(g, new SolidBrush(back), r, Radius);
                    using (Pen p = new Pen(on ? Theme.Border : Theme.BorderSoft))
                        Theme.DrawRound(g, p, r, Radius);
                    text = on ? ForeColor : Theme.Faint;
                    break;
                }
            }

            string label = Text ?? "";
            Font glyphFont = new Font("Segoe MDL2 Assets", 10f, FontStyle.Regular, GraphicsUnit.Point);
            Size textSize = TextRenderer.MeasureText(label, Font, new Size(1000, Height), TextFormatFlags.NoPadding);
            int glyphW = 0;
            if (!string.IsNullOrEmpty(Glyph))
                glyphW = TextRenderer.MeasureText(Glyph, glyphFont, new Size(1000, Height), TextFormatFlags.NoPadding).Width + 8;
            int start = AlignLeft ? 14 : (Width - textSize.Width - glyphW) / 2;
            if (start < 6) start = 6;
            int cy = (Height - textSize.Height) / 2;

            if (!string.IsNullOrEmpty(Glyph))
            {
                TextRenderer.DrawText(g, Glyph, glyphFont,
                    new Rectangle(start, 0, glyphW, Height), text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            TextRenderer.DrawText(g, label, Font,
                new Rectangle(start + glyphW, cy, textSize.Width + 2, textSize.Height), text,
                TextFormatFlags.Left | TextFormatFlags.NoPadding);
            glyphFont.Dispose();
        }

        private static void DrawGoogleG(Graphics g, Rectangle bounds, bool on)
        {
            int size = Math.Min(bounds.Width, bounds.Height) - 8;
            if (size < 8) size = 8;
            int thick = Math.Max(2, (int)Math.Round(size * 0.36f));
            int x = bounds.X + (bounds.Width - size) / 2;
            int y = bounds.Y + (bounds.Height - size) / 2;
            Color red = on ? Color.FromArgb(234, 67, 53) : Color.FromArgb(170, 170, 170);
            Color yellow = on ? Color.FromArgb(251, 188, 5) : Color.FromArgb(165, 165, 165);
            Color green = on ? Color.FromArgb(52, 168, 83) : Color.FromArgb(160, 160, 160);
            Color blue = on ? Color.FromArgb(66, 133, 244) : Color.FromArgb(155, 155, 155);
            // Filled ring sectors (flat radial edges), clockwise from the east axis:
            // blue right side, green bottom-right, yellow bottom-left, red across the top.
            // Sweeps overlap slightly so no hairline gaps show between segments.
            FillRingSector(g, x, y, size, thick, 190f, 123f, red);
            FillRingSector(g, x, y, size, thick, 110f, 83f, yellow);
            FillRingSector(g, x, y, size, thick, 50f, 63f, green);
            FillRingSector(g, x, y, size, thick, 310f, 100f, blue);
            int barHeight = Math.Max(1, thick / 2);
            // Clip the bar to the outer circle so its corners stay flush with the
            // arc instead of protruding past the outline.
            System.Drawing.Drawing2D.GraphicsState state = g.Save();
            try
            {
                using (System.Drawing.Drawing2D.GraphicsPath clip = new System.Drawing.Drawing2D.GraphicsPath())
                {
                    clip.AddEllipse(x, y, Math.Max(1, size - 1), Math.Max(1, size - 1));
                    g.SetClip(clip);
                    using (SolidBrush b = new SolidBrush(blue))
                        g.FillRectangle(b, x + size / 2, y + size / 2 - barHeight / 2, size / 2 + 1, barHeight);
                }
            }
            finally { g.Restore(state); }
        }

        private static void FillRingSector(Graphics g, int x, int y, int size, int thick, float start, float sweep, Color color)
        {
            int inset = thick / 2;
            Rectangle outer = new Rectangle(x, y, Math.Max(1, size - 1), Math.Max(1, size - 1));
            int innerSize = Math.Max(1, size - thick);
            int innerInset = (size - innerSize) / 2;
            Rectangle inner = new Rectangle(x + innerInset, y + innerInset, Math.Max(1, innerSize - 1), Math.Max(1, innerSize - 1));
            using (System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                path.AddArc(outer, start, sweep);
                path.AddArc(inner, start + sweep, -sweep);
                path.CloseFigure();
                using (SolidBrush b = new SolidBrush(color))
                    g.FillPath(b, path);
            }
        }
    }

    public sealed class CardPanel : Panel
    {
        public Color Accent = Color.Empty;
        public int Radius = 16;
        public bool Elevated = true;

        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            Padding = new Padding(18);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);

            if (Elevated)
                Theme.FillRound(g, new SolidBrush(Theme.Tint(Color.Black, 50)), new Rectangle(3, 4, Width - 6, Height - 6), Radius);

            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                Theme.CardAlt, Theme.Card, 90f))
            using (GraphicsPath p = Theme.Round(r, Radius))
                g.FillPath(br, p);

            using (Pen p = new Pen(Theme.BorderSoft)) Theme.DrawRound(g, p, r, Radius);

            if (Accent != Color.Empty)
            {
                using (LinearGradientBrush br = new LinearGradientBrush(
                    new Rectangle(1, 1, Math.Max(1, Width - 2), 3), Accent, Theme.Tint(Accent, 0), 0f))
                using (GraphicsPath p = Theme.Round(new Rectangle(1, 1, Width - 2, 4), 2))
                    g.FillPath(br, p);
            }
        }
    }

    public sealed class Pill : Control
    {
        public Color Dot = Color.Empty;
        public Color PillBack = Theme.Surface;
        public Color PillFore = Theme.Muted;
        public int Radius = 11;

        public Pill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.SmallBold;
            Height = 24;
        }

        public void SetState(string text, Color dot, Color back, Color fore)
        {
            Text = text;
            Dot = dot;
            PillBack = back;
            PillFore = fore;
            Invalidate();
        }

        public int PreferredWidth()
        {
            Size s = TextRenderer.MeasureText(Text ?? "", Font, new Size(1000, 40), TextFormatFlags.NoPadding);
            return s.Width + (Dot == Color.Empty ? 26 : 40);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, new SolidBrush(PillBack), r, Radius);
            using (Pen p = new Pen(Theme.Tint(PillFore, 55))) Theme.DrawRound(g, p, r, Radius);
            int x = 12;
            if (Dot != Color.Empty)
            {
                using (SolidBrush b = new SolidBrush(Dot)) g.FillEllipse(b, x, Height / 2 - 3, 7, 7);
                using (SolidBrush glow = new SolidBrush(Theme.Tint(Dot, 55))) g.FillEllipse(glow, x - 2, Height / 2 - 5, 11, 11);
                x += 15;
            }
            TextRenderer.DrawText(g, Text ?? "", Font,
                new Rectangle(x, 0, Width - x - 8, Height), PillFore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    public sealed class Avatar : Control
    {
        public Color Accent = Theme.Cyan;

        public Avatar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int s = Math.Min(Width, Height) - 2;
            Rectangle r = new Rectangle((Width - s) / 2, (Height - s) / 2, s, s);
            using (SolidBrush glow = new SolidBrush(Theme.Tint(Accent, 45)))
                g.FillEllipse(glow, r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
            using (LinearGradientBrush br = new LinearGradientBrush(r,
                Theme.Mix(Accent, Theme.Indigo, 0.35f), Theme.Mix(Accent, Color.Black, 0.15f), 45f))
                g.FillEllipse(br, r);
            string initial = string.IsNullOrEmpty(Text) ? "?" : Text.Substring(0, 1).ToUpperInvariant();
            using (Font f = new Font("Segoe UI Semibold", Math.Max(9f, s * 0.38f), FontStyle.Bold))
            {
                Size ts = TextRenderer.MeasureText(initial, f, new Size(100, 100), TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, initial, f,
                    new Rectangle(r.X, r.Y + (r.Height - ts.Height) / 2, r.Width, ts.Height),
                    Color.FromArgb(10, 16, 28), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
        }
    }
}
