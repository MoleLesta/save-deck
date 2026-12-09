// SaveDeck - folder picker navigation and live preview logic.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SaveDeck
{
    public sealed partial class FolderPickerDialog
    {
        private string currentPath = "";
        private string pendingPath = "";
        private readonly List<string> history = new List<string>();
        private int historyIndex = -1;
        private bool populating;

        private void InitializePath(string startPath)
        {
            string dir = NormalizePath(startPath);
            if (dir == null) dir = NormalizePath(SafeFolder(Environment.SpecialFolder.UserProfile));
            if (dir == null) dir = NormalizePath(Environment.SystemDirectory);
            if (dir == null)
            {
                FlashError("No folder could be opened.");
                return;
            }
            Navigate(dir, true);
        }

        private string NormalizePath(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string s = raw.Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2).Trim();
            try { s = Environment.ExpandEnvironmentVariables(s); } catch { }
            if (s.Length == 0) return null;
            try
            {
                if (!Path.IsPathRooted(s))
                {
                    string basis = string.IsNullOrEmpty(currentPath)
                        ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : currentPath;
                    s = Path.Combine(basis, s);
                }
                if (File.Exists(s)) s = Path.GetDirectoryName(s);
                string full = Path.GetFullPath(s);
                if (full.Length > 3) full = full.TrimEnd('\\');
                if (!Directory.Exists(full)) return null;
                return full;
            }
            catch { return null; }
        }

        private void Navigate(string raw, bool record)
        {
            string dir = NormalizePath(raw);
            if (dir == null)
            {
                FlashError("That folder does not exist:\n" + (raw ?? ""));
                return;
            }

            try { Directory.GetDirectories(dir); }
            catch (Exception ex)
            {
                FlashError("This folder cannot be opened:\n" + ex.Message);
                return;
            }

            currentPath = dir;
            if (record)
            {
                if (historyIndex < history.Count - 1)
                    history.RemoveRange(historyIndex + 1, history.Count - historyIndex - 1);
                if (history.Count == 0 || !PathsEqual(history[history.Count - 1], dir))
                    history.Add(dir);
                historyIndex = history.Count - 1;
            }

            pathBox.Text = dir;
            pendingPath = dir;
            Populate(dir);
            UpdateNav();
            UpdateHint();
        }

        private void Populate(string dir)
        {
            populating = true;
            folderList.BeginUpdate();
            try
            {
                folderList.Items.Clear();
                DirectoryInfo info = new DirectoryInfo(dir);
                DirectoryInfo[] dirs = info.GetDirectories();
                Array.Sort(dirs, delegate(DirectoryInfo a, DirectoryInfo b)
                {
                    return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });

                foreach (DirectoryInfo d in dirs)
                {
                    bool link = false;
                    try { link = Junction.IsJunction(d.FullName); } catch { }
                    string modified = "";
                    try { modified = d.LastWriteTime.ToString("yyyy-MM-dd  HH:mm"); } catch { }
                    ListViewItem item = new ListViewItem(d.Name);
                    item.SubItems.Add(link ? "Link" : "Folder");
                    item.SubItems.Add(modified);
                    item.Tag = d.FullName;
                    folderList.Items.Add(item);
                }
                folderList.SelectedItems.Clear();
                listTitle.Text = dir.ToUpperInvariant() + "   -   " + folderList.Items.Count + " folder(s)";
            }
            catch (Exception ex)
            {
                listTitle.Text = "CANNOT LIST THIS FOLDER";
                hintPill.SetState("ACCESS DENIED", Theme.Red, Theme.Tint(Theme.Red, 24), Theme.Red);
                hintLabel.ForeColor = Theme.Red;
                hintLabel.Text = ex.Message;
            }
            finally
            {
                folderList.EndUpdate();
                populating = false;
            }
            ResizeHintPill();
        }

        private void SyncPendingFromSelection()
        {
            if (populating) return;
            if (folderList.SelectedItems.Count > 0)
                pendingPath = folderList.SelectedItems[0].Tag as string;
            else
                pendingPath = currentPath;
            UpdateHint();
        }

        private void OpenSelected()
        {
            if (folderList.SelectedItems.Count == 0) return;
            string target = folderList.SelectedItems[0].Tag as string;
            if (!string.IsNullOrEmpty(target)) Navigate(target, true);
        }

        private void GoBack()
        {
            if (historyIndex <= 0) return;
            historyIndex--;
            Navigate(history[historyIndex], false);
        }

        private void GoUp()
        {
            try
            {
                DirectoryInfo parent = Directory.GetParent(currentPath);
                if (parent == null) return;
                Navigate(parent.FullName, true);
            }
            catch { }
        }

        private void UpdateNav()
        {
            backButton.Enabled = historyIndex > 0;
            bool hasParent = false;
            try { hasParent = Directory.GetParent(currentPath) != null; } catch { }
            upButton.Enabled = hasParent;
        }

        private void UpdateHint()
        {
            if (string.IsNullOrEmpty(pendingPath))
            {
                selectButton.Enabled = false;
                return;
            }
            selectButton.Enabled = true;

            if (mode == FolderPickMode.Import)
            {
                FolderPreview p = FolderScan.ForImport(pendingPath, titleId);
                if (p.SaveFound)
                {
                    string size = p.Bytes > 0 ? "  -  " + FileUtil.FormatBytes(p.Bytes) : "";
                    if (p.SavesBroken || p.StorageBroken)
                    {
                        string which = p.SavesBroken ? "saves" : "storage";
                        hintPill.SetState("BROKEN LINK", Theme.Red, Theme.Tint(Theme.Red, 24), Theme.Red);
                        hintLabel.ForeColor = Theme.Muted;
                        hintLabel.Text = p.TitleFolder + "\nThe \"" + which +
                            "\" folder is a junction whose target is missing. Repair or re-pick the real folder." +
                            (p.SavesBroken ? "" : "  Saves are present.");
                    }
                    else if (p.HasSaves && !p.SavesHaveFiles)
                    {
                        hintPill.SetState("SAVES EMPTY", Theme.Amber, Theme.Tint(Theme.Amber, 24), Theme.Amber);
                        hintLabel.ForeColor = Theme.Muted;
                        hintLabel.Text = p.TitleFolder + "\nThe saves folder is empty" +
                            (p.HasStorage ? (p.StorageHaveFiles ? " (storage has files)." : " and storage is empty too.") : " and storage is missing.") +
                            "\nIf you copied a profile with Explorer, its junctioned saves may not have copied. Pick the original folder instead.";
                    }
                    else if (!p.HasSaves)
                    {
                        hintPill.SetState("NO SAVES", Theme.Amber, Theme.Tint(Theme.Amber, 24), Theme.Amber);
                        hintLabel.ForeColor = Theme.Muted;
                        hintLabel.Text = p.TitleFolder + "\nThere is no saves folder here, so the game would start a new save." +
                            (p.HasStorage ? "  Storage is present." : "");
                    }
                    else
                    {
                        string what = p.HasStorage
                            ? (p.StorageHaveFiles ? "saves + storage ready" : "saves ready, storage empty")
                            : "saves ready, storage missing";
                        string linkNote = "";
                        if (p.SavesLinkTarget.Length > 0 || p.StorageLinkTarget.Length > 0 || p.TitleLinkTarget.Length > 0)
                        {
                            string target = p.SavesLinkTarget.Length > 0 ? p.SavesLinkTarget :
                                            p.StorageLinkTarget.Length > 0 ? p.StorageLinkTarget : p.TitleLinkTarget;
                            linkNote = "\nLinked to " + FileUtil.CompactPath(target) + " - the import copies it privately.";
                        }
                        hintPill.SetState("SAVE FOUND", Theme.Green, Theme.Tint(Theme.Green, 24), Theme.Green);
                        hintLabel.ForeColor = Theme.Muted;
                        hintLabel.Text = p.TitleFolder + "\n" + what + size + "." + linkNote +
                            (linkNote.Length == 0 ? "  settings.ini, temp and crash logs are skipped." : "");
                    }
                }
                else
                {
                    hintPill.SetState("NO SAVE HERE", Theme.Amber, Theme.Tint(Theme.Amber, 24), Theme.Amber);
                    hintLabel.ForeColor = Theme.Muted;
                    hintLabel.Text = "No " + titleId + " save folder (with saves/storage) here or one level below.\n" +
                        "Open the folder that contains it, or paste the full path above and press Enter.";
                }
            }
            else if (mode == FolderPickMode.Runner)
            {
                FolderPreview p = FolderScan.ForRunner(pendingPath);
                if (p.HasRunnerExe)
                {
                    selectButton.Enabled = true;
                    hintPill.SetState("RUNNER DETECTED", Theme.Green, Theme.Tint(Theme.Green, 24), Theme.Green);
                    hintLabel.ForeColor = Theme.Muted;
                    hintLabel.Text = "the runner executable found.  This is a valid runner folder.\n" + p.Directory;
                }
                else
                {
                    selectButton.Enabled = false;
                    hintPill.SetState("NOT A RUNNER", Theme.Amber, Theme.Tint(Theme.Amber, 24), Theme.Amber);
                    hintLabel.ForeColor = Theme.Muted;
                    hintLabel.Text = "the runner executable was not found in this folder.\n" +
                        "Pick the folder that also contains series-x.cmd and the bin folder.";
                }
            }
            else
            {
                hintPill.SetState("FOLDER READY", Theme.Indigo, Theme.Tint(Theme.Indigo, 24), Theme.Indigo);
                hintLabel.ForeColor = Theme.Muted;
                hintLabel.Text = pendingPath + "\nPress \"Select this folder\" to use it.";
            }
            ResizeHintPill();
        }

        private void FlashError(string message)
        {
            hintPill.SetState("PATH ERROR", Theme.Red, Theme.Tint(Theme.Red, 26), Theme.Red);
            hintLabel.ForeColor = Theme.Red;
            hintLabel.Text = message;
            if (!string.IsNullOrEmpty(currentPath)) pathBox.Text = currentPath;
            ResizeHintPill();
        }

        private void ResizeHintPill()
        {
            int fy = Math.Max(24, ClientSize.Height - 132 + 14);
            int width = Math.Min(280, Math.Max(100, hintPill.PreferredWidth()));
            hintPill.SetBounds(24, fy, width, 24);
        }

        private static bool PathsEqual(string a, string b)
        {
            return string.Equals((a ?? "").TrimEnd('\\'), (b ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            base.OnKeyDown(e);
        }
    }
}
