using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using AriaDock.Core;

namespace AriaDock {
    partial class DownloadManager {
        bool checkingUpdates;

        static void ConfigureTls() {
            try {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            } catch (NotSupportedException) { }
        }

        internal void CheckForUpdatesAsync(bool manual) {
            if (checkingUpdates) {
                if (manual)
                    MessageBox.Show(this, "An update check is already in progress.", "Updates",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            checkingUpdates = true;
            if (manual) status.Text = "Checking for AriaDock updates...";

            ThreadPool.QueueUserWorkItem(delegate {
                UpdateCheckResult result = null;
                string error = null;
                try {
                    ConfigureTls();
                    var request = (HttpWebRequest)WebRequest.Create(AppInfo.LatestReleaseApiUrl);
                    request.Method = "GET";
                    request.Accept = "application/vnd.github+json";
                    request.UserAgent = AppInfo.ProductName + "/" + AppInfo.Version;
                    request.Timeout = 12000;
                    request.ReadWriteTimeout = 12000;
                    using (var response = (HttpWebResponse)request.GetResponse())
                    using (var stream = response.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8)) {
                        result = AppUpdater.ParseGitHubRelease(reader.ReadToEnd(), AppInfo.Version);
                    }
                } catch (WebException ex) {
                    var http = ex.Response as HttpWebResponse;
                    if (http != null && (int)http.StatusCode == 403)
                        error = "GitHub API rate limit reached. Try again later.";
                    else if (http != null && (int)http.StatusCode == 404)
                        error = "No published releases were found yet.";
                    else
                        error = ex.Message;
                } catch (Exception ex) {
                    error = ex.Message;
                }

                Post(delegate {
                    checkingUpdates = false;
                    if (error != null) {
                        Log("Update check failed: " + error);
                        if (manual) {
                            status.Text = "Update check failed.";
                            MessageBox.Show(this, "Could not check for updates: " + error, "Updates",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        return;
                    }

                    savedSettings.LastUpdateCheckUtcTicks = DateTime.UtcNow.Ticks;
                    SaveSettings();

                    if (result != null && result.IsUpdateAvailable && result.Release != null) {
                        availableUpdate = result.Release;
                        updateBadge.Text = "Update v" + result.Release.Version;
                        updateBadge.AccessibleName = "Update to AriaDock " + result.Release.Version;
                        updateBadge.Visible = true;
                        Log("Update available: AriaDock " + result.Release.Version);
                        status.Text = result.StatusMessage;
                        if (manual) {
                            ShowUpdateDialog(result.Release);
                        } else if (AppUpdater.ShouldNotify(result.Release, savedSettings)) {
                            Notify("AriaDock " + result.Release.Version + " available",
                                "Click the Update button in AriaDock to view release notes and install.");
                        }
                    } else {
                        availableUpdate = null;
                        updateBadge.Visible = false;
                        string msg = result != null ? result.StatusMessage : "AriaDock is up to date.";
                        if (manual) {
                            status.Text = msg;
                            MessageBox.Show(this, msg, "Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                    }
                });
            });
        }

        internal void ShowUpdateDialog(UpdateRelease release) {
            if (release == null) return;
            using (var dialog = new Form {
                Icon = AppIcon,
                AutoScaleDimensions = new SizeF(96, 96),
                AutoScaleMode = AutoScaleMode.Dpi,
                Text = "AriaDock update",
                Size = new Size(560, 440),
                MinimumSize = new Size(480, 380),
                StartPosition = FormStartPosition.CenterParent,
                Font = Font,
                BackColor = BackColor,
                ForeColor = ForeColor,
                Padding = new Padding(18)
            }) {
                var heading = new Label {
                    Text = "AriaDock " + release.Version + " is available",
                    Font = new Font("Segoe UI Semibold", 15),
                    AutoSize = true,
                    Dock = DockStyle.Top
                };
                string sizeText = release.AssetSize > 0 ? " (" + Humanize.FormatBytes(release.AssetSize) + ")" : string.Empty;
                var subtitle = new Label {
                    Text = "Installed: " + AppInfo.Version + "   •   Package: " +
                        (release.AssetName ?? "AriaDock-Setup-x64.msi") + sizeText,
                    ForeColor = Color.FromArgb(88, 102, 126),
                    AutoSize = true,
                    Padding = new Padding(0, 4, 0, 12),
                    Dock = DockStyle.Top
                };

                string notesText = string.IsNullOrWhiteSpace(release.Notes)
                    ? "No release notes were provided."
                    : release.Notes.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
                var notesBox = new TextBox {
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical,
                    Dock = DockStyle.Fill,
                    BorderStyle = BorderStyle.None,
                    BackColor = Color.White,
                    ForeColor = ForeColor,
                    Text = notesText
                };
                var notesCard = new Panel {
                    Dock = DockStyle.Fill,
                    BackColor = Color.White,
                    Padding = new Padding(10)
                };
                notesCard.Paint += delegate(object sender, PaintEventArgs e) {
                    using (var pen = new Pen(Color.FromArgb(208, 218, 234)))
                        e.Graphics.DrawRectangle(pen, 0, 0, notesCard.Width - 1, notesCard.Height - 1);
                };
                notesCard.Controls.Add(notesBox);

                var progressPanel = new Panel {
                    Dock = DockStyle.Bottom,
                    Height = 46,
                    Padding = new Padding(0, 10, 0, 0),
                    Visible = false
                };
                var progressLabel = new Label {
                    Text = "Downloading installer...",
                    Dock = DockStyle.Top,
                    Height = 20,
                    ForeColor = Color.FromArgb(66, 80, 105)
                };
                var progressBar = new ProgressBar {
                    Dock = DockStyle.Bottom,
                    Height = 14,
                    Style = ProgressBarStyle.Continuous
                };
                progressPanel.Controls.Add(progressBar);
                progressPanel.Controls.Add(progressLabel);

                var actions = new FlowLayoutPanel {
                    Dock = DockStyle.Bottom,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlowDirection = FlowDirection.RightToLeft,
                    Padding = new Padding(0, 12, 0, 0)
                };

                WebClient client = null;
                bool cancelled = false;

                var installBtn = ActionButton("Download & install", delegate { });
                installBtn.BackColor = Color.FromArgb(51, 78, 174);
                installBtn.ForeColor = Color.White;
                installBtn.FlatAppearance.MouseOverBackColor = Color.FromArgb(41, 65, 150);
                installBtn.FlatAppearance.MouseDownBackColor = Color.FromArgb(33, 53, 128);

                var skipBtn = ActionButton("Skip version", delegate {
                    savedSettings.SkippedVersion = release.Version;
                    SaveSettings();
                    updateBadge.Visible = false;
                    dialog.Close();
                });
                var releasePageBtn = ActionButton("Release page", delegate {
                    try {
                        Process.Start(new ProcessStartInfo(release.ReleaseUrl) { UseShellExecute = true });
                    } catch (Exception ex) {
                        MessageBox.Show(dialog, ex.Message, "Updates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                });
                var laterBtn = ActionButton("Later", delegate {
                    if (client != null) {
                        cancelled = true;
                        client.CancelAsync();
                    }
                    dialog.Close();
                });

                installBtn.Click += delegate {
                    if (client != null) return;
                    installBtn.Enabled = false;
                    skipBtn.Enabled = false;
                    laterBtn.Text = "Cancel";
                    progressPanel.Visible = true;
                    progressBar.Value = 0;
                    progressLabel.Text = "Starting download...";

                    Directory.CreateDirectory(AppPaths.UpdatesRoot);
                    string fileName = Path.GetFileName(release.AssetName ?? "AriaDock-Setup-x64.msi");
                    string targetPath = Path.Combine(AppPaths.UpdatesRoot, release.Version + "-" + fileName);
                    string partPath = targetPath + ".part";
                    try { if (File.Exists(partPath)) File.Delete(partPath); }
                    catch (IOException) { }

                    ConfigureTls();
                    client = new WebClient();
                    client.Headers.Add(HttpRequestHeader.UserAgent, AppInfo.ProductName + "/" + AppInfo.Version);
                    client.DownloadProgressChanged += delegate(object sender, DownloadProgressChangedEventArgs e) {
                        if (dialog.IsDisposed) return;
                        progressBar.Value = Math.Max(0, Math.Min(100, e.ProgressPercentage));
                        string total = e.TotalBytesToReceive > 0 ? " / " + Humanize.FormatBytes(e.TotalBytesToReceive) : string.Empty;
                        progressLabel.Text = "Downloading: " + Humanize.FormatBytes(e.BytesReceived) + total +
                            " (" + e.ProgressPercentage + "%)";
                    };
                    client.DownloadFileCompleted += delegate(object sender, AsyncCompletedEventArgs e) {
                        WebClient finished = client;
                        client = null;
                        finished.Dispose();
                        if (dialog.IsDisposed || cancelled || e.Cancelled) {
                            try { if (File.Exists(partPath)) File.Delete(partPath); } catch (IOException) { }
                            return;
                        }
                        if (e.Error != null) {
                            try { if (File.Exists(partPath)) File.Delete(partPath); } catch (IOException) { }
                            installBtn.Enabled = true;
                            skipBtn.Enabled = true;
                            laterBtn.Text = "Later";
                            progressPanel.Visible = false;
                            MessageBox.Show(dialog, "Download failed: " + e.Error.Message, "Updates",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }

                        try {
                            if (File.Exists(targetPath)) File.Delete(targetPath);
                            File.Move(partPath, targetPath);
                        } catch (Exception ex) {
                            installBtn.Enabled = true;
                            skipBtn.Enabled = true;
                            laterBtn.Text = "Later";
                            progressPanel.Visible = false;
                            MessageBox.Show(dialog, "Could not prepare installer: " + ex.Message, "Updates",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }

                        string issue = AppUpdater.VerifyMsiPackage(targetPath, release.ExpectedSha256);
                        if (issue != null) {
                            try { File.Delete(targetPath); } catch (IOException) { }
                            installBtn.Enabled = true;
                            skipBtn.Enabled = true;
                            laterBtn.Text = "Later";
                            progressPanel.Visible = false;
                            MessageBox.Show(dialog, issue, "Update verification failed",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return;
                        }

                        if (worker != null &&
                            MessageBox.Show(dialog,
                                "A download is currently active. Pause it and install AriaDock " + release.Version + " now?",
                                "Install update", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) {
                            installBtn.Enabled = true;
                            skipBtn.Enabled = true;
                            laterBtn.Text = "Later";
                            progressPanel.Visible = false;
                            return;
                        }

                        try {
                            Process.Start(new ProcessStartInfo("msiexec.exe",
                                "/i " + CommandLine.Quote(targetPath) + " /passive") {
                                UseShellExecute = false
                            });
                            dialog.Close();
                            Close();
                        } catch (Exception ex) {
                            installBtn.Enabled = true;
                            skipBtn.Enabled = true;
                            laterBtn.Text = "Later";
                            MessageBox.Show(dialog, "Could not launch installer: " + ex.Message, "Updates",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    };
                    client.DownloadFileAsync(new Uri(release.DownloadUrl), partPath);
                };

                dialog.FormClosing += delegate {
                    if (client != null) {
                        cancelled = true;
                        client.CancelAsync();
                    }
                };

                actions.Controls.Add(installBtn);
                actions.Controls.Add(laterBtn);
                actions.Controls.Add(skipBtn);
                actions.Controls.Add(releasePageBtn);

                dialog.Controls.Add(notesCard);
                dialog.Controls.Add(progressPanel);
                dialog.Controls.Add(actions);
                dialog.Controls.Add(subtitle);
                dialog.Controls.Add(heading);
                dialog.ShowDialog(this);
            }
        }

        void ShowAboutDialog(IWin32Window owner) {
            using (var dialog = new Form {
                Icon = AppIcon,
                AutoScaleDimensions = new SizeF(96, 96),
                AutoScaleMode = AutoScaleMode.Dpi,
                Text = "About AriaDock",
                Size = new Size(470, 310),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent,
                Font = Font,
                BackColor = BackColor,
                ForeColor = ForeColor,
                Padding = new Padding(20)
            }) {
                var title = new Label {
                    Text = AppInfo.ProductName + " " + AppInfo.Version,
                    Font = new Font("Segoe UI Semibold", 16),
                    AutoSize = true,
                    Dock = DockStyle.Top
                };
                var desc = new Label {
                    Text = "A lightweight Windows download manager powered by aria2." + Environment.NewLine + Environment.NewLine +
                        "Settings: " + AppPaths.SettingsFile + Environment.NewLine +
                        "Saved queue: " + AppPaths.QueueRoot,
                    AutoSize = false,
                    Dock = DockStyle.Fill,
                    Padding = new Padding(0, 12, 0, 12),
                    ForeColor = Color.FromArgb(66, 80, 105)
                };
                var actions = new FlowLayoutPanel {
                    Dock = DockStyle.Bottom,
                    AutoSize = true,
                    FlowDirection = FlowDirection.RightToLeft
                };
                var closeBtn = ActionButton("Close", delegate { dialog.Close(); });
                closeBtn.BackColor = Color.FromArgb(51, 78, 174);
                closeBtn.ForeColor = Color.White;
                var checkBtn = ActionButton("Check for updates", delegate {
                    dialog.Close();
                    CheckForUpdatesAsync(true);
                });
                actions.Controls.Add(closeBtn);
                actions.Controls.Add(checkBtn);

                dialog.Controls.Add(desc);
                dialog.Controls.Add(actions);
                dialog.Controls.Add(title);
                dialog.ShowDialog(owner);
            }
        }
    }
}
