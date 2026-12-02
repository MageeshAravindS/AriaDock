using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using AriaDock.Core;

namespace AriaDock {
    partial class DownloadManager {
        static readonly long[] LimitPresets = {
            0, 128 * 1024, 256 * 1024, 512 * 1024, 1024 * 1024,
            2 * 1024 * 1024, 5 * 1024 * 1024, 10 * 1024 * 1024
        };

        void ConfigureQueueMenu() {
            var menu = new ContextMenuStrip();
            ToolStripItem openFile = menu.Items.Add("Open file");
            ToolStripItem openFolder = menu.Items.Add("Open folder");
            menu.Items.Add(new ToolStripSeparator());
            ToolStripItem copyLink = menu.Items.Add("Copy download link");
            ToolStripItem copyPath = menu.Items.Add("Copy file path");
            menu.Items.Add(new ToolStripSeparator());
            ToolStripItem pause = menu.Items.Add("Pause");
            ToolStripItem resume = menu.Items.Add("Resume");
            ToolStripItem details = menu.Items.Add("Torrent details…");
            ToolStripItem remove = menu.Items.Add("Remove…");
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Pause all", null, delegate { PauseAll(); });
            menu.Items.Add("Resume all", null, delegate { ResumeAll(); });
            menu.Items.Add("Clear completed", null, delegate { ClearCompleted(); });

            openFile.Click += delegate { OpenSelectedFile(); };
            openFolder.Click += delegate { OpenSelectedFolder(); };
            copyLink.Click += delegate { CopySelectedLink(); };
            copyPath.Click += delegate { CopySelectedPath(); };
            pause.Click += delegate { PauseSelected(); };
            resume.Click += delegate { ResumeSelected(); };
            details.Click += delegate { ShowTorrentDetails(Selected()); };
            remove.Click += delegate { RemoveSelected(); };
            menu.Opening += delegate(object sender, CancelEventArgs e) {
                var row = Selected();
                if (row == null) { e.Cancel = true; return; }
                string state = State(row);
                bool torrent = torrents.ContainsKey(row);
                openFile.Enabled = File.Exists(ResolveFilePath(row) ?? string.Empty);
                openFolder.Enabled = !string.IsNullOrEmpty(row.Tag as string);
                copyPath.Enabled = ResolveFilePath(row) != null;
                pause.Enabled = state == "Queued" || state == "Downloading" ||
                    state == "Seeding" || state == "Metadata";
                resume.Enabled = state == "Paused" || state == "Stopped" || state == "Failed";
                details.Enabled = torrent;
                remove.Enabled = true;
            };
            queue.ContextMenuStrip = menu;
            queue.MouseDown += delegate(object sender, MouseEventArgs e) {
                if (e.Button != MouseButtons.Right) return;
                var hit = queue.GetItemAt(e.X, e.Y);
                if (hit == null) queue.SelectedItems.Clear();
                else hit.Selected = true;
            };
            queue.DoubleClick += delegate { ShowTorrentDetails(Selected()); };
            queue.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Delete) { RemoveSelected(); e.SuppressKeyPress = true; }
            };
        }

        void OpenSelectedFile() {
            var row = Selected();
            if (row == null) return;
            string path = ResolveFilePath(row);
            if (path != null && File.Exists(path)) {
                try {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                    return;
                } catch (Exception ex) {
                    status.Text = ex.Message;
                    return;
                }
            }
            OpenSelectedFolder();
        }

        void OpenSelectedFolder() {
            var row = Selected();
            string path = row == null ? folder.Text : row.Tag as string;
            if (string.IsNullOrEmpty(path)) path = folder.Text;
            try {
                Process.Start(new ProcessStartInfo(Path.GetFullPath(path)) { UseShellExecute = true });
            } catch (Exception ex) {
                status.Text = ex.Message;
            }
        }

        string ResolveFilePath(ListViewItem row) {
            if (row == null) return null;
            string path;
            if (partialOutputs.TryGetValue(row, out path) && File.Exists(path)) return path;
            if (!string.IsNullOrEmpty(row.ToolTipText) && File.Exists(row.ToolTipText)) return row.ToolTipText;
            return null;
        }

        void CopySelectedLink() {
            var row = Selected();
            if (row == null) return;
            try {
                Clipboard.SetText(row.Text);
                status.Text = "Download link copied.";
            } catch (Exception ex) {
                status.Text = "Could not copy the link: " + ex.Message;
            }
        }

        void CopySelectedPath() {
            var row = Selected();
            if (row == null) return;
            string path = ResolveFilePath(row);
            if (path == null) {
                status.Text = "No finished file path is known for this entry.";
                return;
            }
            try {
                Clipboard.SetText(path);
                status.Text = "File path copied.";
            } catch (Exception ex) {
                status.Text = "Could not copy the path: " + ex.Message;
            }
        }

        void RemoveSelected() {
            var row = Selected();
            if (row == null) return;
            if (TorrentSource(row.Text)) RequestRemoval(row);
            else RemoveRow(row, false);
        }

        void RemoveRow(ListViewItem row, bool deleteFiles) {
            if (row == null) return;
            if (row == active) {
                pendingRemoval[row] = deleteFiles;
                PauseWorker();
                status.Text = "Pausing before removing the download…";
                return;
            }
            pendingRemoval[row] = deleteFiles;
            FinishRemoval(row);
        }

        void PauseSelected() {
            var row = Selected();
            if (row == null) return;
            if (row == active && worker != null) PauseWorker();
            else if (State(row) == "Queued") SetState(row, "Paused");
            RefreshButtons();
        }

        void ResumeSelected() {
            var row = Selected();
            if (row == null) return;
            string state = State(row);
            if (state != "Paused" && state != "Stopped" && state != "Failed") return;
            row.ToolTipText = row.Text;
            SetState(row, "Queued");
            StartNext();
            RefreshButtons();
        }

        void PauseAll() {
            if (worker != null) PauseWorker();
            foreach (ListViewItem row in queue.Items)
                if (State(row) == "Queued") SetState(row, "Paused");
            status.Text = "Paused all downloads.";
            RefreshButtons();
        }

        void ResumeAll() {
            int count = 0;
            foreach (ListViewItem row in queue.Items) {
                string state = State(row);
                if (state != "Paused" && state != "Stopped" && state != "Failed") continue;
                row.ToolTipText = row.Text;
                SetState(row, "Queued");
                count++;
            }
            if (count == 0) status.Text = "Nothing to resume.";
            else status.Text = "Resuming " + count + " download(s).";
            StartNext();
            RefreshButtons();
        }

        void ClearCompleted() {
            var finished = new List<ListViewItem>();
            foreach (ListViewItem row in queue.Items)
                if (State(row) == "Complete") finished.Add(row);
            foreach (ListViewItem row in finished) {
                pendingRemoval[row] = false;
                FinishRemoval(row);
            }
            status.Text = finished.Count == 0
                ? "No completed downloads to clear."
                : "Cleared " + finished.Count + " completed download(s). Files were kept.";
            RefreshButtons();
        }

        void ConfigureDragAndDrop() {
            AllowDrop = true;
            queue.AllowDrop = true;
            DragEventHandler enter = delegate(object sender, DragEventArgs e) {
                e.Effect = !edgeTransfer && HasSupportedDrop(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            DragEventHandler drop = delegate(object sender, DragEventArgs e) {
                if (edgeTransfer || e.Data == null) return;
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) {
                    int before = queue.Items.Count;
                    foreach (string file in files) AddSource(file, false);
                    if (queue.Items.Count > before)
                        status.Text = "Added " + (queue.Items.Count - before) + " item(s) to the queue.";
                    return;
                }
                string text = e.Data.GetData(DataFormats.UnicodeText) as string;
                if (!string.IsNullOrEmpty(text)) AddSource(text.Trim(), false);
            };
            DragEnter += enter;
            DragDrop += drop;
            queue.DragEnter += enter;
            queue.DragDrop += drop;
        }

        static bool HasSupportedDrop(IDataObject data) {
            if (data == null) return false;
            if (data.GetDataPresent(DataFormats.FileDrop)) {
                var files = data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) {
                    foreach (string file in files) {
                        DownloadSource source;
                        string error;
                        if (DownloadSource.TryCreate(file, true, true, out source, out error)) return true;
                    }
                }
            }
            if (data.GetDataPresent(DataFormats.UnicodeText)) {
                string text = data.GetData(DataFormats.UnicodeText) as string;
                if (text != null && text.Length <= 8192) {
                    DownloadSource source;
                    string error;
                    return DownloadSource.TryCreate(text.Trim(), true, true, out source, out error);
                }
            }
            return false;
        }

        void ConfigureShortcuts() {
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Control && e.Shift && e.KeyCode == Keys.P) { PauseAll(); e.SuppressKeyPress = true; }
                else if (e.Control && e.Shift && e.KeyCode == Keys.R) { ResumeAll(); e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.P) { PauseSelected(); e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.R) { ResumeSelected(); e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.L) { url.Focus(); url.SelectAll(); e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.O) { PickSource(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.F5) { ResumeSelected(); e.SuppressKeyPress = true; }
            };
        }

        /// <summary>
        /// Offers a link that is already on the clipboard, once per distinct value. Filling the
        /// box instead of downloading keeps the user in control of where the file goes.
        /// </summary>
        void OfferClipboardLink() {
            if (edgeTransfer || closing || !IsHandleCreated || !string.IsNullOrWhiteSpace(url.Text)) return;
            try {
                if (!Clipboard.ContainsText()) return;
                string text = Clipboard.GetText().Trim();
                if (text.Length == 0 || text.Length > 8192) return;
                if (text.IndexOfAny(new[] { '\r', '\n' }) >= 0) return;
                if (text == lastClipboard) return;
                DownloadSource source;
                string error;
                if (!DownloadSource.TryCreate(text, true, true, out source, out error)) return;
                if (source.Kind != SourceKind.Http && source.Kind != SourceKind.Ftp &&
                    source.Kind != SourceKind.Magnet) return;
                lastClipboard = text;
                url.Text = text;
                status.Text = "Press Enter or Add download to queue the link on the clipboard.";
            } catch (Exception) {
                // The clipboard can be locked by another process; it is only a convenience.
            }
        }

        void CreateTray() {
            if (edgeTransfer || tray != null) return;
            tray = new NotifyIcon { Icon = AppIcon, Text = AppInfo.ProductName, Visible = true };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Show AriaDock", null, delegate { RestoreFromTray(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Pause all", null, delegate { PauseAll(); });
            menu.Items.Add("Resume all", null, delegate { ResumeAll(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { Close(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { RestoreFromTray(); };
        }

        void RestoreFromTray() {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Show();
            Activate();
        }

        void Notify(string title, string message) {
            if (tray == null || string.IsNullOrEmpty(message)) return;
            if (ContainsFocus && WindowState != FormWindowState.Minimized) return;
            try {
                tray.ShowBalloonTip(5000, title, message.Length > 200 ? message.Substring(0, 200) : message,
                    ToolTipIcon.Info);
            } catch (Exception) {
                // Notifications are best effort.
            }
        }

        void FillLimitCombo(ComboBox combo, string key) {
            syncingLimits = true;
            try {
                combo.Items.Clear();
                foreach (long value in LimitPresets) combo.Items.Add(LimitLabel(value));
                string configured;
                long bytes = 0;
                if (settings.TryGetValue(key, out configured)) Humanize.TryParseSize(configured, out bytes);
                string label = LimitLabel(bytes);
                if (!combo.Items.Contains(label)) combo.Items.Add(label);
                combo.SelectedItem = label;
            } finally {
                syncingLimits = false;
            }
        }

        void SyncLimitCombos() {
            FillLimitCombo(downloadLimit, "max-overall-download-limit");
            FillLimitCombo(uploadLimit, "max-overall-upload-limit");
        }

        void LimitChanged() {
            if (syncingLimits) return;
            SetLimit(downloadLimit, "max-overall-download-limit");
            SetLimit(uploadLimit, "max-overall-upload-limit");
            SaveSettings();
            if (worker != null) status.Text = "Speed limit saved. It applies from the next transfer on.";
        }

        void SetLimit(ComboBox combo, string key) {
            string label = combo.SelectedItem as string;
            if (label == null) return;
            long bytes;
            if (!Humanize.TryParseSize(label, out bytes)) return;
            settings[key] = bytes.ToString(CultureInfo.InvariantCulture);
        }

        static string LimitLabel(long bytes) {
            return bytes <= 0 ? "Unlimited" : Humanize.FormatBytes(bytes) + "/s";
        }
    }
}
