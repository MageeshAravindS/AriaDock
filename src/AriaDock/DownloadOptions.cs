using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using AriaDock.Core;

namespace AriaDock {
    partial class DownloadManager {
        static bool IsList(string path) {
            return File.Exists(path) &&
                (path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith(".list", StringComparison.OrdinalIgnoreCase));
        }

        void PickSource() {
            using (var picker = new OpenFileDialog {
                Filter = "Torrent, Metalink or URL list|*.torrent;*.meta4;*.metalink;*.txt;*.list"
            }) {
                if (picker.ShowDialog(this) == DialogResult.OK) {
                    url.Text = picker.FileName;
                    url.Focus();
                }
            }
        }

        void ShowReference(string arguments) {
            try {
                using (var process = new Process {
                    StartInfo = new ProcessStartInfo(engine, arguments) {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true
                    }
                }) {
                    process.Start();
                    string output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit();
                    using (var dialog = new Form {
                        Icon = AppIcon,
                        AutoScaleDimensions = new SizeF(96, 96),
                        AutoScaleMode = AutoScaleMode.Dpi,
                        Text = "aria2 reference",
                        Size = new Size(800, 560),
                        StartPosition = FormStartPosition.CenterParent,
                        Font = Font
                    }) {
                        dialog.Controls.Add(new TextBox {
                            Multiline = true,
                            ReadOnly = true,
                            ScrollBars = ScrollBars.Both,
                            WordWrap = false,
                            Dock = DockStyle.Fill,
                            Text = output.Replace("\r\n", "\n").Replace("\n", Environment.NewLine),
                            Font = new Font("Consolas", 10)
                        });
                        dialog.ShowDialog(this);
                    }
                }
            } catch (Exception ex) {
                MessageBox.Show(this, ex.Message, "aria2", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void EditOptions() {
            using (var dialog = new Form {
                Icon = AppIcon,
                AutoScaleDimensions = new SizeF(96, 96),
                AutoScaleMode = AutoScaleMode.Dpi,
                Text = "Download options",
                Size = new Size(780, 600),
                MinimumSize = new Size(660, 460),
                Font = Font,
                Padding = new Padding(12),
                StartPosition = FormStartPosition.CenterParent
            }) {
                var tabs = new TabControl { Dock = DockStyle.Fill };
                var inputs = new Dictionary<string, Control>();
                var pages = new Dictionary<string, TableLayoutPanel>();
                var defaults = new Dictionary<string, string>();

                foreach (OptionField field in OptionCatalog.Fields) {
                    string current;
                    if (!settings.TryGetValue(field.Key, out current) || current.Length == 0)
                        current = field.DefaultValue;
                    TableLayoutPanel table;
                    if (!pages.TryGetValue(field.Group, out table)) {
                        var page = new TabPage(field.Group) { AutoScroll = true, BackColor = Color.White };
                        table = new TableLayoutPanel {
                            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2,
                            Padding = new Padding(12)
                        };
                        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
                        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
                        page.Controls.Add(table);
                        tabs.TabPages.Add(page);
                        pages.Add(field.Group, table);
                    }
                    Control input;
                    if (field.Presets.Length > 0) {
                        var combo = new ComboBox {
                            DropDownStyle = field.FixedChoices ? ComboBoxStyle.DropDownList : ComboBoxStyle.DropDown
                        };
                        combo.Items.AddRange(field.Presets);
                        combo.Text = current;
                        input = combo;
                    } else {
                        input = new TextBox { Text = current, UseSystemPasswordChar = field.IsSecret };
                    }
                    input.Dock = DockStyle.Fill;
                    input.Margin = new Padding(4, 5, 4, 5);
                    input.AccessibleName = field.Label;
                    table.Controls.Add(Caption(field.Label));
                    table.Controls.Add(input);
                    inputs.Add(field.Key, input);
                    defaults.Add(field.Key, field.DefaultValue);
                }

                var autoUpdateBox = new CheckBox {
                    Text = "Check for updates automatically on startup",
                    Checked = savedSettings.AutoCheckUpdates,
                    AutoSize = true,
                    Dock = DockStyle.Bottom,
                    Padding = new Padding(0, 8, 0, 4)
                };

                var actions = new FlowLayoutPanel {
                    Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Padding = new Padding(0, 8, 0, 0)
                };
                var apply = ActionButton("Apply", delegate {
                    var next = new Dictionary<string, string>(settings, StringComparer.Ordinal);
                    foreach (KeyValuePair<string, Control> pair in inputs) {
                        string value = pair.Value.Text;
                        string error = OptionCatalog.Validate(pair.Key, value);
                        if (error != null) {
                            tabs.SelectedTab = (TabPage)pair.Value.Parent.Parent;
                            pair.Value.Focus();
                            MessageBox.Show(dialog, error, pair.Value.AccessibleName);
                            return;
                        }
                        if (value.Length == 0 || value == defaults[pair.Key]) next.Remove(pair.Key);
                        else next[pair.Key] = value;
                    }
                    settings.Clear();
                    foreach (KeyValuePair<string, string> pair in next) settings.Add(pair.Key, pair.Value);
                    savedSettings.AutoCheckUpdates = autoUpdateBox.Checked;
                    SyncLimitCombos();
                    SaveSettings();
                    dialog.Close();
                });
                apply.BackColor = Color.FromArgb(51, 78, 174);
                apply.ForeColor = Color.White;

                actions.Controls.Add(ActionButton("Reset defaults", delegate {
                    foreach (KeyValuePair<string, Control> pair in inputs) pair.Value.Text = defaults[pair.Key];
                }));
                actions.Controls.Add(ActionButton("Repair Edge integration", delegate {
                    string message;
                    bool ok = BrowserIntegration.EnsureRegistered(true, out message);
                    Log(message);
                    MessageBox.Show(dialog, message, "Browser integration", MessageBoxButtons.OK,
                        ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                }));
                actions.Controls.Add(ActionButton("Option help", delegate { ShowReference("--no-conf -h#basic"); }));
                actions.Controls.Add(ActionButton("Version", delegate { ShowReference("--version"); }));
                actions.Controls.Add(ActionButton("List files...", delegate {
                    using (var pick = new OpenFileDialog { Filter = "Torrent or Metalink|*.torrent;*.meta4;*.metalink" })
                        if (pick.ShowDialog(dialog) == DialogResult.OK)
                            ShowReference("--no-conf --show-files -- " + CommandLine.Quote(pick.FileName));
                }));
                actions.Controls.Add(ActionButton("Check for updates", delegate {
                    dialog.Close();
                    CheckForUpdatesAsync(true);
                }));
                actions.Controls.Add(ActionButton("About", delegate {
                    ShowAboutDialog(dialog);
                }));
                actions.Controls.Add(apply);

                var hint = new Label {
                    Text = "Choose a preset or type a custom number, size or port range. " +
                        "Passwords are stored for this Windows account only.",
                    Dock = DockStyle.Top,
                    Height = 32
                };
                dialog.Controls.Add(tabs);
                dialog.Controls.Add(hint);
                dialog.Controls.Add(autoUpdateBox);
                dialog.Controls.Add(actions);
                dialog.ShowDialog(this);
            }
        }
    }
}
