using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using AriaDock.Core;

namespace AriaDock {
    partial class DownloadManager {
        sealed class TorrentJob {
            public string Metadata, Indices;
            public int SeedMinutes;
            public string[] Files, Owned;
            public long[] Starts, Lengths;
            public decimal? Ratio;
            public string Stats;
        }

        readonly Dictionary<ListViewItem, TorrentJob> torrents = new Dictionary<ListViewItem, TorrentJob>();

        static bool TorrentSource(string source) {
            Uri uri;
            return source.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase) ||
                (Uri.TryCreate(source, UriKind.Absolute, out uri) &&
                 uri.AbsolutePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase));
        }

        async Task<string> ReadMetadata(string arguments) {
            using (var process = new Process {
                StartInfo = new ProcessStartInfo(engine, arguments) {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                }
            }) {
                process.Start();
                worker = process;
                try {
                    Task<string> output = process.StandardOutput.ReadToEndAsync();
                    Task<string> errors = process.StandardError.ReadToEndAsync();
                    await Task.WhenAll(output, errors);
                    await Task.Run((Action)process.WaitForExit);
                    if (stopping || closing) throw new OperationCanceledException();
                    if (process.ExitCode != 0)
                        throw new IOException("aria2 metadata error " + process.ExitCode + ". " +
                            errors.Result.Trim() + " " + output.Result.Trim());
                    return output.Result;
                } finally {
                    worker = null;
                }
            }
        }

        async void PrepareTorrent(ListViewItem row) {
            preparing = true;
            active = row;
            stopping = false;
            SetState(row, "Metadata");
            row.SubItems[2].Text = "Reading torrent metadata";
            RefreshButtons();
            try {
                string file = row.Text;
                if (!File.Exists(file)) {
                    string directory = Directory.CreateDirectory(
                        Path.Combine(Path.GetTempPath(), "aria2-meta-" + Guid.NewGuid().ToString("N"))).FullName;
                    Disposed += delegate {
                        try {
                            foreach (string path in Directory.GetFiles(directory)) File.Delete(path);
                            Directory.Delete(directory);
                        } catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    };
                    bool magnet = file.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase);
                    await ReadMetadata("--no-conf --enable-color=false " +
                        (ipv4Only.Checked ? "--disable-ipv6=true " : "") + "--dir=" + CommandLine.Quote(directory) +
                        (magnet
                            ? " --bt-metadata-only=true --bt-save-metadata=true --seed-time=0"
                            : " --follow-torrent=false --out=source.torrent") +
                        " -- " + CommandLine.Quote(file));
                    file = Directory.GetFiles(directory, "*.torrent").Single();
                }
                string listing = await ReadMetadata("--no-conf --show-files -- " + CommandLine.Quote(file));
                var matches = Regex.Matches(listing, @"(?m)^\s*(\d+)\|\./([^\r\n]+)\r?\n *\|([^\r\n]+)")
                    .Cast<Match>().ToArray();
                if (matches.Length == 0)
                    throw new IOException("No selectable files were found in the torrent metadata.");
                if (closing || stopping || pendingRemoval.ContainsKey(row))
                    throw new OperationCanceledException();

                using (var dialog = new Form {
                    Icon = AppIcon,
                    Text = "Choose torrent files",
                    AutoScaleDimensions = new SizeF(96, 96),
                    AutoScaleMode = AutoScaleMode.Dpi,
                    Size = new Size(790, 500),
                    MinimumSize = new Size(690, 380),
                    StartPosition = FormStartPosition.CenterParent,
                    Font = Font,
                    Padding = new Padding(12)
                }) {
                    var list = new CheckedListBox {
                        Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true,
                        IntegralHeight = false
                    };
                    foreach (Match match in matches)
                        list.Items.Add(match.Groups[2].Value + "    " + match.Groups[3].Value, true);
                    var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
                    var seed = new NumericUpDown { Minimum = 0, Maximum = 10080, Value = 5, Width = 68 };
                    foreach (bool check in new[] { true, false })
                        bar.Controls.Add(ActionButton(check ? "Select all" : "Clear all", delegate {
                            for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, check);
                        }));
                    bar.Controls.Add(Caption("Seed for up to (min)"));
                    bar.Controls.Add(seed);
                    var ratio = new NumericUpDown {
                        Minimum = 0, Maximum = 100, DecimalPlaces = 2, Increment = 0.25M, Value = 1, Width = 72
                    };
                    bar.Controls.Add(Caption("Stop at ratio (0 = off)"));
                    bar.Controls.Add(ratio);
                    bar.Controls.Add(ActionButton("Download selected", delegate {
                        if (list.CheckedIndices.Count > 0) dialog.DialogResult = DialogResult.OK;
                        else MessageBox.Show(dialog, "Select at least one file.");
                    }));
                    dialog.Controls.Add(list);
                    dialog.Controls.Add(bar);
                    if (dialog.ShowDialog(this) != DialogResult.OK) throw new OperationCanceledException();

                    var selected = list.CheckedIndices.Cast<int>().Select(i => matches[i]).ToArray();
                    var job = new TorrentJob {
                        Metadata = file,
                        Indices = string.Join(",", selected.Select(m => m.Groups[1].Value)),
                        SeedMinutes = (int)seed.Value,
                        Files = selected.Select(m => m.Groups[2].Value).ToArray()
                    };
                    string destination = (string)row.Tag;
                    string root = Path.Combine(destination, job.Files[0].Split('/')[0]);
                    if ((File.Exists(root) || Directory.Exists(root)) && !File.Exists(root + ".aria2")) {
                        destination = Path.Combine(destination,
                            "Torrent " + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                            Guid.NewGuid().ToString("N").Substring(0, 6));
                        Directory.CreateDirectory(destination);
                        row.Tag = destination;
                        Log("Existing destination protected. Downloading into " + destination);
                    }
                    job.Ratio = ratio.Value;
                    long offset = 0;
                    var starts = new Dictionary<int, long>();
                    var lengths = new Dictionary<int, long>();
                    foreach (Match match in matches) {
                        int index = int.Parse(match.Groups[1].Value);
                        Match count = Regex.Match(match.Groups[3].Value, @"\(([\d,]+)\)");
                        long length = long.Parse(count.Groups[1].Value.Replace(",", ""),
                            System.Globalization.CultureInfo.InvariantCulture);
                        starts[index] = offset;
                        lengths[index] = length;
                        offset = checked(offset + length);
                    }
                    job.Starts = selected.Select(m => starts[int.Parse(m.Groups[1].Value)]).ToArray();
                    job.Lengths = selected.Select(m => lengths[int.Parse(m.Groups[1].Value)]).ToArray();
                    var related = matches.Select(m => m.Groups[2].Value)
                        .Concat(new[] { job.Files[0].Split('/')[0] + ".aria2" });
                    job.Owned = related.Where(relative => {
                        string full = TorrentPath.CombineOrNull(destination, relative);
                        return full != null && !File.Exists(full);
                    }).ToArray();
                    torrents[row] = job;
                    SetState(row, "Queued");
                }
            } catch (OperationCanceledException) {
                SetState(row, "Stopped");
                row.SubItems[2].Text = "Selection or metadata fetch canceled";
            } catch (Exception ex) {
                SetState(row, "Failed");
                row.ToolTipText = status.Text = ex.Message;
                Log(ex.Message);
            } finally {
                preparing = false;
                active = null;
                FinishRemoval(row);
                if (!closing) StartNext();
            }
        }
    }
}
