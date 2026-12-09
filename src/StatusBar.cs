// SaveDeck - live status strip, marquee bar and small glyph helpers.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SaveDeck
{
    public sealed class LiveStatusBar : Control
    {
        private readonly Timer timer;
        private float phase;
        private bool busy;
        private Color tone = Theme.Green;

        public LiveStatusBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.BgTop;
            Font = Theme.Body;
            Height = 40;
            timer = new Timer();
            timer.Interval = 45;
            timer.Tick += delegate
            {
                phase += 0.18f;
                if (phase > 6.283f) phase -= 6.283f;
                Invalidate();
            };
        }

        public bool Busy
        {
            get { return busy; }
            set
            {
                busy = value;
                if (value) timer.Start(); else { timer.Stop(); phase = 0f; }
                Invalidate();
            }
        }

        public void SetStatus(string text, Color color, bool isBusy)
        {
            Text = text ?? "";
            tone = color;
            Busy = isBusy;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                Theme.BgTop, Theme.Bg, 90f))
                g.FillRectangle(br, ClientRectangle);
            using (Pen p = new Pen(Theme.BorderSoft)) g.DrawLine(p, 0, 0, Width, 0);

            float pulse = busy ? (float)(0.5 + 0.5 * Math.Sin(phase)) : 0.35f;
            Rectangle glow = new Rectangle(18 - (int)(pulse * 5), Height / 2 - 6 - (int)(pulse * 5), 13 + (int)(pulse * 10), 13 + (int)(pulse * 10));
            using (SolidBrush b = new SolidBrush(Theme.Tint(tone, (int)(35 + pulse * 55))))
                g.FillEllipse(b, glow);
            using (SolidBrush b = new SolidBrush(tone)) g.FillEllipse(b, 21, Height / 2 - 3, 7, 7);

            string hint = busy ? "Working..." : "Live";
            int hintW = TextRenderer.MeasureText(hint, Theme.SmallBold, new Size(200, 30), TextFormatFlags.NoPadding).Width + 24;
            TextRenderer.DrawText(g, Text ?? "", Font,
                new Rectangle(38, 0, Math.Max(10, Width - 48 - hintW), Height), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            Rectangle badge = new Rectangle(Width - hintW - 10, Height / 2 - 9, hintW, 18);
            Theme.FillRound(g, new SolidBrush(Theme.Tint(tone, 22)), badge, 9);
            using (Pen p = new Pen(Theme.Tint(tone, 70))) Theme.DrawRound(g, p, badge, 9);
            TextRenderer.DrawText(g, hint, Theme.SmallBold, badge, tone,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    public sealed class MarqueeBar : Control
    {
        private readonly Timer timer;
        private float offset;
        public Color Accent = Theme.Cyan;

        public MarqueeBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = 8;
            timer = new Timer();
            timer.Interval = 16;
            timer.Tick += delegate
            {
                offset += 0.9f;
                if (offset > Width + 80) offset = -80;
                Invalidate();
            };
        }

        public void Start() { timer.Start(); }
        public void Stop() { timer.Stop(); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 1, Width - 1, Height - 3);
            Theme.FillRound(g, new SolidBrush(Theme.Tint(Theme.Bg, 200)), r, r.Height / 2);
            int w = Math.Max(70, Width / 3);
            int x = (int)offset - w;
            Rectangle bar = new Rectangle(x, r.Y, w, r.Height);
            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(bar.X, bar.Y, Math.Max(1, bar.Width), Math.Max(1, bar.Height)),
                Theme.Tint(Accent, 0), Accent, 0f))
            {
                ColorBlend blend = new ColorBlend(3);
                blend.Colors = new Color[] { Theme.Tint(Accent, 0), Accent, Theme.Tint(Accent, 0) };
                blend.Positions = new float[] { 0f, 0.5f, 1f };
                br.InterpolationColors = blend;
                using (GraphicsPath p = Theme.Round(bar, bar.Height / 2))
                {
                    Region old = g.Clip;
                    g.SetClip(r);
                    g.FillPath(br, p);
                    g.Clip = old;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    internal static class Glyphs
    {
        public static void Folder(Graphics g, Rectangle r, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int tabW = (int)(r.Width * 0.45);
            int tabH = Math.Max(3, (int)(r.Height * 0.22));
            Rectangle tab = new Rectangle(r.X + 1, r.Y + (int)(r.Height * 0.22), tabW, tabH + 4);
            Rectangle body = new Rectangle(r.X, r.Y + tab.Height - 1, r.Width - 1, r.Height - tab.Height);
            using (SolidBrush b = new SolidBrush(Theme.Tint(color, 160)))
            {
                using (GraphicsPath p = Theme.Round(tab, 2)) g.FillPath(b, p);
                using (GraphicsPath p = Theme.Round(body, 3)) g.FillPath(b, p);
            }
            using (Pen p = new Pen(Theme.Tint(color, 220), 1f))
                Theme.DrawRound(g, p, body, 3);
        }

        public static void Check(Graphics g, Rectangle r, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen p = new Pen(color, Math.Max(1.8f, r.Width / 8f)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLines(p, new Point[]
                {
                    new Point(r.Left + r.Width / 6, r.Top + r.Height / 2),
                    new Point(r.Left + (int)(r.Width * 0.42), r.Top + (int)(r.Height * 0.72)),
                    new Point(r.Right - r.Width / 6, r.Top + r.Height / 4)
                });
            }
        }
    }
}
