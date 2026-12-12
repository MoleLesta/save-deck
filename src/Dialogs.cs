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

    /// <summary>
    /// Passcode confirmation for deliberate maintenance actions (NOT deletion):
    /// a fresh 6-digit code is generated each time and the confirm button stays
    /// disabled until the user types exactly that code. Same friction as the
    /// permanent backup-delete dialog, but deliberately dressed in calm
    /// cyan/green maintenance colors - the red/amber danger styling is
    /// reserved exclusively for deleting profiles and backups, so a routine
    /// cleanup never looks like a profile deletion at first glance.
    /// </summary>
    public sealed class CodeConfirmDialog : Form
    {
        private bool confirmed;

        public static bool Show(IWin32Window owner, string title, string bodyText, string confirmText)
        {
            CodeConfirmDialog dialog = new CodeConfirmDialog(title, bodyText, confirmText);
            using (dialog)
            {
                dialog.ShowDialog(owner);
                return dialog.confirmed;
            }
        }

        private CodeConfirmDialog(string title, string bodyText, string confirmText)
        {
            string code;
            using (System.Security.Cryptography.RandomNumberGenerator rng =
                System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                byte[] bytes = new byte[4];
                rng.GetBytes(bytes);
                int value = Math.Abs(BitConverter.ToInt32(bytes, 0) % 900000) + 100000;
                code = value.ToString("D6");
            }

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
            // Generous height: the body text must never clip mid-sentence at
            // large display scaling - a cut-off warning reads as a threat.
            ClientSize = new Size(520, 424);
            DoubleBuffered = true;

            Label heading = new Label();
            heading.Text = title;
            heading.Font = Theme.H2;
            heading.ForeColor = Theme.Cyan;
            heading.BackColor = Color.Transparent;
            heading.SetBounds(24, 18, 472, 28);
            Controls.Add(heading);

            Label body = new Label();
            body.Font = Theme.Small;
            body.ForeColor = Theme.Muted;
            body.BackColor = Color.Transparent;
            body.SetBounds(24, 52, 472, 196);
            body.Text = bodyText;
            Controls.Add(body);

            Label prompt = new Label();
            prompt.Text = "To confirm, type this code:";
            prompt.Font = Theme.SmallBold;
            prompt.ForeColor = Theme.Text;
            prompt.BackColor = Color.Transparent;
            prompt.SetBounds(24, 256, 472, 18);
            Controls.Add(prompt);

            Label codeLabel = new Label();
            codeLabel.Text = code;
            codeLabel.Font = new Font("Consolas", 20f, FontStyle.Bold, GraphicsUnit.Point);
            codeLabel.ForeColor = Theme.Cyan;
            codeLabel.BackColor = Color.Transparent;
            codeLabel.SetBounds(24, 278, 472, 32);
            Controls.Add(codeLabel);

            TextBox entry = new TextBox();
            entry.Font = new Font("Consolas", 14f, FontStyle.Regular, GraphicsUnit.Point);
            entry.BackColor = Theme.CardAlt;
            entry.ForeColor = Theme.Text;
            entry.BorderStyle = BorderStyle.FixedSingle;
            entry.SetBounds(24, 318, 220, 32);
            Controls.Add(entry);

            ModernButton confirmButton = new ModernButton();
            confirmButton.Text = confirmText;
            confirmButton.Kind = ButtonKind.Primary;
            confirmButton.Accent = Theme.Cyan;
            confirmButton.Font = Theme.SmallBold;
            confirmButton.SetBounds(24, 364, 228, 44);
            confirmButton.Enabled = false;
            confirmButton.Click += delegate { confirmed = true; Close(); };
            Controls.Add(confirmButton);

            ModernButton cancelButton = new ModernButton();
            cancelButton.Text = "Cancel";
            cancelButton.Kind = ButtonKind.Secondary;
            cancelButton.Accent = Theme.Muted;
            cancelButton.Font = Theme.SmallBold;
            cancelButton.SetBounds(268, 364, 228, 44);
            cancelButton.Click += delegate { confirmed = false; Close(); };
            Controls.Add(cancelButton);

            entry.TextChanged += delegate
            {
                confirmButton.Enabled = string.Equals(entry.Text.Trim(), code, StringComparison.Ordinal);
            };
            entry.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && confirmButton.Enabled)
                {
                    e.SuppressKeyPress = true;
                    confirmed = true;
                    Close();
                }
            };
            ActiveControl = entry;

            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; confirmed = false; Close(); }
            };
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
                new Rectangle(0, 0, Math.Max(1, Width), 4), Theme.Cyan, Theme.Green, 0f))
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
