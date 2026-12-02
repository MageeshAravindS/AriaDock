using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using AriaDock.Core;

namespace AriaDock {
    partial class DownloadManager {
        sealed class SavedJob {
            public string Source, Directory, Options, Output, Indices;
            public string[] Files, Owned;
            public long[] Starts, Lengths;
            public decimal? Ratio;
            public int SeedMinutes;
        }

        readonly Dictionary<ListViewItem, string> jobPaths = new Dictionary<ListViewItem, string>();
        readonly Dictionary<ListViewItem, FileStream> leases = new Dictionary<ListViewItem, FileStream>();
        readonly Dictionary<ListViewItem, string> partialOutputs = new Dictionary<ListViewItem, string>();
        readonly string resumeRoot = AppPaths.QueueRoot;
        Process checkpointSentinel;

        void SaveJob(ListViewItem row) {
            if (edgeTransfer) return;
            try {
                Directory.CreateDirectory(resumeRoot);
                string path;
                if (!jobPaths.TryGetValue(row, out path)) {
                    path = Path.Combine(resumeRoot, Guid.NewGuid().ToString("N") + ".job");
                    leases[row] = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
                        FileShare.None);
                    jobPaths[row] = path;
                }
                var data = new SavedJob { Source = row.Text, Directory = (string)row.Tag };
                string options;
                if (configurations.TryGetValue(row, out options)) data.Options = options;
                string output;
                if (partialOutputs.TryGetValue(row, out output)) data.Output = output;
                TorrentJob torrent;
                if (torrents.TryGetValue(row, out torrent)) {
                    if (!File.Exists(path + ".torrent")) File.Copy(torrent.Metadata, path + ".torrent");
                    data.Owned = torrent.Owned;
                    data.Starts = torrent.Starts;
                    data.Lengths = torrent.Lengths;
                    data.Ratio = torrent.Ratio;
                    data.Files = torrent.Files;
                    data.Indices = torrent.Indices;
                    data.SeedMinutes = torrent.SeedMinutes;
                }
                byte[] bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(data));
                File.WriteAllBytes(path + ".new", ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
                if (File.Exists(path)) File.Replace(path + ".new", path, null);
                else File.Move(path + ".new", path);
            } catch (Exception ex) {
                Log("Could not save resume information: " + ex.Message);
            }
        }

        void RestoreJobs() {
            if (edgeTransfer || !Directory.Exists(resumeRoot)) return;
            int restored = 0;
            foreach (string path in Directory.GetFiles(resumeRoot, "*.job")) {
                FileStream lease;
                try {
                    lease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
                        FileShare.None);
                } catch (IOException) {
                    continue;
                }
                try {
                    byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null,
                        DataProtectionScope.CurrentUser);
                    var data = new JavaScriptSerializer().Deserialize<SavedJob>(Encoding.UTF8.GetString(bytes));
                    if (data == null || string.IsNullOrEmpty(data.Source) || string.IsNullOrEmpty(data.Directory)) {
                        lease.Dispose();
                        continue;
                    }
                    bool duplicate = false;
                    foreach (ListViewItem existing in queue.Items) {
                        if (DownloadSource.SameSource(existing.Text, data.Source)) { duplicate = true; break; }
                    }
                    if (duplicate) { lease.Dispose(); continue; }
                    Directory.CreateDirectory(data.Directory);
                    var row = new ListViewItem(new[] { data.Source, "Paused", "Ready to resume", "—" });
                    row.Tag = data.Directory;
                    row.ToolTipText = data.Source;
                    if (!string.IsNullOrEmpty(data.Options)) configurations[row] = data.Options;
                    if (data.Files != null && File.Exists(path + ".torrent"))
                        torrents[row] = new TorrentJob {
                            Metadata = path + ".torrent",
                            Indices = data.Indices,
                            Owned = data.Owned,
                            Starts = data.Starts,
                            Lengths = data.Lengths,
                            Ratio = data.Ratio,
                            Files = data.Files,
                            SeedMinutes = data.SeedMinutes
                        };
                    if (data.Output != null) partialOutputs[row] = data.Output;
                    jobPaths[row] = path;
                    leases[row] = lease;
                    queue.Items.Add(row);
                    restored++;
                } catch (Exception ex) {
                    lease.Dispose();
                    Log("Could not restore job: " + ex.Message);
                }
            }
            if (restored > 0) {
                status.Text = "Restored " + restored + " download(s) from the queue. Select Resume to continue.";
                Log("Restored " + restored + " queued download(s).");
            }
            RefreshButtons();
        }

        void ForgetJob(ListViewItem row) {
            string path;
            if (!jobPaths.TryGetValue(row, out path)) return;
            RemoveConfig(path);
            RemoveConfig(path + ".torrent");
            RemoveConfig(path + ".new");
            FileStream lease;
            if (leases.TryGetValue(row, out lease)) lease.Dispose();
            RemoveConfig(path + ".lock");
            jobPaths.Remove(row);
            leases.Remove(row);
        }

        string CheckpointArguments() {
            // aria2 watches this PID and flushes its control file when the process exits.
            // Closing the manager also closes the stdin pipe and ends the sentinel.
            var sentinel = new Process {
                StartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /q") {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            sentinel.Start();
            checkpointSentinel = sentinel;
            return "--stop-with-process=" + sentinel.Id + " ";
        }

        void ReleaseSentinel() {
            var sentinel = System.Threading.Interlocked.Exchange(ref checkpointSentinel, null);
            if (sentinel == null) return;
            try { sentinel.StandardInput.Close(); }
            catch (IOException) { }
            catch (InvalidOperationException) { }
            sentinel.Dispose();
        }

        void PauseWorker() {
            if (worker == null || stopping) return;
            stopping = true;
            if (preparing) KillWorker();
            else ReleaseSentinel();
        }
    }
}
