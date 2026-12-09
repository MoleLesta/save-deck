// SaveDeck - palette, fonts and drawing helpers.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SaveDeck
{
    internal static class Theme
    {
        // Light studio theme: off-white surfaces, charcoal text, deepened accents
        // (tuned for contrast on light backgrounds).
        public static readonly Color Bg = Color.FromArgb(247, 248, 250);
        public static readonly Color BgTop = Color.FromArgb(238, 240, 245);
        public static readonly Color Card = Color.FromArgb(255, 255, 255);
        public static readonly Color CardAlt = Color.FromArgb(247, 248, 250);
        public static readonly Color Surface = Color.FromArgb(236, 239, 245);
        public static readonly Color SurfaceHover = Color.FromArgb(226, 232, 242);
        public static readonly Color Border = Color.FromArgb(209, 213, 224);
        public static readonly Color BorderSoft = Color.FromArgb(226, 230, 238);

        public static readonly Color Text = Color.FromArgb(22, 25, 32);
        public static readonly Color Muted = Color.FromArgb(91, 100, 114);
        public static readonly Color Faint = Color.FromArgb(138, 147, 163);

        public static readonly Color Cyan = Color.FromArgb(8, 145, 178);
        public static readonly Color Indigo = Color.FromArgb(79, 70, 229);
        public static readonly Color Violet = Color.FromArgb(124, 58, 237);
        public static readonly Color Green = Color.FromArgb(5, 150, 105);
        public static readonly Color Amber = Color.FromArgb(217, 119, 6);
        public static readonly Color Red = Color.FromArgb(220, 38, 38);
        public static readonly Color Blue = Color.FromArgb(37, 99, 235);
        public static readonly Color Pink = Color.FromArgb(219, 39, 119);

        public static readonly Font H1 = new Font("Segoe UI Semibold", 21f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font H2 = new Font("Segoe UI Semibold", 13f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font H3 = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font Body = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font BodyBold = new Font("Segoe UI Semibold", 10f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font Small = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font SmallBold = new Font("Segoe UI Semibold", 9f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font Mono = new Font("Consolas", 9f, FontStyle.Regular, GraphicsUnit.Point);

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (radius <= 0) { p.AddRectangle(r); return p; }
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Brush b, Rectangle r, int radius)
        {
            using (GraphicsPath p = Round(r, radius)) g.FillPath(b, p);
        }

        public static void DrawRound(Graphics g, Pen pen, Rectangle r, int radius)
        {
            using (GraphicsPath p = Round(r, radius)) g.DrawPath(pen, p);
        }

        public static void FillGradient(Graphics g, Rectangle r, Color a, Color b, int radius)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height)), a, b, 20f))
            using (GraphicsPath p = Round(r, radius)) g.FillPath(br, p);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f; if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static Color Tint(Color c, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B);
        }

        // Stable per-name color so each profile gets its own accent.
        public static Color NameColor(string name)
        {
            if (string.IsNullOrEmpty(name)) return Cyan;
            Color[] palette = new Color[] { Cyan, Indigo, Violet, Green, Amber, Blue, Pink };
            int hash = 0;
            for (int i = 0; i < name.Length; i++) hash = hash * 31 + char.ToUpperInvariant(name[i]);
            return palette[(hash & 0x7fffffff) % palette.Length];
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // Dark title bar on Windows 10 1809+ / Windows 11.
        public static void DarkTitleBar(Form form)
        {
            try
            {
                if (form == null || !form.IsHandleCreated) return;
                int on = 1;
                if (DwmSetWindowAttribute(form.Handle, 20, ref on, 4) != 0)
                    DwmSetWindowAttribute(form.Handle, 19, ref on, 4);

                // Windows 11: tint the caption with the app palette instead of the OS accent.
                int caption = ColorRef(BgTop);
                int border = ColorRef(BorderSoft);
                int text = ColorRef(Color.FromArgb(22, 25, 32));
                DwmSetWindowAttribute(form.Handle, 35, ref caption, 4);
                DwmSetWindowAttribute(form.Handle, 34, ref border, 4);
                DwmSetWindowAttribute(form.Handle, 36, ref text, 4);
            }
            catch { }
        }

        private static int ColorRef(Color c)
        {
            return (c.B << 16) | (c.G << 8) | c.R;
        }
    }
}
