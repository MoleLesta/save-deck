// SaveDeck - wiring, config sync, profile refresh and live status.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace SaveDeck
{
    public sealed partial class MainForm
    {
        private void WireActions()
        {
            browseRunnerButton.Click += BrowseRunner;
            runnerBox.Inner.KeyDown += RunnerKeyDown;
            runnerPill.Click += delegate { OpenRunnerPage(); };
            runnerPill.MouseUp += RunnerPillMouseUp;
            runnerTip = new ToolTip();
            runnerTip.SetToolTip(runnerPill,
                "Runner version. Click to open the release page; right-click to check again.");
            checkUpdateButton.Click += delegate { CheckRunnerUpdates(true); };
            installUpdateButton.Click += delegate { InstallRunnerUpdate(); };

            newButton.Click += NewProfile;
            importButton.Click += ImportProfile;
            duplicateButton.Click += DuplicateProfile;
            renameButton.Click += RenameProfile;
            deleteButton.Click += DeleteProfile;
            purgeButton.Click += CleanDeleted;

            setActiveButton.Click += SetActiveProfile;
            openDataButton.Click += OpenActiveFolder;
            backupsButton.Click += OpenBackups;
            launchButton.Click += LaunchGame;
            profilesLaunchButton.Click += LaunchGame; // Profiles-tab shortcut: literally the same action
            list.DoubleClick += ListDoubleClick;
            list.SelectedIndexChanged += delegate { UpdateSelectedInfo(); };
            consoleSeg.SelectionChanged += SeriesChanged;
            displaySeg.SelectionChanged += DisplayChanged;
            frameGenSeg.SelectionChanged += FrameGenChanged;
            repairComponentsButton.Click += RepairRunnerComponents;
            cleanCacheButton.Click += delegate { CleanCacheClicked(); };
            refreshCacheButton.Click += delegate { RefreshCacheScan(true); };
            openCacheButton.Click += delegate { OpenCacheFolder(); };
            if (launchTip != null)
            {
                launchTip.SetToolTip(cleanCacheButton,
                    "Delete cache files the current runner has not touched since it was installed.\n" +
                    "Only pipelines/shaders entries from previous runner versions are removed;\n" +
                    "anything still needed is rebuilt by the runner on demand.");
                launchTip.SetToolTip(refreshCacheButton, "Measure the runner cache again");
                launchTip.SetToolTip(openCacheButton, "Open the runner cache folder in Explorer");
            }
            fpsCapSelect.SelectionChanged += FpsCapChanged;
            fpsToggle.CheckedChanged += FpsOverlayChanged;
            hideMapCursorToggle.CheckedChanged += HideMapCursorChanged;
            controllerPromptsToggle.CheckedChanged += ControllerPromptsChanged;
            FormClosing += FormClosingHandler;

            liveTimer = new Timer();
            liveTimer.Interval = 1500;
            liveTimer.Tick += delegate { RefreshLiveState(); };
            liveTimer.Start();
        }

        private void SyncControlsFromConfig()
        {
            loading = true;
            runnerBox.Text = manager.RunnerDir;
            consoleSeg.SetSelectedSilent(config.SeriesX ? 0 : 1);
            int idx = Array.IndexOf(Modes, Manager.NormalizeDisplayMode(config.DisplayMode));
            displaySeg.SetSelectedSilent(idx < 0 ? 0 : idx);
            frameGenSeg.SetSelectedSilent(Manager.FrameGenIndex(config.FrameGen));
            fpsCapSelect.SetSelectedSilent(FpsCapIndexFromValue(config.FrameRateCap));
            UpdateFrameGenUi();
            fpsToggle.SetCheckedSilent(config.FpsOverlay);
            hideMapCursorToggle.SetCheckedSilent(config.HideMapCursor);
            controllerPromptsToggle.SetCheckedSilent(config.ControllerPrompts);
            loading = false;
        }

        private static string ModeLabel(int index)
        {
            if (index >= 1) return "Fullscreen (borderless)";
            return "Windowed";
        }

        private void SeriesChanged(object sender, EventArgs e)
        {
            if (loading) return;
            config.SeriesX = consoleSeg.SelectedIndex == 0;
            SaveConfig();
            SetStatus("Console set to " + (config.SeriesX ? "Xbox Series X" : "Xbox Series S") + ".", Theme.Cyan, false);
        }

        private void DisplayChanged(object sender, EventArgs e)
        {
            if (loading) return;
            config.DisplayMode = Modes[Math.Max(0, Math.Min(Modes.Length - 1, displaySeg.SelectedIndex))];
            SaveConfig();
            SetStatus("Start display mode: " + ModeLabel(displaySeg.SelectedIndex) + ".", Theme.Violet, false);
        }

        private void FrameGenChanged(object sender, EventArgs e)
        {
            if (loading) return;
            config.FrameGen = Manager.FrameGenFromIndex(frameGenSeg.SelectedIndex);
            SaveConfig();
            UpdateFrameGenUi();
            string fg = Manager.NormalizeFrameGen(config.FrameGen);
            SetStatus(fg == "off"
                ? "DLSS Frame Generation off."
                : "DLSS Frame Generation set to " + fg + ". It will apply on the next launch.",
                fg == "off" ? Theme.Muted : Theme.Green, false);
        }

        private void FpsCapChanged(object sender, EventArgs e)
        {
            if (loading) return;
            config.FrameRateCap = FpsCapValueFromIndex(fpsCapSelect.SelectedIndex);
            SaveConfig();
            string cap = Manager.NormalizeFrameRateCap(config.FrameRateCap);
            SetStatus(cap == "default"
                ? "FPS cap: default (options.ini / 60)."
                : "FPS cap set to " + cap + " FPS. It will apply on the next launch.",
                cap == "default" ? Theme.Muted : Theme.Cyan, false);
        }

        private static int FpsCapIndexFromValue(string value)
        {
            string v = Manager.NormalizeFrameRateCap(value);
            if (v == "30") return 1;
            if (v == "40") return 2;
            if (v == "60") return 3;
            if (v == "72") return 4;
            if (v == "90") return 5;
            if (v == "120") return 6;
            if (v == "144") return 7;
            if (v == "165") return 8;
            if (v == "240") return 9;
            return 0;
        }

        private static string FpsCapValueFromIndex(int index)
        {
            switch (index)
            {
                case 1: return "30";
                case 2: return "40";
                case 3: return "60";
                case 4: return "72";
                case 5: return "90";
                case 6: return "120";
                case 7: return "144";
                case 8: return "165";
                case 9: return "240";
                default: return "default";
            }
        }

        private void UpdateFrameGenUi()
        {
            string fg = Manager.NormalizeFrameGen(config.FrameGen);
            FrameGenStatusInfo st = manager.GetFrameGenStatus(fg, lastGameRunning || launching);
            frameGenStatusLabel.Text = st.Text;
            frameGenStatusLabel.ForeColor = st.Tone;
            if (repairComponentsButton != null)
            {
                List<string> missing = RunnerInstaller.MissingRunnerComponents(manager.RunnerDir);
                repairComponentsButton.Visible = missing.Count > 0;
                bool dlssMissing = false;
                foreach (string comp in missing)
                    if (string.Equals(comp, "bin\\dlss", StringComparison.OrdinalIgnoreCase))
                        dlssMissing = true;
                repairComponentsButton.Text = dlssMissing
                    ? "Install DLSS files" : "Install missing files";
                repairComponentsButton.Enabled = !(lastGameRunning || launching);
            }
        }

        /// <summary>Silent startup healing: when component files are missing and the
        /// previous-runner backup still has them, restore just those files right
        /// away (local copy only — never a download, never while the game runs,
        /// never overwriting anything). Anything left missing keeps the one-click
        /// repair button available on the Launch tab.</summary>
        private void AutoRepairMissingComponentsFromBackup()
        {
            try
            {
                if (!manager.IsReady) return;
                if (ProcessUtil.GameIsRunning()) return;
                if (RunnerInstaller.MissingRunnerComponents(manager.RunnerDir).Count == 0) return;
                ComponentRepairResult result =
                    RunnerInstaller.RepairMissingComponentsFromBackup(
                        manager.RunnerDir, delegate { }, null);
                if (result != null && result.Ok && result.FilesCopied > 0)
                    SetStatus("Missing runner files restored automatically from the " +
                        "previous runner backup (" + result.FilesCopied + " files).",
                        Theme.Green, false);
            }
            catch { /* the Launch-tab button remains for a manual retry */ }
            UpdateFrameGenUi();
        }

        /// <summary>One-click automatic repair of missing runner component files
        /// (DLSS/FSR/D3D12): from the previous-runner backup when possible, else
        /// from the installed version's checksum-verified FULL package.</summary>
        private void RepairRunnerComponents(object sender, EventArgs e)
        {
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before installing missing runner files.",
                    "Install missing files", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (RunnerInstaller.MissingRunnerComponents(manager.RunnerDir).Count == 0)
            {
                UpdateFrameGenUi();
                return;
            }

            Exception failure;
            ComponentRepairResult result = ProgressDialog.Run<ComponentRepairResult>(this,
                "Installing missing runner files",
                delegate(Action<string> report)
                {
                    return RunnerInstaller.RepairMissingComponents(
                        manager.RunnerDir, runnerInfo, report, null);
                }, out failure);
            if (failure != null)
            {
                MessageBox.Show(this, failure.Message, "Install missing files failed",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetStatus("Installing the missing runner files failed. Nothing was changed.",
                    Theme.Amber, false);
                UpdateFrameGenUi();
                return;
            }
            SetStatus("Missing runner files installed from " +
                (result != null && result.Source.Length > 0 ? result.Source : "the runner package") +
                " (" + (result != null ? result.FilesCopied : 0) + " files).",
                Theme.Green, false);
            UpdateFrameGenUi();
        }

        // ---- Runner cache card ----

        private void RefreshCacheScan()
        {
            RefreshCacheScan(false);
        }

        /// <summary>Background cache measurement (the folder can hold ~200k files, so
        /// this never runs on the UI thread). A scan younger than 20 seconds is
        /// reused unless forced; a request made mid-scan is queued for one
        /// follow-up pass so a runner-folder change is never lost.</summary>
        private void RefreshCacheScan(bool force)
        {
            RefreshCacheScan(force, false);
        }

        private void RefreshCacheScan(bool force, bool promptAfterUpdate)
        {
            if (cacheGroup == null) return;
            if (promptAfterUpdate) cachePromptAfterUpdate = true;
            if (cacheScanBusy)
            {
                cacheRescanPending = true;
                return;
            }
            if (!force && cacheScan != null && cacheScannedAt != DateTime.MinValue &&
                (DateTime.Now - cacheScannedAt).TotalSeconds < 20)
                return;
            if (!manager.IsReady)
            {
                cacheScan = null;
                UpdateCacheUi(null);
                return;
            }

            cacheScanBusy = true;
            int token = ++cacheToken;
            string runnerDir = manager.RunnerDir;
            if (cacheBreakdownLabel != null)
                cacheBreakdownLabel.Text = "Measuring the runner cache...";
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                CacheScan scan = null;
                try { scan = CacheCare.Scan(runnerDir, DateTime.MinValue); }
                catch { scan = null; }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (token != cacheToken) return;
                        cacheScanBusy = false;
                        cacheScan = scan;
                        cacheScannedAt = DateTime.Now;
                        UpdateCacheUi(scan);
                        if (cacheRescanPending)
                        {
                            cacheRescanPending = false;
                            RefreshCacheScan(true);
                            return;
                        }
                        if (cacheCleanPending)
                        {
                            cacheCleanPending = false;
                            ShowCleanCachePreview();
                            return;
                        }
                        if (cachePromptAfterUpdate)
                        {
                            cachePromptAfterUpdate = false;
                            if (scan != null && scan.StaleCount > 0)
                                SetStatus("Runner cache: " + FileUtil.FormatBytes(scan.StaleBytes) +
                                    " from the previous runner version is now stale. " +
                                    "Open the Launch tab to clean it.", Theme.Amber, false);
                        }
                    }));
                }
                catch { }
            });
        }

        private void UpdateCacheUi(CacheScan scan)
        {
            if (cacheGroup == null) return;
            bool running = lastGameRunning || launching;
            bool busy = cacheScanBusy;
            if (refreshCacheButton != null) refreshCacheButton.Enabled = !busy;

            if (scan == null || !scan.Exists)
            {
                if (cacheTotalPill != null)
                    cacheTotalPill.SetState("CACHE -", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Faint);
                if (cacheBreakdownLabel != null)
                    cacheBreakdownLabel.Text = cacheScanBusy
                        ? "Measuring the runner cache..."
                        : "No cache folder found under the runner folder.";
                if (cacheStaleLabel != null) cacheStaleLabel.Text = "";
                if (cacheFreeLabel != null) cacheFreeLabel.Text = "";
                if (cleanCacheButton != null) cleanCacheButton.Visible = false;
                if (openCacheButton != null) openCacheButton.Enabled = !busy;
                return;
            }

            const long lowFree = 10L * 1024 * 1024 * 1024;
            const long criticalFree = 5L * 1024 * 1024 * 1024;
            bool lowDisk = scan.DriveFreeBytes >= 0 && scan.DriveFreeBytes < lowFree;
            bool criticalDisk = scan.DriveFreeBytes >= 0 && scan.DriveFreeBytes < criticalFree;

            if (cacheTotalPill != null)
            {
                if (criticalDisk)
                    cacheTotalPill.SetState("CACHE " + FileUtil.FormatBytes(scan.TotalBytes),
                        Theme.Red, Theme.Tint(Theme.Red, 22), Theme.Red);
                else if (lowDisk)
                    cacheTotalPill.SetState("CACHE " + FileUtil.FormatBytes(scan.TotalBytes),
                        Theme.Amber, Theme.Tint(Theme.Amber, 22), Theme.Amber);
                else
                    cacheTotalPill.SetState("CACHE " + FileUtil.FormatBytes(scan.TotalBytes),
                        Theme.Cyan, Theme.Tint(Theme.Cyan, 22), Theme.Cyan);
            }

            if (cacheBreakdownLabel != null)
            {
                string text = "dstorage " + FileUtil.FormatBytes(scan.DstorageBytes) +
                    "  •  pipelines " + FileUtil.FormatBytes(scan.PipelinesBytes) +
                    "  •  shaders " + FileUtil.FormatBytes(scan.ShadersBytes) +
                    "  •  images " + FileUtil.FormatBytes(scan.ImagesBytes);
                if (scan.OtherBytes > 0)
                    text += "  •  other " + FileUtil.FormatBytes(scan.OtherBytes);
                cacheBreakdownLabel.Text = text;
            }

            string version = runnerInfo != null && runnerInfo.Found && runnerInfo.DisplayVersion.Length > 0
                ? runnerInfo.DisplayVersion : "the current runner";
            if (cacheStaleLabel != null)
            {
                if (scan.StaleCount > 0)
                {
                    cacheStaleLabel.ForeColor = Theme.Amber;
                    cacheStaleLabel.Text = "≈" + FileUtil.FormatBytes(scan.StaleBytes) +
                        " (" + scan.StaleCount + " files) is stale from before " + version +
                        " - safe to clean, the runner rebuilds what it needs.";
                }
                else if (scan.Cutoff == DateTime.MinValue)
                {
                    cacheStaleLabel.ForeColor = Theme.Faint;
                    cacheStaleLabel.Text = "Stale check unavailable (runner install date unknown).";
                }
                else
                {
                    cacheStaleLabel.ForeColor = Theme.Green;
                    cacheStaleLabel.Text = "No stale cache - everything was used since " + version + " was installed.";
                }
            }

            if (cacheFreeLabel != null)
            {
                if (scan.DriveFreeBytes >= 0)
                {
                    cacheFreeLabel.ForeColor = criticalDisk ? Theme.Red : lowDisk ? Theme.Amber : Theme.Faint;
                    cacheFreeLabel.Text = "Disk free: " + FileUtil.FormatBytes(scan.DriveFreeBytes) +
                        (criticalDisk
                            ? " - critically low! The runner needs room to rebuild its cache."
                            : lowDisk
                                ? " - low. The runner needs room to rebuild its cache."
                                : "");
                }
                else
                {
                    cacheFreeLabel.ForeColor = Theme.Faint;
                    cacheFreeLabel.Text = "";
                }
            }

            if (cleanCacheButton != null)
            {
                cleanCacheButton.Visible = scan.StaleCount > 0;
                cleanCacheButton.Enabled = !running && !busy && scan.StaleCount > 0;
                if (launchTip != null)
                    launchTip.SetToolTip(cleanCacheButton, running
                        ? "Close the game before cleaning the cache."
                        : "Delete ≈" + FileUtil.FormatBytes(scan.StaleBytes) + " (" + scan.StaleCount +
                          " files) the runner has not touched since " + version +
                          " was installed. You will see a preview first.");
            }
            if (openCacheButton != null) openCacheButton.Enabled = !busy;
        }

        private void CleanCacheClicked()
        {
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before cleaning its cache.",
                    "Clean stale cache", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (cacheScanBusy || cacheScan == null)
            {
                cacheCleanPending = true;
                RefreshCacheScan(true);
                return;
            }
            ShowCleanCachePreview();
        }

        private void ShowCleanCachePreview()
        {
            CacheScan scan = cacheScan;
            if (scan == null || scan.StaleCount == 0) return;
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before cleaning its cache.",
                    "Clean stale cache", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string version = runnerInfo != null && runnerInfo.Found && runnerInfo.DisplayVersion.Length > 0
                ? runnerInfo.DisplayVersion : "the current runner";
            string when = scan.Cutoff == DateTime.MinValue
                ? "the runner was installed"
                : scan.Cutoff.ToString("yyyy-MM-dd HH:mm");
            // Step 1 - a calm preview first (the same style as the runner-update
            // confirmation). The passcode box must never be the first thing the
            // user sees: it belongs to the permanent-deletion flow visually in
            // every other app, and borrowing that look for a routine cleanup
            // frightened exactly the person it was meant to protect.
            string preview = "Clean stale runner cache?\n\n" +
                "Files: " + scan.StaleCount.ToString("N0") + " (" + FileUtil.FormatBytes(scan.StaleBytes) + ")\n" +
                "Runner " + version + " was installed " + when + ". Only cache files " +
                "untouched since then are listed - leftovers from the previous runner version.\n\n" +
                "Only these two folders are affected:\n" +
                CacheCare.CacheDirFor(manager.RunnerDir) + "\\pipelines\\\n" +
                CacheCare.CacheDirFor(manager.RunnerDir) + "\\shaders\\\n\n" +
                "Never touched: your saves, profiles and backups - they live in " +
                "data\\ and profiles\\, which are not in this list. Also untouched: " +
                "dstorage, images and the live cache indexes.\n" +
                "If a deleted entry is still needed, the runner rebuilds it on demand.\n\n" +
                "Clean now?";
            // One calm preview is the only gate: these are regenerable cache
            // files, not saves, so no passcode belongs in this interaction.
            // (Passcodes stay reserved for permanently deleting backups.)
            if (MessageBox.Show(this, preview, "Clean stale cache",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                SetStatus("Stale cache cleaning cancelled. Nothing was deleted.", Theme.Faint, false);
                return;
            }
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this, "Close the game before cleaning its cache.",
                    "Clean stale cache", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            CacheScan victim = cacheScan;
            Exception failure;
            CacheCleanResult result = ProgressDialog.Run<CacheCleanResult>(this, "Cleaning stale cache",
                delegate(Action<string> report)
                {
                    return CacheCare.CleanStale(victim, report);
                }, out failure);
            if (failure != null)
            {
                MessageBox.Show(this, failure.Message, "Clean stale cache failed",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetStatus("Cleaning the stale cache failed. Nothing was changed.", Theme.Amber, false);
                RefreshCacheScan(true);
                return;
            }
            int deleted = result != null ? result.FilesDeleted : 0;
            long freed = result != null ? result.BytesFreed : 0;
            int errors = result != null ? result.Errors : 0;
            SetStatus("Stale cache cleaned: " + deleted + " files, " +
                FileUtil.FormatBytes(freed) + " freed" +
                (errors > 0 ? " (" + errors + " could not be deleted - close the game and retry)" : "") + ".",
                errors > 0 ? Theme.Amber : Theme.Green, false);
            RefreshCacheScan(true);
        }

        private void OpenCacheFolder()
        {
            try
            {
                string dir = CacheCare.CacheDirFor(manager.RunnerDir);
                if (string.IsNullOrEmpty(dir)) return;
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex) { ShowError("Open cache folder", ex); }
        }

        private void FpsOverlayChanged(object sender, EventArgs e)
        {
            if (loading) return;
            config.FpsOverlay = fpsToggle.Checked;
            SaveConfig();
            SetStatus(config.FpsOverlay
                ? "FPS counter on. The runner draws one line in the upper-left corner; F9 cycles it in game."
                : "FPS counter off.", Theme.Green, false);
        }

        private void HideMapCursorChanged(object sender, EventArgs e)
        {
            if (loading) return;
            config.HideMapCursor = hideMapCursorToggle.Checked;
            SaveConfig();
            SetStatus(config.HideMapCursor
                ? "Hide map cursor on: the world-map cursor is hidden and map mouse controls are disabled."
                : "Hide map cursor off: the world-map cursor follows the mouse.",
                config.HideMapCursor ? Theme.Amber : Theme.Cyan, false);
        }

        private void ControllerPromptsChanged(object sender, EventArgs e)
        {
            if (loading) return;
            config.ControllerPrompts = controllerPromptsToggle.Checked;
            SaveConfig();
            SetStatus(config.ControllerPrompts
                ? "Controller prompts on: Xbox button prompts are forced, so keyboard key-caps never show."
                : "Controller prompts off: prompts follow the last device used.",
                config.ControllerPrompts ? Theme.Green : Theme.Muted, false);
        }

        private void SaveConfig()
        {
            config.Save(AppPaths.ConfigFile);
        }

        private string RunnerBaseLabel()
        {
            if (runnerInfo == null || !runnerInfo.Found) return "Runner not found";
            if (runnerInfo.Version.Length == 0) return "Runner version unknown";
            string label = "Runner " + runnerInfo.DisplayVersion;
            if (runnerInfo.Channel.Length > 0) label += "  -  " + runnerInfo.Channel;
            else if (runnerInfo.FlavorLabel.Length > 0) label += "  -  " + runnerInfo.FlavorLabel;
            return label;
        }

        private string RunnerShortLabel()
        {
            if (runnerInfo == null || !runnerInfo.Found) return "Runner not found";
            if (runnerInfo.Version.Length == 0) return "Runner version unknown";
            return "Runner " + runnerInfo.DisplayVersion;
        }

        private void SetRunnerStatus(string text, Color tone)
        {
            if (runnerStatusLabel == null) return;
            runnerStatusLabel.Text = text;
            runnerStatusLabel.ForeColor = tone;
        }

        private void RefreshRunnerInfo()
        {
            runnerInfo = RunnerUpdates.Detect(manager.RunnerDir);
            runnerUpdate = null;

            string baseLabel = RunnerBaseLabel();
            if (runnerInfo == null || !runnerInfo.Found)
            {
                runnerPill.SetState("Runner not found", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Muted);
                SetRunnerStatus("not found - pick folder", Theme.Amber);
            }
            else if (runnerInfo.Version.Length == 0)
            {
                runnerPill.SetState("Runner version unknown", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Muted);
                SetRunnerStatus("version unknown", Theme.Amber);
            }
            else
            {
                runnerPill.SetState(baseLabel, Theme.Cyan, Theme.Tint(Theme.Cyan, 22), Theme.Cyan);
                SetRunnerStatus(runnerInfo.DisplayVersion + " - checking...", Theme.Muted);
            }
            runnerPill.Visible = true;

            bool canCheck = runnerInfo != null && runnerInfo.Found && runnerInfo.Version.Length > 0;
            checkUpdateButton.Visible = canCheck;
            checkUpdateButton.Enabled = canCheck;
            checkUpdateButton.Text = "Check update";
            installUpdateButton.Visible = canCheck;
            installUpdateButton.Enabled = false;
            installUpdateButton.Text = "Update runner";

            if (runnerInfo != null)
            {
                string tip = runnerInfo.Version.Length > 0 ? "Local runner " + runnerInfo.DisplayVersion : "Runner";
                if (runnerInfo.Channel.Length > 0) tip += "  (" + runnerInfo.Channel + ")";
                else if (runnerInfo.FlavorLabel.Length > 0) tip += "  (" + runnerInfo.FlavorLabel + ")";
                if (runnerInfo.Branch.Length > 0)
                {
                    tip += "\nBranch: " + runnerInfo.Branch;
                    if (runnerInfo.Commit.Length > 0)
                        tip += " @ " + runnerInfo.Commit.Substring(0, Math.Min(10, runnerInfo.Commit.Length));
                }
                if (runnerInfo.RepoUrl.Length > 0) tip += "\n" + runnerInfo.RepoUrl;
                tip += "\nClick to open the release page; right-click to check again.";
                runnerTip.SetToolTip(runnerPill, tip);
            }
            LayoutHeader();
        }

        private void CheckRunnerUpdates()
        {
            CheckRunnerUpdates(false);
        }

        private void CheckRunnerUpdates(bool manual)
        {
            if (updateCheckBusy) return;
            if (runnerInfo == null || !runnerInfo.Found || runnerInfo.Version.Length == 0)
            {
                if (manual)
                    SetStatus("The runner version is unknown, so updates cannot be checked.", Theme.Amber, false);
                return;
            }

            updateCheckBusy = true;
            updateCheckManual = manual;
            RunnerInfo info = runnerInfo;
            string label = "Runner " + info.DisplayVersion + "  -  checking...";
            runnerPill.SetState(label, Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Muted);
            SetRunnerStatus(RunnerShortLabel() + " - checking...", Theme.Muted);
            checkUpdateButton.Enabled = false;
            installUpdateButton.Enabled = false;
            LayoutHeader();

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                RunnerUpdate update = RunnerUpdates.Check(info);
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        updateCheckBusy = false;
                        if (!object.ReferenceEquals(runnerInfo, info)) return;
                        ApplyRunnerUpdate(update);
                    }));
                }
                catch { }
            });
        }

        private void ApplyRunnerUpdate(RunnerUpdate update)
        {
            runnerUpdate = update;
            if (update == null || runnerInfo == null) return;

            if (update.Failed)
            {
                string label = "Runner " + runnerInfo.DisplayVersion;
                if (runnerInfo.Channel.Length > 0) label += "  -  " + runnerInfo.Channel;
                else if (runnerInfo.FlavorLabel.Length > 0) label += "  -  " + runnerInfo.FlavorLabel;
                runnerPill.SetState(label, Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Muted);
                SetRunnerStatus("check failed", Theme.Amber);
                runnerTip.SetToolTip(runnerPill,
                    "Could not check GitHub for updates:\n" + update.Error +
                    "\nClick to open the PortWatch page; right-click to retry.");
                checkUpdateButton.Enabled = true;
                checkUpdateButton.Text = "Check update";
                installUpdateButton.Enabled = false;
                installUpdateButton.Text = "Update runner";
                if (updateCheckManual)
                    SetStatus("Could not check runner updates: " + update.Error, Theme.Amber, false);
            }
            else if (update.IsNewer)
            {
                string tag = update.LatestTag.Length > 0 ? update.LatestTag : update.LatestVersion;
                runnerPill.SetState("Runner " + tag + " available",
                    Theme.Amber, Theme.Tint(Theme.Amber, 26), Theme.Amber);
                SetRunnerStatus("update ready: " + tag, Theme.Amber);
                string tip = "Update available: " + (update.ReleaseName.Length > 0 ? update.ReleaseName : tag) +
                    "\nYou have " + runnerInfo.DisplayVersion + "; latest is " + tag +
                    "\nPackage: " + update.PackageLabel +
                    (update.PackageNote.Length > 0 ? "\n" + update.PackageNote : "") +
                    "\nPress \"Install " + tag + "\" to install, or click the pill to open the release page.";
                runnerTip.SetToolTip(runnerPill, tip);
                checkUpdateButton.Enabled = true;
                checkUpdateButton.Text = "Check update";
                installUpdateButton.Enabled = update.InstallAsset != null;
                installUpdateButton.Text = update.InstallAsset != null ? "Install " + tag : "No package";
                SetStatus("Runner update available: " + tag + "  -  you have " + runnerInfo.DisplayVersion +
                    ". Press \"Install " + tag + "\" to install it.", Theme.Amber, false);
            }
            else
            {
                string label = "Runner " + runnerInfo.DisplayVersion + "  -  up to date";
                runnerPill.SetState(label, Theme.Green, Theme.Tint(Theme.Green, 20), Theme.Green);
                string latest = update.LatestTag.Length > 0 ? update.LatestTag : "latest";
                SetRunnerStatus(runnerInfo.DisplayVersion + " - up to date", Theme.Green);
                runnerTip.SetToolTip(runnerPill,
                    "Latest GitHub release: " + (update.LatestTag.Length > 0 ? update.LatestTag : "unknown") +
                    "\nClick to open the release page; right-click to check again.");
                checkUpdateButton.Enabled = true;
                checkUpdateButton.Text = "Check update";
                installUpdateButton.Enabled = false;
                installUpdateButton.Text = "Up to date";
                if (updateCheckManual)
                    SetStatus("The runner is up to date at " + runnerInfo.DisplayVersion + ".", Theme.Green, false);
            }
            LayoutHeader();
        }

        private void InstallRunnerUpdate()
        {
            if (updateCheckBusy) return;
            if (runnerUpdate == null || runnerUpdate.InstallAsset == null || !runnerUpdate.IsNewer)
            {
                SetStatus("No installable update is ready. Press \"Check update\" first.", Theme.Amber, false);
                return;
            }
            if (ProcessUtil.GameIsRunning())
            {
                MessageBox.Show(this,
                    "Close the runner and the game before updating the runner.",
                    "Update runner", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (ProcessUtil.OtherProfileToolRunning())
            {
                MessageBox.Show(this,
                    "Close the other profile tool before updating the runner.",
                    "Update runner", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            RunnerAsset asset = runnerUpdate.InstallAsset;
            string flavor = asset.Flavor == "amd" ? "AMD"
                : asset.Flavor == "arc" ? "Intel Arc"
                : asset.Flavor == "linux" ? "Linux" : "NVIDIA";
            string oldVersion = runnerInfo.DisplayVersion;
            string newVersion = runnerUpdate.LatestTag.Length > 0
                ? runnerUpdate.LatestTag : "v" + runnerUpdate.LatestVersion;
            string text = "Update the runner in place?\n\n" +
                "Folder:\n" + manager.RunnerDir + "\n\n" +
                "Installed: " + oldVersion +
                (runnerInfo.FlavorLabel.Length > 0 ? " (" + runnerInfo.FlavorLabel + ")" : "") + "\n" +
                "Latest: " + newVersion + " (" + flavor + ")\n" +
                "Package: " + asset.Name + " - " + asset.DisplaySize + "\n" +
                (runnerUpdate.PackageNote.Length > 0 ? runnerUpdate.PackageNote + "\n" : "") +
                "\nProfiles, saves, the data junction, cache, mods, options.ini and game-dir.txt " +
                "stay untouched. Every profile is backed up first (if that fails, the update " +
                "is cancelled before anything changes), and a backup of the old runner files " +
                "is kept.\n\nContinue?";

            if (MessageBox.Show(this, text, "Update runner",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            Exception failure;
            string snapshotNote = "";
            RunnerInstallResult result = ProgressDialog.Run<RunnerInstallResult>(this,
                "Updating runner",
                delegate(Action<string> report)
                {
                    // Longevity gate: a verified snapshot of every profile exists before
                    // the runner files move. A failure here aborts the update with the
                    // runner completely untouched.
                    report("Backing up all profiles before the runner update...");
                    snapshotNote = manager.SnapshotAllProfiles("before runner update", report);
                    report("Profile backups ready: " + snapshotNote);
                    return RunnerInstaller.Install(manager.RunnerDir, runnerInfo, runnerUpdate, report);
                }, out failure);

            if (failure != null)
            {
                RunnerInstallException installError = failure as RunnerInstallException;
                string message = failure.Message;
                if (installError != null && installError.RolledBack)
                    message += "\n\nThe previous runner files are back in place.";
                MessageBox.Show(this, message, "Runner update failed",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetStatus("Runner update failed. The current runner was left unchanged.", Theme.Amber, false);
                RefreshRunnerInfo();
                CheckRunnerUpdates(false);
                return;
            }
            if (result == null || !result.Ok)
            {
                MessageBox.Show(this, "The runner update did not complete.", "Runner update failed",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                RefreshRunnerInfo();
                return;
            }

            string installed = result.NewVersion.Length > 0 ? "v" + result.NewVersion : newVersion;
            // Major runner upgrade with a new title ("key") folder: rename each
            // profile's old title folder in place (files untouched) so the new runner
            // finds the same saves under the new name. Backups need no migration.
            string titleNote = "";
            if (result.NewTitleId.Length > 0 &&
                !string.Equals(result.NewTitleId, manager.TitleId, StringComparison.OrdinalIgnoreCase))
            {
                string wasTitle = manager.TitleId;
                int migrated = manager.AdoptTitleId(result.NewTitleId);
                try { config.Save(AppPaths.ConfigFile); } catch { }
                titleNote = "\n\nThis runner uses a new title folder (" + wasTitle + " -> " +
                    result.NewTitleId + "). " + migrated +
                    (migrated == 1 ? " profile's save folder was renamed in place" : " profiles' save folders were renamed in place") +
                    " - the files inside did not change, and existing backups remain restorable.";
            }
            RefreshRunnerInfo();
            SetStatus("Runner updated to " + installed + ". First launch may recompile shaders.", Theme.Green, false);
            MessageBox.Show(this,
                "Runner updated to " + installed + ".\n\nProfiles and saves were not touched." +
                (snapshotNote.Length > 0 ? "\nBefore the update: " + snapshotNote : "") +
                (result.BackupPath.Length > 0 ? "\nBackup of the old runner: " + result.BackupPath : "") +
                titleNote +
                "\n\nThe first launch after a shader-heavy update may take several minutes." +
                "\n\nPrevious-version cache: open the Launch tab - files the old runner " +
                "left behind can now be cleaned from the Runner cache card.",
                "Runner updated", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshCacheScan(true, true);
            CheckRunnerUpdates(false);
            RefreshProfiles(config.ActiveProfile);
        }

        private void RunnerPillMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) CheckRunnerUpdates();
        }

        private void OpenRunnerPage()
        {
            // When the original source has disappeared, the release URL is dead; send
            // the user to the built-in PortWatch page instead of a 451/404 browser tab.
            if (runnerUpdate != null && runnerUpdate.Failed)
            {
                ShowPageKind(PagePortWatch);
                return;
            }
            string url = runnerUpdate != null && runnerUpdate.ReleaseUrl.Length > 0
                ? runnerUpdate.ReleaseUrl
                : runnerInfo != null && runnerInfo.RepoUrl.Length > 0
                    ? runnerInfo.RepoUrl
                    : "";
            if (url.Length == 0)
            {
                ShowPageKind(PagePortWatch);
                return;
            }
            try { Process.Start(url); }
            catch (Exception ex) { ShowError("Open runner page", ex); }
        }

        private void OpenExternalUrl(string url, string caption)
        {
            if (string.IsNullOrEmpty(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) { ShowError(caption, ex); }
        }

        private void RefreshPortWatch(bool manual)
        {
            if (portWatchBusy) return;
            portWatchBusy = true;
            portWatchLoaded = true;
            refreshPortWatchButton.Enabled = false;
            portWatchPill.SetState("CHECKING", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Muted);
            portWatchUpdated.Text = "Tracker: checking...";
            portWatchStats.Text = "Tracked builds: -   News: -   Recent removals: -";
            portWatchInstalledLabel.Text = "Installed runner source: checking...";
            portWatchInstalledDetail.Text = "";
            portWatchVodkaLabel.Text = "VODKA source: checking...";

            RunnerInfo info = runnerInfo;
            bool vodkaInstalled = Runners.IsVodka(Runners.DetectVodka(""));
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                PortWatchReport report = PortWatchProbe.Load(info, vodkaInstalled);
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        portWatchBusy = false;
                        refreshPortWatchButton.Enabled = true;
                        ApplyPortWatchReport(report, manual);
                    }));
                }
                catch { }
            });
        }

        private void ApplyPortWatchReport(PortWatchReport r, bool manual)
        {
            if (r == null) return;
            if (r.TrackerOk)
            {
                string when = FormatPortWatchTime(r.Updated);
                portWatchPill.SetState("TRACKER LIVE", Theme.Cyan, Theme.Tint(Theme.Cyan, 22), Theme.Cyan);
                portWatchUpdated.Text = "Tracker updated: " + (when.Length > 0 ? when : "recently");
                portWatchStats.Text = "Tracked builds: " + (r.Efforts >= 0 ? r.Efforts.ToString() : "-") +
                    "   News: " + (r.News >= 0 ? r.News.ToString() : "-") +
                    "   Recent removals: " + (r.Removals >= 0 ? r.Removals.ToString() : "-");
            }
            else
            {
                portWatchPill.SetState("TRACKER OFFLINE", Theme.Amber, Theme.Tint(Theme.Amber, 22), Theme.Amber);
                portWatchUpdated.Text = "Tracker: unavailable (" + r.TrackerError + ")";
                portWatchStats.Text = "Tracked builds: -   News: -   Recent removals: -";
            }

            portWatchInstalledLabel.Text = "Installed runner source: " + r.InstalledSource;
            portWatchInstalledDetail.Text = r.InstalledSourceDetail;
            Color sourceColor = r.InstalledSource == "LIVE" ? Theme.Green
                : r.InstalledSource == "BLOCKED" || r.InstalledSource == "NOT FOUND" || r.InstalledSource == "NO SOURCE"
                    ? Theme.Amber : Theme.Muted;
            portWatchInstalledLabel.ForeColor = sourceColor;

            portWatchVodkaLabel.Text = "VODKA source: " + r.VodkaSource +
                (r.VodkaInstalled ? "  -  installed locally" : "  -  not installed");
            portWatchVodkaLabel.ForeColor = r.VodkaSource.StartsWith("LIVE", StringComparison.Ordinal) ? Theme.Green : Theme.Amber;

            portWatchNote.Text = r.TakedownReported
                ? "PortWatch reports a takedown affecting the original runner source. Check there before updating a build."
                : "";
            if (manual)
                SetStatus("PortWatch status refreshed.", Theme.Cyan, false);
        }

        private static string FormatPortWatchTime(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            DateTime dt;
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
                return dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            return raw;
        }

        private void SetStatus(string text)
        {
            SetStatus(text, Theme.Cyan, false);
        }

        private void SetStatus(string text, Color tone, bool busy)
        {
            if (statusBar != null) statusBar.SetStatus(text, tone, busy);
        }

        private void RefreshProfiles(string selectName)
        {
            string keep = selectName;
            if (keep == null)
            {
                ProfileInfo current = SelectedProfile();
                if (current != null) keep = current.Name;
            }

            List<ProfileInfo> profiles = manager.ListProfiles();
            string active = manager.ActiveProfile();
            if (!string.IsNullOrEmpty(active)) config.ActiveProfile = active;

            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (ProfileInfo pi in profiles)
                {
                    ListViewItem item = new ListViewItem(pi.Name);
                    item.SubItems.Add(pi.IsActive ? "Yes" : "");
                    item.SubItems.Add(pi.HasTitle
                        ? (pi.SavesBroken ? "Broken" : pi.IsShared ? "Shared" : pi.HasSaves ? (pi.SavesHaveFiles ? "Yes" : "Empty") : "No")
                        : "-");
                    item.SubItems.Add(pi.HasTitle
                        ? (pi.StorageBroken ? "Broken" : pi.IsShared ? "Shared" : pi.HasStorage ? (pi.StorageHaveFiles ? "Yes" : "Empty") : "No")
                        : "-");
                    item.SubItems.Add(pi.SizeText);
                    item.SubItems.Add(pi.NewestStoryTime != DateTime.MinValue
                        ? pi.NewestStoryShort
                        : (pi.NewestSaveTime != DateTime.MinValue
                            ? pi.NewestSaveShort
                            : (pi.Modified == DateTime.MinValue ? "" : pi.Modified.ToString("yyyy-MM-dd HH:mm"))));
                    item.ToolTipText = pi.NewestStoryTime != DateTime.MinValue
                        ? "Story: " + pi.NewestStoryText +
                          (pi.NewestPlayerTime != DateTime.MinValue ? "   Player: " + pi.NewestPlayerText : "")
                        : (pi.NewestSaveTime != DateTime.MinValue ? "Newest: " + pi.NewestSaveText : "");
                    item.Tag = pi;
                    list.Items.Add(item);
                }
            }
            finally
            {
                list.EndUpdate();
            }

            // Fill every row's size up front (small save folders; keeps the table and the
            // active card from sitting on "..." while a worker races window creation).
            foreach (ListViewItem item in list.Items)
            {
                ProfileInfo sp = item.Tag as ProfileInfo;
                if (sp == null || sp.TitleDir == null) continue;
                try
                {
                    sp.SizeBytes = FileUtil.DirectorySize(Path.Combine(sp.TitleDir, "saves")) +
                                   FileUtil.DirectorySize(Path.Combine(sp.TitleDir, "storage"));
                    if (item.SubItems.Count > 4) item.SubItems[4].Text = sp.SizeText;
                }
                catch { }
            }

            int count = profiles.Count;
            countPill.SetState(count + (count == 1 ? " PROFILE" : " PROFILES"),
                Theme.Cyan, Theme.Tint(Theme.Cyan, 22), Theme.Cyan);
            purgeButton.Visible = manager.RetiredProfiles().Count > 0;
            UpdateActiveCard(profiles, active);

            ListViewItem toSelect = null;
            if (!string.IsNullOrEmpty(keep))
            {
                foreach (ListViewItem item in list.Items)
                {
                    ProfileInfo pi = (ProfileInfo)item.Tag;
                    if (string.Equals(pi.Name, keep, StringComparison.OrdinalIgnoreCase))
                    {
                        toSelect = item;
                        break;
                    }
                }
            }
            if (toSelect == null && list.Items.Count > 0) toSelect = list.Items[0];
            if (toSelect != null)
            {
                toSelect.Selected = true;
                toSelect.Focused = true;
                list.EnsureVisible(toSelect.Index);
            }

            SetStatus(count + " profile(s). Active: " + (string.IsNullOrEmpty(active) ? "none" : active),
                string.IsNullOrEmpty(active) ? Theme.Amber : Theme.Green, false);
            SaveConfig();
            UpdateFrameGenUi();
            RefreshLiveState();
        }

        private static void SetDataPill(Pill pill, string label, bool exists, bool hasFiles, bool broken, bool linked)
        {
            string text;
            Color tone;
            if (broken)
            {
                text = label + " BROKEN";
                tone = Theme.Red;
            }
            else if (!exists)
            {
                text = label + " MISSING";
                tone = Theme.Amber;
            }
            else if (linked)
            {
                text = label + " LINKED";
                tone = Theme.Violet;
            }
            else if (hasFiles)
            {
                text = label + " READY";
                tone = Theme.Green;
            }
            else
            {
                text = label + " EMPTY";
                tone = Theme.Amber;
            }
            pill.SetState(text, tone, Theme.Tint(tone, 20), tone);
        }

        private static string SaveDataText(ProfileInfo pi)
        {
            string text = pi.SizeText;
            if (pi.SavesBroken) return text + "  -  saves link is broken";
            if (!pi.HasSaves) return text + "  -  no saves folder (a new save will start)";
            if (!pi.SavesHaveFiles) return text + "  -  saves folder is empty (a new save will start)";
            if (pi.IsShared) return text + "  -  shared with \"" + pi.SharedWith + "\" (not a separate save)";
            if (pi.StorageBroken) return text + "  -  storage link is broken";
            if (!pi.HasStorage) return text + "  -  storage folder is missing";
            if (!pi.StorageHaveFiles) return text + "  -  storage is empty";
            if (pi.IsLinked) return text + "  -  linked, not a private copy";
            return text;
        }

        /// <summary>Two-line active-card summary: size/state, then the newest-save line.</summary>
        private static string ActiveSummaryText(ProfileInfo pi)
        {
            if (pi == null) return "";
            string line = "";
            if (pi.NewestStoryTime != DateTime.MinValue)
                line = "story " + pi.NewestStoryShort;
            if (pi.NewestPlayerTime != DateTime.MinValue && pi.NewestPlayerTime != pi.NewestStoryTime)
                line += (line.Length > 0 ? "   •   " : "") + "player " + pi.NewestPlayerShort;
            if (line.Length == 0)
            {
                line = NewestSaveSuffix(pi).Trim();
                if (line.StartsWith("-")) line = line.Substring(1).Trim();
            }
            return "Save data: " + SaveDataText(pi) + (line.Length > 0 ? "\r\n" + line : "");
        }

        /// <summary>
        /// Shows story progress separately from the small Player write, or the folder time
        /// when no save file exists.
        /// </summary>
        private static string NewestSaveSuffix(ProfileInfo pi)
        {
            if (pi == null) return "";
            string suffix = "";
            if (pi.NewestStoryTime != DateTime.MinValue)
                suffix = "  -  story " + pi.NewestStoryText;
            if (pi.NewestPlayerTime != DateTime.MinValue &&
                pi.NewestPlayerTime != pi.NewestStoryTime)
                suffix += "  -  player " + pi.NewestPlayerText;
            if (suffix.Length > 0) return suffix;
            if (pi.NewestSaveTime != DateTime.MinValue) return "  -  newest " + pi.NewestSaveText;
            if (pi.Modified != DateTime.MinValue) return "  -  updated " + pi.Modified.ToString("yyyy-MM-dd HH:mm");
            return "";
        }

        private static string ProfileStateLine(ProfileInfo pi)
        {
            if (pi.SavesBroken) return "saves link is broken";
            if (!pi.HasTitle) return "no save folder";
            if (!pi.HasSaves) return "saves folder missing";
            if (!pi.SavesHaveFiles) return "saves folder is empty (new game)";
            if (pi.IsShared) return "shared with \"" + pi.SharedWith + "\" (not a separate save)";
            if (pi.StorageBroken) return "save ready, storage link broken";
            if (!pi.HasStorage) return "save ready, storage missing";
            if (!pi.StorageHaveFiles) return "save ready, storage empty";
            if (pi.IsLinked) return "linked save (shared with another folder)";
            return "save ready";
        }

        private void UpdateActiveCard(List<ProfileInfo> profiles, string active)
        {
            ProfileInfo pi = null;
            if (!string.IsNullOrEmpty(active))
            {
                foreach (ProfileInfo p in profiles)
                    if (string.Equals(p.Name, active, StringComparison.OrdinalIgnoreCase)) { pi = p; break; }
            }

            if (string.IsNullOrEmpty(active))
            {
                if (activeSectionLabel != null) activeSectionLabel.Text = "ACTIVE PROFILE";
                activeLabel.Text = "No active profile";
                activeAvatar.Text = "?";
                activeAvatar.Accent = Theme.Faint;
                activePathLabel.Text = "Choose a profile and press Use selected.";
                activeStatePill.SetState("NOT LINKED", Theme.Amber, Theme.Tint(Theme.Amber, 22), Theme.Amber);
                savesPill.SetState("SAVES -", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Faint);
                storagePill.SetState("STORAGE -", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Faint);
                activeSizeLabel.Text = "";
                activeHeaderPill.SetState("NO ACTIVE PROFILE", Theme.Amber, Theme.Tint(Theme.Amber, 22), Theme.Amber);
            }
            else
            {
                if (activeSectionLabel != null) activeSectionLabel.Text = "ACTIVE PROFILE - the game uses this one";
                activeLabel.Text = active;
                activeAvatar.Text = active;
                Color tone = Theme.NameColor(active);
                activeAvatar.Accent = tone;
                string runnerName = Path.GetFileName(manager.RunnerDir.TrimEnd('\\'));
                activePathLabel.Text = (runnerName.Length == 0 ? "data" : runnerName + "\\data") + "  ->  profiles\\" + active +
                    (pi != null && pi.IsShared ? "  (shared with " + pi.SharedWith + ")"
                        : pi != null && pi.IsLinked ? "  (linked)" : "");
                Color linkTone = pi != null && pi.IsShared ? Theme.Red
                    : pi != null && pi.IsLinked ? Theme.Violet
                    : pi != null && pi.SaveReady ? Theme.Green : Theme.Amber;
                activeStatePill.SetState(pi != null && pi.IsShared ? "SHARED"
                    : pi != null && pi.IsLinked ? "LINKED" : "ACTIVE", linkTone,
                    Theme.Tint(linkTone, 22), linkTone);

                bool hasTitle = pi != null && pi.HasTitle;
                if (!hasTitle)
                {
                    savesPill.SetState("SAVES ?", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Faint);
                    storagePill.SetState("STORAGE ?", Theme.Faint, Theme.Tint(Theme.Faint, 18), Theme.Faint);
                }
                else
                {
                    SetDataPill(savesPill, "SAVES", pi.HasSaves, pi.SavesHaveFiles, pi.SavesBroken,
                        pi.SavesLinked || pi.TitleLinked || pi.IsShared);
                    SetDataPill(storagePill, "STORAGE", pi.HasStorage, pi.StorageHaveFiles, pi.StorageBroken,
                        pi.StorageLinked || pi.TitleLinked || pi.IsShared);
                }
                activeSizeLabel.Text = pi == null ? "" : ActiveSummaryText(pi);
                activeHeaderPill.SetState("ACTIVE: " + active.ToUpperInvariant(), tone, Theme.Tint(tone, 22), tone);
            }

            if (launchActiveLabel != null)
            {
                if (!string.IsNullOrEmpty(active))
                {
                    launchActiveLabel.Text = active;
                    launchActiveLabel.ForeColor = pi != null ? Theme.NameColor(active) : Theme.Text;
                    launchActiveSub.Text = pi == null ? "" : ActiveSummaryText(pi).Replace("\r\n", "  •  ");
                }
                else
                {
                    launchActiveLabel.Text = "No active profile";
                    launchActiveLabel.ForeColor = Theme.Amber;
                    launchActiveSub.Text = "Open Profiles, click one, then press Use selected.";
                }
            }

            UpdateSelectionChrome();
            activeStatePill.Width = Math.Min(140, Math.Max(96, activeStatePill.PreferredWidth()));
            savesPill.Width = 138;
            storagePill.Width = 196;
            LayoutHeader();
        }

        private void RefreshLiveState()
        {
            bool game = false;
            bool tools = false;
            try { ProcessUtil.RunningState(out game, out tools); } catch { }
            lastGameRunning = game;

            gamePill.SetState(game ? "GAME RUNNING" : "GAME IDLE",
                game ? Theme.Red : Theme.Green,
                Theme.Tint(game ? Theme.Red : Theme.Green, 22),
                game ? Theme.Red : Theme.Green);
            gamePill.Width = Math.Min(200, Math.Max(96, gamePill.PreferredWidth()));

            toolPill.Visible = tools;
            toolPillOn = tools;
            if (tools)
            {
                toolPill.SetState("OTHER TOOL RUNNING", Theme.Amber, Theme.Tint(Theme.Amber, 22), Theme.Amber);
                toolPill.Width = Math.Min(260, Math.Max(130, toolPill.PreferredWidth()));
            }

            bool locked = game || launching;
            importButton.Enabled = !locked;
            purgeButton.Enabled = !game;

            string activeName = manager.ActiveProfile();
            if (game)
                launchButton.Text = "Game is running";
            else if (!string.IsNullOrEmpty(activeName))
                launchButton.Text = "Launch game - " + activeName;
            else
            {
                ProfileInfo sel = SelectedProfile();
                launchButton.Text = sel != null ? "Launch game with " + sel.Name : "Launch game";
            }
            if (!launching) launchButton.Enabled = !game;

            // Profiles-tab shortcut button mirrors the main Launch button's state.
            if (profilesLaunchButton != null)
            {
                profilesLaunchButton.Text = game ? "Game is running" : "Launch";
                profilesLaunchButton.Enabled = launchButton.Enabled;
                if (tips != null)
                    tips.SetToolTip(profilesLaunchButton, game
                        ? "The game is already running"
                        : !string.IsNullOrEmpty(activeName)
                            ? "Launch the game with \"" + activeName + "\" using your Launch settings"
                            : "Launch the game using your Launch settings");
            }

            UpdateSelectionChrome();
            UpdateFrameGenUi();
            UpdateCacheUi(cacheScan);
            LayoutHeader();
        }

        /// <summary>
        /// Keeps the green "Use" button, the toolbar and the banner hint in sync with the
        /// selection, so it is always clear which profile is active, which one is merely
        /// selected, and why a button is greyed out.
        /// </summary>
        private void UpdateSelectionChrome()
        {
            if (list == null) return;
            ProfileInfo pi = SelectedProfile();
            string active = manager.ActiveProfile();
            bool locked = lastGameRunning || launching;
            bool same = pi != null && !string.IsNullOrEmpty(active) &&
                        string.Equals(pi.Name, active, StringComparison.OrdinalIgnoreCase);

            if (setActiveButton != null)
            {
                if (pi == null)
                    setActiveButton.Text = "Use selected profile";
                else if (same)
                    setActiveButton.Text = "✓ " + pi.Name + " is active";
                else
                    setActiveButton.Text = "Use " + pi.Name;
                setActiveButton.Enabled = !locked && pi != null && !same;
            }
            if (duplicateButton != null) duplicateButton.Enabled = !locked && pi != null;
            if (renameButton != null) renameButton.Enabled = !locked && pi != null;
            if (deleteButton != null) deleteButton.Enabled = !locked && pi != null && !pi.IsActive;

            if (tips != null)
            {
                if (setActiveButton != null)
                    tips.SetToolTip(setActiveButton, pi == null
                        ? "Select a profile first, then make it the active one"
                        : same
                            ? "\"" + pi.Name + "\" is already the active profile"
                            : "Make \"" + pi.Name + "\" the active profile (the game will use it)");
                if (deleteButton != null)
                    tips.SetToolTip(deleteButton, pi != null && pi.IsActive
                        ? "The active profile cannot be deleted. Switch to another profile first."
                        : "Permanently delete the selected profile");
            }

            if (activeHint != null)
            {
                if (locked)
                {
                    activeHint.Text = "Close the game to switch profiles or edit saves.";
                    activeHint.ForeColor = Theme.Amber;
                }
                else if (pi == null)
                {
                    activeHint.Text = "Select a profile below, then press Use selected.";
                    activeHint.ForeColor = Theme.Faint;
                }
                else if (same)
                {
                    activeHint.Text = pi.Name + " is the active profile. Select another profile to switch.";
                    activeHint.ForeColor = Theme.Green;
                }
                else
                {
                    activeHint.Text = "Selected: " + pi.Name + " (not active yet). Press the green button to switch.";
                    activeHint.ForeColor = Theme.Faint;
                }
            }
        }

        private ProfileInfo SelectedProfile()
        {
            if (list.SelectedItems.Count == 0) return null;
            return list.SelectedItems[0].Tag as ProfileInfo;
        }

        private void UpdateSelectedInfo()
        {
            ProfileInfo pi = SelectedProfile();
            if (pi == null) return;
            Color tone = pi.SavesBroken || pi.IsShared ? Theme.Red : pi.IsLinked ? Theme.Violet : pi.SaveReady ? Theme.Cyan : Theme.Amber;
            SetStatus(pi.Name + "  •  " + ProfileStateLine(pi) +
                (pi.IsActive ? "  •  active (the game uses this one)" : "  •  selected, not active"), tone, false);
            UpdateSelectionChrome();
            int token = ++sizeToken;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                long size = 0;
                try
                {
                    if (pi.TitleDir != null)
                        size = FileUtil.DirectorySize(Path.Combine(pi.TitleDir, "saves")) +
                               FileUtil.DirectorySize(Path.Combine(pi.TitleDir, "storage"));
                }
                catch { }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (token != sizeToken) return;
                        pi.SizeBytes = size;
                        ListViewItem item = FindItem(pi);
                        if (item != null) item.SubItems[4].Text = pi.SizeText;
                        if (SelectedProfile() == pi)
                            SetStatus(pi.Name + "  •  " + SaveDataText(pi) + NewestSaveSuffix(pi),
                                pi.SavesBroken || pi.IsShared ? Theme.Red : pi.IsLinked ? Theme.Violet : pi.SaveReady ? Theme.Cyan : Theme.Amber, false);
                        if (string.Equals(pi.Name, manager.ActiveProfile(), StringComparison.OrdinalIgnoreCase))
                            activeSizeLabel.Text = ActiveSummaryText(pi);
                    }));
                }
                catch { }
            });
        }

        private ListViewItem FindItem(ProfileInfo pi)
        {
            foreach (ListViewItem item in list.Items)
            {
                ProfileInfo other = item.Tag as ProfileInfo;
                if (other != null && string.Equals(other.Name, pi.Name, StringComparison.OrdinalIgnoreCase))
                    return item;
            }
            return null;
        }

        private void SelectProfile(string name)
        {
            foreach (ListViewItem item in list.Items)
            {
                ProfileInfo pi = (ProfileInfo)item.Tag;
                if (string.Equals(pi.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    item.Selected = true;
                    item.Focused = true;
                    list.EnsureVisible(item.Index);
                    return;
                }
            }
        }

        private void ShowError(string title, Exception ex)
        {
            MessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private string AskName(string title, string label, string initial)
        {
            string name = PromptDialog.Ask(this, title, label, initial);
            if (name == null) return null;
            string error;
            if (!Manager.IsValidProfileName(name, out error))
            {
                MessageBox.Show(this, error, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            return name.Trim();
        }
    }
}
