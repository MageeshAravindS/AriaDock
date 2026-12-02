using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace AriaDock.Core {
    /// <summary>
    /// Everything the app remembers between runs. Kept as a plain data object so it can be
    /// serialized, sanitized and unit tested without touching the UI.
    /// </summary>
    public sealed class AppSettings {
        public AppSettings() {
            Options = new Dictionary<string, string>(StringComparer.Ordinal);
            DownloadFolder = AppPaths.DefaultDownloadFolder;
            ShowLog = true;
            WindowWidth = 980;
            WindowHeight = 730;
            AutoCheckUpdates = true;
            SkippedVersion = string.Empty;
        }

        public Dictionary<string, string> Options { get; set; }
        public string DownloadFolder { get; set; }
        public bool Ipv4Only { get; set; }
        public bool ShowLog { get; set; }
        public bool Maximized { get; set; }
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }
        public bool AutoCheckUpdates { get; set; }
        public string SkippedVersion { get; set; }
        public long LastUpdateCheckUtcTicks { get; set; }

        public static AppSettings Defaults() {
            return new AppSettings();
        }

        /// <summary>Clamps and drops unsafe entries from hand-edited or damaged data.</summary>
        public static AppSettings Sanitize(AppSettings data) {
            AppSettings result = Defaults();
            if (data == null) return result;
            if (data.Options != null) {
                int count = 0;
                foreach (KeyValuePair<string, string> pair in data.Options) {
                    if (count >= 128) break;
                    if (string.IsNullOrEmpty(pair.Key) || pair.Key.Length > 64) continue;
                    if (pair.Value == null || pair.Value.Length > 2048) continue;
                    if (pair.Key.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) continue;
                    if (pair.Value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) continue;
                    result.Options[pair.Key] = pair.Value;
                    count++;
                }
            }
            if (!string.IsNullOrWhiteSpace(data.DownloadFolder) && data.DownloadFolder.Length <= 512) {
                try {
                    if (data.DownloadFolder.IndexOfAny(Path.GetInvalidPathChars()) < 0)
                        result.DownloadFolder = data.DownloadFolder;
                } catch (ArgumentException) { }
            }
            result.Ipv4Only = data.Ipv4Only;
            result.ShowLog = data.ShowLog;
            result.Maximized = data.Maximized;
            result.WindowWidth = Math.Max(720, Math.Min(10000, data.WindowWidth));
            result.WindowHeight = Math.Max(620, Math.Min(10000, data.WindowHeight));
            result.AutoCheckUpdates = data.AutoCheckUpdates;
            if (!string.IsNullOrWhiteSpace(data.SkippedVersion) && data.SkippedVersion.Length <= 32) {
                string trimmed = data.SkippedVersion.Trim();
                bool safe = true;
                foreach (char ch in trimmed) {
                    if ((ch < '0' || ch > '9') && ch != '.') { safe = false; break; }
                }
                if (safe) result.SkippedVersion = trimmed;
            }
            result.LastUpdateCheckUtcTicks = data.LastUpdateCheckUtcTicks > 0 ? data.LastUpdateCheckUtcTicks : 0;
            return result;
        }
    }

    /// <summary>
    /// Stores settings per user, encrypted with DPAPI so saved HTTP/FTP passwords are not
    /// readable as plain text. Load and save never throw: a damaged file falls back to defaults.
    /// </summary>
    public sealed class SettingsStore {
        readonly string path;

        public SettingsStore(string path) {
            if (path == null) throw new ArgumentNullException("path");
            this.path = path;
        }

        public static SettingsStore Default() {
            return new SettingsStore(AppPaths.SettingsFile);
        }

        public string Path {
            get { return path; }
        }

        public AppSettings Load() {
            try {
                if (!File.Exists(path)) return AppSettings.Defaults();
                byte[] encrypted = File.ReadAllBytes(path);
                byte[] plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                var serializer = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
                var data = serializer.Deserialize<AppSettings>(Encoding.UTF8.GetString(plain));
                return AppSettings.Sanitize(data);
            } catch (Exception) {
                return AppSettings.Defaults();
            }
        }

        public bool Save(AppSettings settings) {
            try {
                string directory = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                var serializer = new JavaScriptSerializer();
                byte[] plain = Encoding.UTF8.GetBytes(serializer.Serialize(AppSettings.Sanitize(settings)));
                byte[] encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(temporary, encrypted);
                try {
                    if (File.Exists(path)) File.Replace(temporary, path, null);
                    else File.Move(temporary, path);
                } catch (IOException) {
                    File.Copy(temporary, path, true);
                    File.Delete(temporary);
                }
                return true;
            } catch (Exception) {
                return false;
            }
        }
    }
}
