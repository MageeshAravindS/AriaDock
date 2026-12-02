using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using AriaDock.Core;

namespace AriaDock {
    partial class DownloadManager {
        readonly Dictionary<ListViewItem, bool> pendingRemoval = new Dictionary<ListViewItem, bool>();

        void RequestRemoval(ListViewItem row) {
            if (row == null) return;
            if (!TorrentSource(row.Text)) { RemoveRow(row, false); return; }
            TorrentJob job;
            torrents.TryGetValue(row, out job);
            bool canDelete = job != null && job.Owned != null && job.Owned.Length > 0;
            using (var dialog = new Form {
                Icon = AppIcon,
                Text = "Remove torrent",
                AutoScaleDimensions = new SizeF(96, 96),
                AutoScaleMode = AutoScaleMode.Dpi,
                ClientSize = new Size(560, 170),
                Font = Font,
                StartPosition = FormStartPosition.CenterParent
            }) {
                var panel = new FlowLayoutPanel {
                    Dock = DockStyle.Fill, Padding = new Padding(12),
                    FlowDirection = FlowDirection.TopDown, WrapContents = false
                };
                panel.Controls.Add(new Label { Text = "Remove this torrent from the queue?", AutoSize = true });
                var files = new CheckBox {
                    Text = "Also permanently delete this job’s downloaded files and resume data",
                    AutoSize = true, Enabled = canDelete,
                    Margin = new Padding(3, 10, 3, 10)
                };
                panel.Controls.Add(files);
                var buttons = new FlowLayoutPanel { AutoSize = true };
                buttons.Controls.Add(ActionButton("Cancel", delegate { dialog.Close(); }));
                buttons.Controls.Add(ActionButton("Remove", delegate { dialog.DialogResult = DialogResult.OK; }));
                panel.Controls.Add(buttons);
                dialog.Controls.Add(panel);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                pendingRemoval[row] = files.Checked;
            }
            if (active == row) PauseWorker();
            else FinishRemoval(row);
        }

        void FinishRemoval(ListViewItem row) {
            bool delete;
            if (!pendingRemoval.TryGetValue(row, out delete)) return;
            pendingRemoval.Remove(row);
            try {
                if (delete) DeleteOwnedFiles(row);
                ForgetJob(row);
                torrents.Remove(row);
                configurations.Remove(row);
                partialOutputs.Remove(row);
                if (queue.Items.Contains(row)) row.Remove();
                RefreshButtons();
            } catch (Exception ex) {
                Log("Removal incomplete: " + ex.Message);
                status.Text = ex.Message;
            }
        }

        void DeleteOwnedFiles(ListViewItem row) {
            TorrentJob job;
            if (!torrents.TryGetValue(row, out job) || job.Owned == null) return;
            int deleted = 0;
            foreach (string relative in job.Owned) {
                string path = TorrentPath.CombineOrNull(row.Tag as string, relative);
                if (path == null || !File.Exists(path)) continue;
                if (ClaimedByAnotherJob(row, path)) continue;
                try {
                    File.Delete(path);
                    deleted++;
                } catch (IOException ex) {
                    Log("Could not delete " + path + ": " + ex.Message);
                } catch (UnauthorizedAccessException ex) {
                    Log("Could not delete " + path + ": " + ex.Message);
                }
            }
            if (deleted > 0) Log("Deleted " + deleted + " file(s) belonging to the removed torrent.");
        }

        bool ClaimedByAnotherJob(ListViewItem row, string path) {
            foreach (KeyValuePair<ListViewItem, string> output in partialOutputs) {
                if (output.Key == row) continue;
                if (string.Equals(output.Value, path, StringComparison.OrdinalIgnoreCase)) return true;
            }
            foreach (KeyValuePair<ListViewItem, TorrentJob> other in torrents) {
                if (other.Key == row || other.Value.Files == null) continue;
                foreach (string name in other.Value.Files) {
                    string candidate = TorrentPath.CombineOrNull(other.Key.Tag as string, name);
                    if (candidate != null && string.Equals(candidate, path, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        void ShowTorrentDetails(ListViewItem row) {
            TorrentJob job;
            if (row == null || !torrents.TryGetValue(row, out job)) return;
            if (job.Files == null || job.Files.Length == 0) return;
            using (var dialog = new Form {
                Icon = AppIcon,
                Text = "Torrent details",
                Font = Font,
                AutoScaleDimensions = new SizeF(96, 96),
                AutoScaleMode = AutoScaleMode.Dpi,
                Size = new Size(780, 440),
                MinimumSize = new Size(560, 320),
                StartPosition = FormStartPosition.CenterParent
            })
            using (var timer = new Timer { Interval = 1500 }) {
                var summary = new Label { Dock = DockStyle.Top, Height = 56, Padding = new Padding(8) };
                var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
                list.Columns.Add("Selected file", 570);
                list.Columns.Add("Progress", 95);
                list.Resize += delegate {
                    int width = list.ClientSize.Width - list.Columns[1].Width - 24;
                    if (width > 120) list.Columns[0].Width = width;
                };
                foreach (string name in job.Files) list.Items.Add(new ListViewItem(new[] { name, "—" }));
                Action refresh = delegate {
                    summary.Text = State(row) + "    " + (job.Stats ?? string.Empty) + Environment.NewLine +
                        "Seeding target: " + (job.Ratio ?? 1M) + " ratio  /  " + job.SeedMinutes + " min";
                    bool complete = State(row) == "Complete" || State(row) == "Seeding";
                    int[] progress = null;
                    if (!complete && job.Starts != null && job.Lengths != null) {
                        string control = Path.Combine(row.Tag as string ?? string.Empty,
                            job.Files[0].Split('/')[0] + ".aria2");
                        progress = TorrentPieces.ReadProgress(control, job.Starts, job.Lengths);
                    }
                    for (int i = 0; i < list.Items.Count; i++) {
                        list.Items[i].SubItems[1].Text = complete ? "100%"
                            : progress == null || i >= progress.Length ? "—" : progress[i] + "%";
                    }
                };
                timer.Tick += delegate { refresh(); };
                dialog.Controls.Add(list);
                dialog.Controls.Add(summary);
                refresh();
                timer.Start();
                dialog.ShowDialog(this);
            }
        }
    }
}
