// SaveDeck - themed prompt and progress dialogs.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace SaveDeck
{
    public sealed class PromptDialog : Form
    {
        private ModernTextBox box;

        private PromptDialog(string title, string label, string initial)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            KeyPreview = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            ClientSize = new Size(460, 190);
            DoubleBuffered = true;

            Label heading = new Label();
            heading.Text = title;
            heading.Font = Theme.H3;
            heading.ForeColor = Theme.Text;
            heading.BackColor = Color.Transparent;
            heading.SetBounds(24, 20, 400, 22);
            Controls.Add(heading);

            Label l = new Label();
            l.Text = label;
            l.Font = Theme.Small;
            l.ForeColor = Theme.Muted;
            l.BackColor = Color.Transparent;
            l.SetBounds(24, 46, 410, 20);
            Controls.Add(l);

            box = new ModernTextBox();
            box.Text = initial ?? "";
            box.SetBounds(24, 72, 412, 42);
            Controls.Add(box);

            ModernButton ok = new ModernButton();
            ok.Text = "OK";
            ok.Kind = ButtonKind.Primary;
            ok.Accent = Theme.Cyan;
            ok.SetBounds(248, 132, 90, 38);
            Controls.Add(ok);

            ModernButton cancel = new ModernButton();
            cancel.Text = "Cancel";
            cancel.Kind = ButtonKind.Ghost;
            cancel.SetBounds(346, 132, 90, 38);
            Controls.Add(cancel);

            ok.Click += delegate { Accept(); };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            box.Inner.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Accept(); }
            };

            Shown += delegate { box.FocusInput(); };
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };
        }

        private void Accept()
        {
            DialogResult = DialogResult.OK;
            Close();
        }

        public static string Ask(IWin32Window owner, string title, string label, string initial)
        {
            using (PromptDialog d = new PromptDialog(title, label, initial))
            {
                if (d.ShowDialog(owner) != DialogResult.OK) return null;
                return d.box.Text.Trim();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                Theme.BgTop, Theme.Bg, 90f))
                e.Graphics.FillRectangle(br, ClientRectangle);
            using (LinearGradientBrush strip = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), 4), Theme.Cyan, Theme.Violet, 0f))
                e.Graphics.FillRectangle(strip, new Rectangle(0, 0, Width, 4));
            base.OnPaint(e);
        }
    }

    public sealed class ProgressDialog : Form
    {
        private Label status;
        private MarqueeBar bar;

        private ProgressDialog(string title)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ControlBox = false;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Body;
            ClientSize = new Size(500, 160);
            DoubleBuffered = true;

            Label heading = new Label();
            heading.Text = title;
            heading.Font = Theme.H3;
            heading.ForeColor = Theme.Text;
            heading.BackColor = Color.Transparent;
            heading.SetBounds(24, 22, 450, 22);
            Controls.Add(heading);

            status = new Label();
            status.Text = "Working...";
            status.AutoEllipsis = true;
            status.Font = Theme.Small;
            status.ForeColor = Theme.Muted;
            status.BackColor = Color.Transparent;
            status.SetBounds(24, 50, 450, 22);
            Controls.Add(status);

            bar = new MarqueeBar();
            bar.Accent = Theme.Cyan;
            bar.SetBounds(24, 86, 450, 10);
            Controls.Add(bar);

            Label hint = new Label();
            hint.Text = "This can take a few seconds. Do not close this window.";
            hint.Font = Theme.Small;
            hint.ForeColor = Theme.Faint;
            hint.BackColor = Color.Transparent;
            hint.SetBounds(24, 112, 450, 20);
            Controls.Add(hint);

            Shown += delegate { bar.Start(); };
            FormClosed += delegate { bar.Stop(); };
        }

        public static T Run<T>(IWin32Window owner, string title, Func<Action<string>, T> work, out Exception failure)
        {
            using (ProgressDialog dlg = new ProgressDialog(title))
            {
                T result = default(T);
                Exception error = null;

                dlg.Shown += delegate
                {
                    Thread t = new Thread(delegate()
                    {
                        try
                        {
                            result = work(dlg.Report);
                        }
                        catch (Exception ex)
                        {
                            error = ex;
                        }
                        finally
                        {
                            dlg.SafeClose();
                        }
                    });
                    t.IsBackground = true;
                    t.Start();
                };

                dlg.ShowDialog(owner);
                failure = error;
                return result;
            }
        }

        private void Report(string text)
        {
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    status.Text = string.IsNullOrEmpty(text) ? "Working..." : text;
                }));
            }
            catch { }
        }

        private void SafeClose()
        {
            try
            {
                BeginInvoke(new MethodInvoker(delegate { Close(); }));
            }
            catch { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                Theme.BgTop, Theme.Bg, 90f))
                e.Graphics.FillRectangle(br, ClientRectangle);
            using (LinearGradientBrush strip = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), 4), Theme.Cyan, Theme.Indigo, 0f))
                e.Graphics.FillRectangle(strip, new Rectangle(0, 0, Width, 4));
            base.OnPaint(e);
        }
    }
}
