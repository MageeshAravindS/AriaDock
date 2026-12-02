using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using AriaDock.Core;

namespace AriaDock {
    partial class DownloadManager : Form {
        readonly TextBox url = new TextBox(), folder = new TextBox();
        readonly ListView queue = new BufferedListView();
        readonly Label status = new Label(), readout = new Label();
        readonly Button stop = new RoundedButton(), retry = new RoundedButton();
        readonly CheckBox ipv4Only = new CheckBox { Text = "IPv4 only", AutoSize = true };
        readonly ToolTip hints = new ToolTip { AutoPopDelay = 15000, InitialDelay = 400, ReshowDelay = 100 };
        readonly Dictionary<string, string> settings = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<ListViewItem, string> configurations = new Dictionary<ListViewItem, string>();
        readonly string engine = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "aria2c.exe");
        readonly AppSettings savedSettings;
        readonly SettingsStore settingsStore;
        readonly bool restoreJobs;
        readonly string initialSource;
        readonly List<string> logLines = new List<string>();

        TableLayoutPanel layout;
        Panel console;
        Button toggleLog, addButton, edgeButton, updateBadge;
        FlowLayoutPanel toolsRow;
        ComboBox downloadLimit, uploadLimit;
        NotifyIcon tray;
        TransferStatus lastStatus;
        UpdateRelease availableUpdate;
        string referer, browserAgent, lastClipboard;
        long expectedBytes;
        string edgeResult = "edge";
        Process worker;
        ListViewItem active;
        bool stopping, closing, preparing, edgeTransfer, syncingLimits;

        static readonly Icon AppIcon = LoadAppIcon();

        internal DownloadManager(bool restoreJobs) : this(restoreJobs, null) { }

        internal DownloadManager(bool restoreJobs, string initialSource) {
            this.restoreJobs = restoreJobs;
            this.initialSource = initialSource;
            PersistSettings = true;
            settingsStore = SettingsStore.Default();
            savedSettings = settingsStore.Load();
            foreach (KeyValuePair<string, string> pair in savedSettings.Options) settings[pair.Key] = pair.Value;

            Icon = AppIcon;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = AppInfo.ProductName + " " + AppInfo.Version;
            ClientSize = new Size(savedSettings.WindowWidth, savedSettings.WindowHeight);
            MinimumSize = new Size(720, 620);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 10);
            BackColor = Color.FromArgb(246, 248, 252);
            ForeColor = Color.FromArgb(28, 40, 61);

