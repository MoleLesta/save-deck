using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SaveDeck
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            // Single instance: two windows would race the data junction, backups and settings.
            bool created;
            using (Mutex mutex = new Mutex(true, "SaveDeck-SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("SaveDeck is already running.", "SaveDeck",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    LogError(e.Exception);
                    MessageBox.Show(e.Exception.Message, "SaveDeck", MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                try
                {
                    Application.Run(new MainForm());
                }
                catch (Exception ex)
                {
                    LogError(ex);
                    MessageBox.Show(ex.Message, "SaveDeck", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static void LogError(Exception ex)
        {
            try
            {
                string dir = AppPaths.ConfigDir;
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + ex + Environment.NewLine);
            }
            catch { }
        }
    }
}
