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

        // Official multicolor "G" geometry (48x48 viewBox paths), filled per segment:
        // yellow base silhouette, then red top, green bottom-right, blue right + bar.
        private const string GoogleGYellow = "M43.611 20.083H42V20H24v8h11.303c-1.649 4.657-6.08 8-11.303 8-6.627 0-12-5.373-12-12s5.373-12 12-12c3.059 0 5.842 1.154 7.961 3.039l5.657-5.657C34.64 6.624 29.486 4 24 4 12.955 4 4 12.955 4 24s8.955 20 20 20 20-8.955 20-20c0-1.341-.138-2.65-.389-3.917z";
        private const string GoogleGRed = "M6.306 14.691l6.571 4.819C14.655 15.108 18.961 12 24 12c3.059 0 5.842 1.154 7.961 3.039l5.657-5.657C34.64 6.624 29.486 4 24 4 16.318 4 9.656 8.337 6.306 14.691z";
        private const string GoogleGGreen = "M24 44c5.166 0 9.86-1.977 13.409-5.192l-6.19-5.238C29.211 35.091 26.715 36 24 36c-5.202 0-9.619-3.317-11.283-7.946l-6.522 5.025C9.505 39.556 16.227 44 24 44z";
        private const string GoogleGBlue = "M43.611 20.083H42V20H24v8h11.303c-.792 2.237-2.231 4.166-4.087 5.571-.001 0-.001 0-.001.001l6.19 5.238C36.971 39.205 44 34 44 24c0-1.341-.138-2.65-.389-3.917z";

        private static void DrawGoogleG(Graphics g, Rectangle bounds, bool on)
        {
            int size = Math.Min(bounds.Width, bounds.Height) - 8;
            if (size < 8) size = 8;
            float scale = size / 48f;
            float ox = bounds.X + (bounds.Width - size) / 2f;
            float oy = bounds.Y + (bounds.Height - size) / 2f;
            Color yellow = on ? Color.FromArgb(251, 188, 5) : Color.FromArgb(170, 170, 170);
            Color red = on ? Color.FromArgb(234, 67, 53) : Color.FromArgb(170, 170, 170);
            Color green = on ? Color.FromArgb(52, 168, 83) : Color.FromArgb(170, 170, 170);
            Color blue = on ? Color.FromArgb(66, 133, 244) : Color.FromArgb(170, 170, 170);
            FillSvgPath(g, GoogleGYellow, yellow, scale, ox, oy);
            FillSvgPath(g, GoogleGRed, red, scale, ox, oy);
            FillSvgPath(g, GoogleGGreen, green, scale, ox, oy);
            FillSvgPath(g, GoogleGBlue, blue, scale, ox, oy);
        }

        private static void FillSvgPath(Graphics g, string d, Color color, float scale, float ox, float oy)
        {
            using (System.Drawing.Drawing2D.GraphicsPath path = ParseSvgPath(d, scale, ox, oy))
            using (SolidBrush b = new SolidBrush(color))
                g.FillPath(b, path);
        }

        // Minimal SVG path parser for the logo paths above (M/H/V/C/c/S/s/L/l/Z).
        private static System.Drawing.Drawing2D.GraphicsPath ParseSvgPath(string d, float scale, float ox, float oy)
        {
            System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath();
            Func<float, float, PointF> pt = delegate(float x, float y) { return new PointF(ox + x * scale, oy + y * scale); };
            float curX = 0, curY = 0, startX = 0, startY = 0;
            float prevCx = 0, prevCy = 0;
            bool hasPrevCubic = false;
            char cmd = '\0';
            int i = 0;
            while (i < d.Length)
            {
                while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
                if (i >= d.Length) break;
                if (char.IsLetter(d[i]))
                {
                    cmd = d[i++];
                    if (cmd == 'Z' || cmd == 'z')
                    {
                        path.CloseFigure();
                        curX = startX; curY = startY;
                        hasPrevCubic = false;
                        continue;
                    }
                }
                bool rel = char.IsLower(cmd);
                char up = char.ToUpperInvariant(cmd);
                if (up == 'M')
                {
                    float x = ReadNum(d, ref i), y = ReadNum(d, ref i);
                    if (rel) { x += curX; y += curY; }
                    curX = x; curY = y; startX = x; startY = y;
                    path.StartFigure();
                    path.AddLine(pt(curX, curY), pt(curX, curY));
                    cmd = rel ? 'l' : 'L';
                    hasPrevCubic = false;
                }
                else if (up == 'L')
                {
                    float x = ReadNum(d, ref i), y = ReadNum(d, ref i);
                    if (rel) { x += curX; y += curY; }
                    path.AddLine(pt(curX, curY), pt(x, y));
                    curX = x; curY = y; hasPrevCubic = false;
                }
                else if (up == 'H')
                {
                    float x = ReadNum(d, ref i);
                    if (rel) x += curX;
                    path.AddLine(pt(curX, curY), pt(x, curY));
                    curX = x; hasPrevCubic = false;
                }
                else if (up == 'V')
                {
                    float y = ReadNum(d, ref i);
                    if (rel) y += curY;
                    path.AddLine(pt(curX, curY), pt(curX, y));
                    curY = y; hasPrevCubic = false;
                }
                else if (up == 'C')
                {
                    float x1 = ReadNum(d, ref i), y1 = ReadNum(d, ref i);
                    float x2 = ReadNum(d, ref i), y2 = ReadNum(d, ref i);
                    float x = ReadNum(d, ref i), y = ReadNum(d, ref i);
                    if (rel) { x1 += curX; y1 += curY; x2 += curX; y2 += curY; x += curX; y += curY; }
                    path.AddBezier(pt(curX, curY), pt(x1, y1), pt(x2, y2), pt(x, y));
                    prevCx = x2; prevCy = y2; hasPrevCubic = true;
                    curX = x; curY = y;
                }
                else if (up == 'S')
                {
                    float x2 = ReadNum(d, ref i), y2 = ReadNum(d, ref i);
                    float x = ReadNum(d, ref i), y = ReadNum(d, ref i);
                    if (rel) { x2 += curX; y2 += curY; x += curX; y += curY; }
                    float x1 = hasPrevCubic ? 2 * curX - prevCx : curX;
                    float y1 = hasPrevCubic ? 2 * curY - prevCy : curY;
                    path.AddBezier(pt(curX, curY), pt(x1, y1), pt(x2, y2), pt(x, y));
                    prevCx = x2; prevCy = y2; hasPrevCubic = true;
                    curX = x; curY = y;
                }
                else break;
            }
            return path;
        }

        private static float ReadNum(string d, ref int i)
        {
            while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
            int start = i;
            if (i < d.Length && (d[i] == '-' || d[i] == '+')) i++;
            bool dot = false;
            while (i < d.Length && (char.IsDigit(d[i]) || d[i] == '.'))
            {
                if (d[i] == '.') { if (dot) break; dot = true; }
                i++;
            }
            float v;
            return float.TryParse(d.Substring(start, i - start),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0f;
        }
    }

    public sealed class CardPanel : Panel
    {
        public Color Accent = Color.Empty;
        public int Radius = 14;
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
                Theme.FillRound(g, new SolidBrush(Theme.Tint(Color.Black, 34)), new Rectangle(2, 6, Width - 4, Height - 8), Radius);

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