            layout = new TableLayoutPanel {
                Dock = DockStyle.Fill, Padding = new Padding(26, 12, 26, 22),
                ColumnCount = 3, RowCount = 8
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 275));
            foreach (int height in new[] { 74, 44, 44, 58 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 162));
            Controls.Add(layout);

            var log = new TextBox {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill, BorderStyle = BorderStyle.None
            };
            console = new Panel {
                Dock = DockStyle.Fill, Padding = new Padding(12, 9, 8, 9),
                BackColor = Color.FromArgb(27, 35, 54)
            };
            log.BackColor = console.BackColor;
            log.ForeColor = Color.FromArgb(214, 225, 247);
            log.Font = new Font("Consolas", 9);
            var logMenu = new ContextMenuStrip();
            logMenu.Items.Add("Copy log", null, delegate {
                if (log.TextLength > 0) Clipboard.SetText(log.Text);
            });
            logMenu.Items.Add("Clear log", null, delegate {
                logLines.Clear();
                log.Clear();
            });
            log.ContextMenuStrip = logMenu;
            console.Controls.Add(log);
            logBox = log;

            toggleLog = ActionButton("Hide activity log", delegate { });
            toggleLog.Dock = DockStyle.None;
            toggleLog.Anchor = AnchorStyles.Left;
            toggleLog.Click += delegate {
                bool show = !console.Visible;
                layout.SuspendLayout();
                console.Visible = show;
                layout.RowStyles[7].Height = show ? layout.LogicalToDeviceUnits(162) : 0;
                toggleLog.Text = show ? "▾  Hide activity log" : "▸  Show activity log";
                toggleLog.AccessibleName = show ? "Hide activity log" : "Show activity log";
                layout.ResumeLayout(true);
            };

            bool showLog = savedSettings.ShowLog;
            console.Visible = showLog;
            layout.RowStyles[7].Height = showLog ? layout.LogicalToDeviceUnits(162) : 0;
            toggleLog.Text = showLog ? "▾  Hide activity log" : "▸  Show activity log";
            toggleLog.AccessibleName = showLog ? "Hide activity log" : "Show activity log";
            layout.Controls.Add(toggleLog, 0, 6);
            layout.SetColumnSpan(toggleLog, 3);
            layout.Controls.Add(console, 0, 7);
            layout.SetColumnSpan(console, 3);

            var headerLeft = new FlowLayoutPanel {
                Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty, Padding = new Padding(0, 8, 0, 0)
            };
            var title = Caption("AriaDock");
            title.Font = new Font("Segoe UI Semibold", 24);
            title.Margin = new Padding(0, 0, 10, 0);
            var versionTag = Caption("v" + AppInfo.Version);
            versionTag.ForeColor = Color.FromArgb(108, 122, 146);
            versionTag.Font = new Font("Segoe UI", 9.5f);
            versionTag.Margin = new Padding(0, 19, 12, 0);
            updateBadge = ActionButton("Update available", delegate {
                if (availableUpdate != null) ShowUpdateDialog(availableUpdate);
            });
            updateBadge.Dock = DockStyle.None;
            updateBadge.AutoSize = true;
            updateBadge.Height = 28;
            updateBadge.Margin = new Padding(0, 13, 0, 0);
            updateBadge.BackColor = Color.FromArgb(223, 241, 234);
            updateBadge.ForeColor = Color.FromArgb(24, 102, 76);
            updateBadge.FlatAppearance.MouseOverBackColor = Color.FromArgb(204, 233, 222);
            updateBadge.FlatAppearance.MouseDownBackColor = Color.FromArgb(187, 224, 210);
            updateBadge.Visible = false;
            headerLeft.Controls.Add(title);
            headerLeft.Controls.Add(versionTag);
            headerLeft.Controls.Add(updateBadge);
            layout.Controls.Add(headerLeft, 0, 0);
            layout.SetColumnSpan(headerLeft, 2);

            layout.Controls.Add(Caption("Source"), 0, 1);
            layout.Controls.Add(InputCard(url), 1, 1);

            addButton = ActionButton("Add download", delegate { AddDownload(); });
            addButton.BackColor = Color.FromArgb(51, 78, 174);
            addButton.ForeColor = Color.White;
            addButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(41, 65, 150);
            addButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(33, 53, 128);
            layout.Controls.Add(addButton, 2, 1);
            AcceptButton = addButton;

            edgeButton = ActionButton("Continue in Edge", delegate { Close(); });

            layout.Controls.Add(Caption("Save to"), 0, 2);
            folder.Text = savedSettings.DownloadFolder;
            layout.Controls.Add(InputCard(folder), 1, 2);
            layout.Controls.Add(ActionButton("Browse...", delegate {
                using (var dialog = new FolderBrowserDialog()) {
                    dialog.SelectedPath = folder.Text;
                    if (dialog.ShowDialog(this) == DialogResult.OK) folder.Text = dialog.SelectedPath;
                }
            }), 2, 2);

            toolsRow = new FlowLayoutPanel { Padding = new Padding(0, 17, 0, 0), Dock = DockStyle.Fill, WrapContents = false };
            layout.Controls.Add(toolsRow, 2, 0);
            toolsRow.Controls.Add(ActionButton("Open file", delegate { PickSource(); }));
            toolsRow.Controls.Add(ActionButton("Options", delegate { EditOptions(); }));

            hints.SetToolTip(ipv4Only, "Use only IPv4 for this transfer. Try this when IPv6 connections time out.");
            hints.SetToolTip(url, "Paste a URL or magnet link, drop a file, or choose a torrent, Metalink or URL list.");
            hints.SetToolTip(folder, "Downloads are saved here. Each queue entry keeps the folder it was added with.");

            var bar = new FlowLayoutPanel { Padding = new Padding(0, 12, 0, 0), Dock = DockStyle.Fill, WrapContents = false };
            layout.Controls.Add(bar, 0, 3);
            layout.SetColumnSpan(bar, 3);
            var queueLabel = Caption("Queue");
            queueLabel.Font = new Font("Segoe UI Semibold", 12);
            queueLabel.Margin = new Padding(3, 4, 16, 0);
            bar.Controls.Add(queueLabel);
            StyleButton(stop);
            StyleButton(retry);
            stop.Height = retry.Height = 29;
            stop.AutoSize = retry.AutoSize = true;
            LabelButton(stop, "Pause");
            LabelButton(retry, "Resume");
            bar.Controls.Add(stop);
            bar.Controls.Add(retry);
            bar.Controls.Add(ActionButton("Open folder", delegate { OpenSelectedFolder(); }));

            downloadLimit = new ComboBox {
                DropDownStyle = ComboBoxStyle.DropDownList, Width = 106,
                Margin = new Padding(6, 8, 0, 0), AccessibleName = "Download speed limit"
            };
            uploadLimit = new ComboBox {
                DropDownStyle = ComboBoxStyle.DropDownList, Width = 106,
                Margin = new Padding(6, 8, 0, 0), AccessibleName = "Upload speed limit"
            };
            hints.SetToolTip(downloadLimit, "Total download speed limit from the next transfer on. Unlimited means no cap.");
            hints.SetToolTip(uploadLimit, "Total upload speed limit for torrents from the next transfer on.");
            Label downLabel = Caption("↓");
            downLabel.Margin = new Padding(16, 8, 2, 0);
            Label upLabel = Caption("↑");
            upLabel.Margin = new Padding(10, 8, 2, 0);
            hints.SetToolTip(downLabel, "Download speed limit for new transfers.");
            hints.SetToolTip(upLabel, "Upload speed limit for new torrents.");
            bar.Controls.Add(downLabel);
            bar.Controls.Add(downloadLimit);
            bar.Controls.Add(upLabel);
            bar.Controls.Add(uploadLimit);
            ipv4Only.Margin = new Padding(14, 6, 8, 0);
            bar.Controls.Add(ipv4Only);
            downloadLimit.SelectedIndexChanged += delegate { LimitChanged(); };
            uploadLimit.SelectedIndexChanged += delegate { LimitChanged(); };

            ConfigureQueueMenu();
            queue.View = View.Details;
            queue.FullRowSelect = true;
            queue.HideSelection = false;
            queue.MultiSelect = false;
            queue.BorderStyle = BorderStyle.None;
            queue.SmallImageList = new ImageList { ImageSize = new Size(1, 32) };
            queue.ShowItemToolTips = true;
            queue.Dock = DockStyle.Fill;
            queue.Columns.Add("Source", 350);
            queue.Columns.Add("Status", 105);
            queue.Columns.Add("Transfer", 300);
            queue.Columns.Add("Progress", 135);
            queue.OwnerDraw = true;
            queue.DrawColumnHeader += delegate(object sender, DrawListViewColumnHeaderEventArgs e) { e.DrawDefault = true; };
            queue.DrawItem += delegate(object sender, DrawListViewItemEventArgs e) { if (queue.View != View.Details) e.DrawDefault = true; };
            queue.DrawSubItem += DrawProgress;
            queue.Resize += delegate {
                int statusWidth = queue.LogicalToDeviceUnits(105);
                int width = queue.ClientSize.Width - queue.LogicalToDeviceUnits(24);
                if (width < queue.LogicalToDeviceUnits(300)) return;
                queue.Columns[0].Width = width * 32 / 100;
                queue.Columns[1].Width = statusWidth;
                queue.Columns[3].Width = width / 5;
                queue.Columns[2].Width = width - queue.Columns[0].Width - statusWidth - queue.Columns[3].Width;
            };
            queue.SelectedIndexChanged += delegate {
                RefreshButtons();
                var row = Selected();
                if (row != null && !string.IsNullOrEmpty(row.ToolTipText)) status.Text = row.ToolTipText;
            };
            var queueCard = new Panel {
                Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1), Margin = new Padding(0, 2, 0, 2)
            };
            queueCard.Paint += delegate(object sender, PaintEventArgs e) {
                using (var pen = new Pen(Color.FromArgb(214, 222, 235)))
                    e.Graphics.DrawRectangle(pen, 0, 0, queueCard.Width - 1, queueCard.Height - 1);
            };
            queue.BackColor = Color.White;
            queueCard.Controls.Add(queue);
            layout.Controls.Add(queueCard, 0, 4);
            layout.SetColumnSpan(queueCard, 3);

            status.Dock = DockStyle.Fill;
            status.ForeColor = Color.FromArgb(66, 80, 105);
            status.AutoEllipsis = true;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Text = "Paste a URL, drop a link, or choose a torrent to get started.";
            readout.AutoSize = true;
            readout.Dock = DockStyle.Fill;
            readout.TextAlign = ContentAlignment.MiddleRight;
            readout.ForeColor = Color.FromArgb(66, 80, 105);
            readout.Margin = new Padding(12, 0, 0, 0);
            var statusRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            statusRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            statusRow.Controls.Add(status, 0, 0);
            statusRow.Controls.Add(readout, 1, 0);
            layout.Controls.Add(statusRow, 0, 5);
            layout.SetColumnSpan(statusRow, 3);

            stop.Click += delegate {
                var row = Selected();
                if (row == active && worker != null) PauseWorker();
                else if (row != null && State(row) == "Queued") { SetState(row, "Paused"); RefreshButtons(); }
            };
            retry.Click += delegate {
                var row = Selected();
                if (row == null) return;
                string state = State(row);
                if (state != "Paused" && state != "Stopped" && state != "Failed") return;
                row.ToolTipText = row.Text;
                SetState(row, "Queued");
                StartNext();
                RefreshButtons();
            };

            ConfigureDragAndDrop();
            ConfigureShortcuts();

            ipv4Only.Checked = savedSettings.Ipv4Only;
            FillLimitCombo(downloadLimit, "max-overall-download-limit");
            FillLimitCombo(uploadLimit, "max-overall-upload-limit");

            Log("AriaDock " + AppInfo.Version + " ready.");
            Shown += delegate {
                if (restoreJobs && !edgeTransfer) RestoreJobs();
                CreateTray();
                if (!edgeTransfer && !SuppressBrowserRegistration) {
                    string message;
                    BrowserIntegration.EnsureRegistered(false, out message);
                    Log(message);
                    if (AppUpdater.ShouldAutoCheck(savedSettings, DateTime.UtcNow))
                        CheckForUpdatesAsync(false);
                }
                RefreshReadout();
                RefreshButtons();
                if (!edgeTransfer && !string.IsNullOrEmpty(initialSource)) {
                    url.Text = initialSource;
                    AddDownload();
                }
            };
            FormClosed += delegate {
                foreach (FileStream lease in leases.Values) lease.Dispose();
                if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (!edgeTransfer && worker != null &&
                    MessageBox.Show(this, "Pause the current download and save the queue before closing?",
                        "Close download manager", MessageBoxButtons.YesNo) != DialogResult.Yes) {
                    e.Cancel = true;
                    return;
                }
                closing = true;
                if (worker != null) {
                    PauseWorker();
                    try { if (!worker.WaitForExit(8000)) KillWorker(); }
                    catch (InvalidOperationException) { }
                }
                SaveSettings();
            };
            Activated += delegate { OfferClipboardLink(); };

            RefreshButtons();
            ResumeLayout(true);
            if (savedSettings.Maximized) WindowState = FormWindowState.Maximized;
        }

        TextBox logBox;
        internal bool SuppressBrowserRegistration { get; set; }
        internal bool PersistSettings { get; set; }

        internal long ExpectedBytes { set { expectedBytes = value; } }
        internal string BrowserAgent { set { browserAgent = value; } }
        internal string Referrer { set { referer = value; } }
        internal string Result { get { return edgeResult; } }

        internal void EnterEdgeMode(string link) {
            edgeTransfer = true;
            PersistSettings = false;
            SuppressBrowserRegistration = true;
            Text = "AriaDock — Download from Microsoft Edge";
            url.Text = link;
            url.ReadOnly = true;
            status.Text = "Choose Download with manager or Continue in Edge.";
            TopMost = true;
            LabelButton(addButton, "Use manager");
            layout.Controls.Remove(toolsRow);
            layout.Controls.Add(edgeButton, 2, 0);
            edgeButton.Visible = true;
        }

        static Icon LoadAppIcon() {
            try {
                Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                return icon ?? SystemIcons.Application;
            } catch (Exception) {
                return SystemIcons.Application;
            }
        }

        void Log(string message) {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
            logLines.Add(line);
            if (logLines.Count > 2000) {
                logLines.RemoveRange(0, 500);
                logBox.Text = string.Join(Environment.NewLine, logLines.ToArray()) + Environment.NewLine;
                logBox.SelectionStart = logBox.TextLength;
                logBox.ScrollToCaret();
                return;
            }
            logBox.AppendText(line + Environment.NewLine);
        }

        static string ValidateOutput(string path, long expected) {
            try {
                var info = new FileInfo(path);
                if (!info.Exists) return "The downloaded file is missing.";
                if (expected > 0 && info.Length != expected)
                    return "Expected " + expected + " bytes but the server delivered " + info.Length + " bytes.";
                if (info.Length > 0 && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) {
                    using (var archive = System.IO.Compression.ZipFile.OpenRead(path)) {
                        var count = archive.Entries.Count;
                    }
                }
                return null;
            } catch (Exception ex) {
                return "File verification failed: " + ex.Message;
            }
        }

        Panel InputCard(TextBox box) {
            box.BorderStyle = BorderStyle.None;
            box.Dock = DockStyle.Fill;
            box.BackColor = Color.White;
            box.ForeColor = ForeColor;
            var card = new Panel {
                Dock = DockStyle.Fill, BackColor = Color.White,
                Padding = new Padding(10, 6, 10, 5), Margin = new Padding(3, 5, 8, 5)
            };
            card.Controls.Add(box);
            card.Paint += delegate(object sender, PaintEventArgs e) {
                Color border = box.Focused ? Color.FromArgb(51, 78, 174) : Color.FromArgb(208, 218, 234);
                using (var pen = new Pen(border))
                    e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
            };
            box.GotFocus += delegate { card.Invalidate(); };
            box.LostFocus += delegate { card.Invalidate(); };
            return card;
        }

        Label Caption(string value) {
            return new Label { Text = value, AutoSize = true, Anchor = AnchorStyles.Left };
        }

        // These monochrome symbols use the existing button font and scale with its label.
        static void LabelButton(Button button, string label) {
            var rounded = (RoundedButton)button;
            switch (label) {
                case "Pause": rounded.IconName = "pause"; break;
                case "Resume": rounded.IconName = "resume"; break;
                case "Open file": rounded.IconName = "openfile"; break;
                case "Options": rounded.IconName = "options"; break;
                case "Browse...": case "Open folder": rounded.IconName = "browse"; break;
                case "Add download": case "Use manager": rounded.IconName = "adddownload"; break;
                default: rounded.IconName = null; break;
            }
            rounded.UpdateIcon();
            string symbol;
            switch (label) {
                case "Add download": case "Use manager": symbol = "↓"; break;
                case "Continue in Edge": symbol = "↗"; break;
                case "Done": case "Apply": symbol = "✓"; break;
                case "Options": symbol = "⚙"; break;
                case "Pause": case "Stop": symbol = "■"; break;
                case "Resume": case "Retry": case "Reset defaults": symbol = "↻"; break;
                case "Browse...": case "Open folder": symbol = "▱"; break;
                case "Open file": symbol = "▤"; break;
                case "List files...": symbol = "☰"; break;
                case "Version": symbol = "ⓘ"; break;
                case "Option help": symbol = "ⓘ"; break;
                default: symbol = ""; break;
            }
            button.AccessibleName = label;
            button.Text = rounded.IconName != null || symbol.Length == 0 ? label : symbol + "  " + label;
        }

        static void StyleButton(Button b) {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = Color.FromArgb(229, 235, 245);
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(215, 224, 240);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(199, 211, 232);
            b.ForeColor = Color.FromArgb(39, 62, 98);
            b.Cursor = Cursors.Hand;
            b.Padding = new Padding(7, 0, 7, 0);
        }

        Button ActionButton(string label, EventHandler click) {
            var button = new RoundedButton { Text = label, AutoSize = true, Dock = DockStyle.Fill };
            StyleButton(button);
            LabelButton(button, label);
            button.Click += click;
            return button;
        }

        ListViewItem Selected() {
            return queue.SelectedItems.Count == 0 ? null : queue.SelectedItems[0];
        }

        string State(ListViewItem row) {
            return row.SubItems[1].Text;
        }

        void SetState(ListViewItem row, string value) {
            row.SubItems[1].Text = value;
            if (value == "Complete" || value == "Seeding") row.SubItems[3].Text = "100%";
            else if (value == "Queued") row.SubItems[3].Text = "0%";
            else if (value == "Metadata" || value == "Downloading") row.SubItems[3].Text = "—";
            row.UseItemStyleForSubItems = false;
            row.SubItems[1].ForeColor = value == "Failed" ? Color.Firebrick
                : value == "Complete" || value == "Seeding" ? Color.SeaGreen
                : value == "Downloading" || value == "Metadata" ? Color.FromArgb(51, 78, 174)
                : SystemColors.GrayText;
            RefreshReadout();
        }

        void RefreshButtons() {
            var row = Selected();
            string state = row == null ? "" : State(row);
            stop.Enabled = state == "Downloading" || state == "Seeding" || state == "Metadata" || state == "Queued";
            retry.Enabled = state == "Paused" || state == "Stopped" || state == "Failed";
            RefreshReadout();
        }

        void RefreshReadout() {
            if (readout == null || queue == null) return;
            int queued = 0, activeCount = 0, waiting = 0;
            foreach (ListViewItem row in queue.Items) {
                switch (State(row)) {
                    case "Queued": queued++; break;
                    case "Downloading":
                    case "Metadata":
                    case "Seeding": activeCount++; break;
                    case "Paused":
                    case "Stopped":
                    case "Failed": waiting++; break;
                }
            }
            string text;
            if (queue.Items.Count == 0) text = "No downloads";
            else if (activeCount > 0 && lastStatus != null)
                text = Humanize.FormatRate(lastStatus.PrimarySpeed) + "  ·  " + queue.Items.Count + " in queue";
            else text = queue.Items.Count + " in queue";
            if (queued > 0) text += "  ·  " + queued + " queued";
            if (waiting > 0) text += "  ·  " + waiting + " waiting";
            readout.Text = text;
        }

        void KillWorker() {
            if (worker != null) {
                try { worker.Kill(); }
                catch (InvalidOperationException) { }
            }
        }

        void AddDownload() {
            AddSource(url.Text, true);
        }

        /// <summary>Validates, de-duplicates and queues one link or file path.</summary>
        void AddSource(string text, bool clearInput) {
            DownloadSource source;
            string error;
            if (!DownloadSource.TryCreate(text, true, !edgeTransfer, out source, out error)) {
                status.Text = error;
                url.Focus();
                return;
            }
            if (edgeTransfer && source.Kind != SourceKind.Http && source.Kind != SourceKind.Magnet) {
                status.Text = "This window only accepts web or magnet links.";
                return;
            }
            foreach (ListViewItem existing in queue.Items) {
                if (!DownloadSource.SameSource(existing.Text, source.Value)) continue;
                existing.Selected = true;
                status.Text = "Already in the queue (" + State(existing) + ").";
                RefreshButtons();
                return;
            }
            string path;
            try {
                path = Directory.CreateDirectory(folder.Text.Trim()).FullName;
            } catch (Exception ex) {
                status.Text = ex.Message;
                return;
            }
            var row = new ListViewItem(new string[] { source.Value, "Queued", "", "0%" });
            row.Tag = path;
            row.ToolTipText = source.Value;
            configurations[row] = OptionCatalog.BuildConfiguration(settings, null);
            queue.Items.Add(row);
            SaveJob(row);
            row.Selected = true;
            if (edgeTransfer) addButton.Enabled = false;
            if (clearInput) url.Clear();
            url.Focus();
            status.Text = "Added " + source.DisplayName + ".";
            StartNext();
            RefreshButtons();
        }

        static string DescribeSource(string source) {
            if (File.Exists(source)) return Path.GetFileName(source);
            Uri uri;
            if (Uri.TryCreate(source, UriKind.Absolute, out uri)) {
                if (uri.Scheme == "magnet") return "magnet link";
                return uri.Host;
            }
            return source;
        }

        void StartNext() {
            if (worker != null || preparing || closing) return;
            foreach (ListViewItem row in queue.Items) {
                if (State(row) != "Queued") continue;
                TorrentJob torrent;
                torrents.TryGetValue(row, out torrent);
                if (torrent == null && TorrentSource(row.Text)) { PrepareTorrent(row); return; }

                string configuration;
                if (!configurations.TryGetValue(row, out configuration))
                    configuration = OptionCatalog.BuildConfiguration(settings, null);
                SaveJob(row);
                active = row;
                stopping = false;
                SetState(row, "Downloading");
                row.SubItems[2].Text = "";
                Log("Starting transfer from " + DescribeSource(row.Text) + " to " + row.Tag);
                Log(ipv4Only.Checked ? "Network mode: IPv4 only" : "Network mode: automatic");

                string savedPath = null;
                bool failedReceipt = false;
                var paths = new List<string>();
                string configPath = Path.Combine(Path.GetTempPath(), "aria2-" + Guid.NewGuid().ToString("N") + ".conf");

                var arguments = new StringBuilder();
                arguments.Append("--auto-save-interval=1 ");
                if (ipv4Only.Checked) arguments.Append("--disable-ipv6=true ");
                if (browserAgent != null) arguments.Append("--user-agent=").Append(CommandLine.Quote(browserAgent)).Append(' ');
                if (referer != null) arguments.Append("--referer=").Append(CommandLine.Quote(referer)).Append(' ');
                arguments.Append("--conf-path=").Append(CommandLine.Quote(configPath)).Append(' ');
                arguments.Append("--seed-time=").Append(torrent == null ? 0 : torrent.SeedMinutes).Append(' ');
                if (torrent != null) {
                    arguments.Append("--seed-ratio=")
                        .Append((torrent.Ratio ?? 1M).ToString(CultureInfo.InvariantCulture)).Append(' ');
                    arguments.Append("--select-file=").Append(torrent.Indices).Append(' ');
                }
                arguments.Append("--console-log-level=info --enable-color=false --show-console-readout=true " +
                    "--summary-interval=0 --auto-file-renaming=true --follow-torrent=false --follow-metalink=false " +
                    "--download-result=full ");
                arguments.Append("--dir=").Append(CommandLine.Quote((string)row.Tag)).Append(' ');
                arguments.Append(IsList(row.Text) ? "--input-file=" : "-- ");
                arguments.Append(CommandLine.Quote(torrent == null ? row.Text : torrent.Metadata));

                var proc = new Process();
                proc.StartInfo = new ProcessStartInfo(engine, arguments.ToString()) {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                DataReceivedEventHandler output = delegate(object sender, DataReceivedEventArgs e) {
                    string line = e.Data;
                    if (string.IsNullOrWhiteSpace(line) || closing) return;
                    Post(delegate {
                        if (worker != proc) return;
                        Log(Redactor.Sanitize(line.TrimEnd()));
                        var controlFile = Regex.Match(line, @"Saving the segment file (.+)\.aria2$");
                        if (controlFile.Success && torrent == null && !IsList(row.Text)) {
                            string partialPath = controlFile.Groups[1].Value.Trim();
                            string existing;
                            if (!partialOutputs.TryGetValue(row, out existing) || existing != partialPath) {
                                partialOutputs[row] = partialPath;
                                SaveJob(row);
                            }
                        }
                        DownloadReceipt receipt;
                        if (DownloadReceipt.TryParse(line, out receipt)) {
                            if (receipt.Succeeded) {
                                if (receipt.Path != null) { savedPath = receipt.Path; paths.Add(savedPath); }
                            } else failedReceipt = true;
                        }
                        TransferStatus snapshot = TransferStatus.Parse(line);
                        if (snapshot != null) {
                            lastStatus = snapshot;
                            string summary = snapshot.Summary();
                            row.SubItems[2].Text = summary;
                            if (torrent != null) torrent.Stats = summary;
                            row.ToolTipText = summary;
                            UpdatePercent(row, snapshot);
                            if (torrent != null && snapshot.Seeding && State(row) != "Seeding") {
                                SetState(row, "Seeding");
                                RefreshButtons();
                            }
                            RefreshReadout();
                        }
                        if (line.IndexOf("errorCode=", StringComparison.OrdinalIgnoreCase) >= 0)
                            row.ToolTipText = line.Trim();
                    });
                };
                proc.OutputDataReceived += output;
                proc.ErrorDataReceived += output;
                try {
                    string partialPath;
                    if (torrent == null && partialOutputs.TryGetValue(row, out partialPath) &&
                        File.Exists(partialPath + ".aria2") &&
                        string.Equals(Path.GetDirectoryName(Path.GetFullPath(partialPath)), (string)row.Tag,
                            StringComparison.OrdinalIgnoreCase))
                        configuration = OptionCatalog.WithOption(configuration, "out", Path.GetFileName(partialPath));
                    File.WriteAllText(configPath, configuration, new UTF8Encoding(false));
                    proc.StartInfo.Arguments = CheckpointArguments() + proc.StartInfo.Arguments;
                    worker = proc;
                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                        proc.WaitForExit();
                        int code = proc.ExitCode;
                        ReleaseSentinel();
                        RemoveConfig(configPath);
                        Post(delegate {
                            worker = null;
                            active = null;
                            proc.Dispose();
                            if (torrent != null && torrent.Files != null && torrent.Files.Length > 0) {
                                paths.Clear();
                                foreach (string relative in torrent.Files) paths.Add(Path.Combine((string)row.Tag, relative));
                                savedPath = paths[0];
                            }
                            bool seeding = State(row) == "Seeding";
                            string result;
                            if (stopping && !seeding) result = "Paused";
                            else if ((code == 0 || seeding) && !failedReceipt && savedPath != null && File.Exists(savedPath))
                                result = "Complete";
                            else result = "Failed";
                            if (result == "Complete" && torrent == null && savedPath != null) {
                                string issue = ValidateOutput(savedPath, expectedBytes);
                                if (issue != null) { result = "Failed"; row.ToolTipText = issue; }
                            }
                            Log(result + "  " + (result == "Failed" ? row.ToolTipText : savedPath));
                            SetState(row, result);
                            if (result == "Failed" && row.ToolTipText == row.Text)
                                row.ToolTipText = code == 0
                                    ? "aria2 exited without a verified output file."
                                    : "aria2 exit code " + code;
                            if (result == "Complete") {
                                ForgetJob(row);
                                row.SubItems[2].Text = savedPath ?? "Complete";
                                row.ToolTipText = savedPath ?? row.Text;
                            }
                            status.Text = result == "Failed" ? row.ToolTipText : result + "  " + (savedPath ?? row.Text);
                            if (result == "Complete") {
                                Notify("Download complete", savedPath != null ? Path.GetFileName(savedPath) : DescribeSource(row.Text));
                            } else if (result == "Failed") {
                                Notify("Download failed", row.ToolTipText);
                            }
                            if (edgeTransfer && result == "Complete") {
                                edgeResult = "manager";
                                LabelButton(edgeButton, "Done");
                                Log("Verified. Click Done to finish the Edge handoff.");
                            }
                            if (edgeTransfer && result == "Failed")
                                status.Text += "  Choose Continue in Edge or retry.";
                            lastStatus = null;
                            FinishRemoval(row);
                            StartNext();
                            RefreshButtons();
                        });
                    });
                } catch (Exception ex) {
                    ReleaseSentinel();
                    RemoveConfig(configPath);
                    worker = null;
                    active = null;
                    proc.Dispose();
                    SetState(row, "Failed");
                    row.ToolTipText = status.Text = ex.Message;
                    continue;
                }
                break;
            }
            RefreshButtons();
        }

        static void RemoveConfig(string path) {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void Post(MethodInvoker callback) {
            if (closing || !IsHandleCreated) return;
            try { BeginInvoke(callback); }
            catch (InvalidOperationException) { }
        }

        void SaveSettings() {
            if (!PersistSettings || edgeTransfer) return;
            try {
                savedSettings.Options = new Dictionary<string, string>(settings, StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(folder.Text)) savedSettings.DownloadFolder = folder.Text.Trim();
                savedSettings.Ipv4Only = ipv4Only.Checked;
                savedSettings.ShowLog = console.Visible;
                savedSettings.Maximized = WindowState == FormWindowState.Maximized;
                if (WindowState == FormWindowState.Normal) {
                    // Store logical units; the form is scaled again from 96 DPI on load.
                    int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
                    savedSettings.WindowWidth = (int)Math.Round(ClientSize.Width * 96.0 / dpi);
                    savedSettings.WindowHeight = (int)Math.Round(ClientSize.Height * 96.0 / dpi);
                }
                settingsStore.Save(savedSettings);
            } catch (Exception ex) {
                Log("Could not save settings: " + ex.Message);
            }
        }

        /// <summary>Used by the screenshot helper so the layout can be reviewed with realistic rows.</summary>
        internal void PopulateDemo() {
            url.Text = "https://example.com/releases/AriaDock-1.1.0-x64.zip";
            folder.Text = @"C:\Users\You\Downloads";
            AddDemoRow("https://example.com/releases/AriaDock-1.1.0-x64.zip", "Downloading",
                "↓ 4.2 MiB/s   Connections 8   ETA 18s", "42%");
            AddDemoRow("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=Ubuntu%2024.04%20Desktop%20amd64",
                "Seeding", "Seeding  ↑ 1.1 MiB/s   Seeders 12", "100%");
            AddDemoRow("https://example.com/datasets/measurements-2026.csv", "Failed",
                "errorCode=19: name resolution failed", "—");
            queue.Items[0].Selected = true;
            status.Text = "Downloading AriaDock-1.1.0-x64.zip to C:\\Users\\You\\Downloads";
            RefreshButtons();
            RefreshReadout();
        }

        void AddDemoRow(string source, string state, string transfer, string percent) {
            var row = new ListViewItem(new string[] { source, state, transfer, percent });
            row.Tag = AppPaths.DefaultDownloadFolder;
            row.ToolTipText = transfer;
            row.UseItemStyleForSubItems = false;
            row.SubItems[1].ForeColor = state == "Failed" ? Color.Firebrick
                : state == "Seeding" ? Color.SeaGreen
                : Color.FromArgb(51, 78, 174);
            queue.Items.Add(row);
        }
    }
}
