// SaveDeck - palette, fonts and drawing helpers.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SaveDeck
{
    internal static class Theme
    {
        // Dark glass gaming theme: deep charcoal glass surfaces with cyan/violet
        // neon accents (matches the approved mockup).
        public static readonly Color Bg = Color.FromArgb(10, 12, 16);
        public static readonly Color BgTop = Color.FromArgb(16, 19, 26);
        public static readonly Color Card = Color.FromArgb(22, 26, 35);
        public static readonly Color CardAlt = Color.FromArgb(28, 34, 46);
        public static readonly Color Surface = Color.FromArgb(34, 40, 54);
        public static readonly Color SurfaceHover = Color.FromArgb(46, 54, 72);
        public static readonly Color Border = Color.FromArgb(58, 66, 84);
        public static readonly Color BorderSoft = Color.FromArgb(40, 46, 60);

        public static readonly Color Text = Color.FromArgb(232, 236, 243);
        public static readonly Color Muted = Color.FromArgb(148, 163, 184);
        public static readonly Color Faint = Color.FromArgb(110, 122, 142);

        public static readonly Color Cyan = Color.FromArgb(45, 212, 238);
        public static readonly Color Indigo = Color.FromArgb(129, 140, 248);
        public static readonly Color Violet = Color.FromArgb(167, 139, 250);
        public static readonly Color Green = Color.FromArgb(52, 211, 153);
        public static readonly Color Amber = Color.FromArgb(251, 191, 36);
        public static readonly Color Red = Color.FromArgb(248, 113, 113);
        public static readonly Color Blue = Color.FromArgb(96, 165, 250);
        public static readonly Color Pink = Color.FromArgb(244, 114, 182);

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

        // Shared solid brushes: painting used to allocate (and leak) a new SolidBrush
        // per row/control on every repaint. These live for the app's lifetime.
        private static readonly Dictionary<int, SolidBrush> brushCache = new Dictionary<int, SolidBrush>();

        public static Brush Brush(Color color)
        {
            int key = color.ToArgb();
            SolidBrush brush;
            if (!brushCache.TryGetValue(key, out brush))
            {
                brush = new SolidBrush(color);
                brushCache[key] = brush;
            }
            return brush;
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
                int text = ColorRef(Color.FromArgb(232, 236, 243));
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
