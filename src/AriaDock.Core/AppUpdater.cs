using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace AriaDock.Core {
    /// <summary>Numeric major.minor.patch version used for update comparisons.</summary>
    public struct AppVersion : IComparable<AppVersion> {
        public int Major { get; private set; }
        public int Minor { get; private set; }
        public int Patch { get; private set; }

        public AppVersion(int major, int minor, int patch) : this() {
            Major = major;
            Minor = minor;
            Patch = patch;
        }

        public static bool TryParse(string raw, out AppVersion version) {
            version = default(AppVersion);
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string text = raw.Trim();
            if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text.Substring(1);
            int suffix = text.IndexOfAny(new[] { '-', '+' });
            if (suffix >= 0) text = text.Substring(0, suffix);
            string[] parts = text.Split('.');
            if (parts.Length != 3) return false;
            int major, minor, patch;
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out major) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minor) ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out patch))
                return false;
            version = new AppVersion(major, minor, patch);
            return true;
        }

        public int CompareTo(AppVersion other) {
            int c = Major.CompareTo(other.Major);
            if (c != 0) return c;
            c = Minor.CompareTo(other.Minor);
            return c != 0 ? c : Patch.CompareTo(other.Patch);
        }

        public override string ToString() {
            return string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}", Major, Minor, Patch);
        }
    }

    public sealed class UpdateRelease {
        public string Version { get; set; }
        public string Title { get; set; }
        public string Notes { get; set; }
        public string ReleaseUrl { get; set; }
        public string DownloadUrl { get; set; }
        public string AssetName { get; set; }
        public long AssetSize { get; set; }
        public string ExpectedSha256 { get; set; }
        public string PublishedAt { get; set; }
    }

    public sealed class UpdateCheckResult {
        public bool IsUpdateAvailable { get; set; }
        public UpdateRelease Release { get; set; }
        public string StatusMessage { get; set; }
    }

    /// <summary>
    /// Pure update-metadata parser, version comparator, and MSI package verifier.
    /// Network transport and UI live in src/AriaDock so this class stays unit-testable.
    /// </summary>
    public static class AppUpdater {
        static readonly byte[] MsiMagic = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };
        public static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(12);

        public static bool ShouldAutoCheck(AppSettings settings, DateTime utcNow) {
            if (settings == null || !settings.AutoCheckUpdates) return false;
            if (settings.LastUpdateCheckUtcTicks <= 0) return true;
            long elapsed = utcNow.Ticks - settings.LastUpdateCheckUtcTicks;
            return elapsed < 0 || elapsed >= AutoCheckInterval.Ticks;
        }

        public static bool ShouldNotify(UpdateRelease release, AppSettings settings) {
            if (release == null || string.IsNullOrEmpty(release.Version)) return false;
            if (settings != null && !string.IsNullOrEmpty(settings.SkippedVersion) &&
                string.Equals(settings.SkippedVersion, release.Version, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }

        public static UpdateCheckResult ParseGitHubRelease(string json, string currentVersion) {
            if (string.IsNullOrWhiteSpace(json)) {
                return new UpdateCheckResult {
                    IsUpdateAvailable = false,
                    StatusMessage = "Empty response from update server."
                };
            }
            AppVersion current;
            if (!AppVersion.TryParse(currentVersion, out current)) {
                return new UpdateCheckResult {
                    IsUpdateAvailable = false,
                    StatusMessage = "Current application version is invalid."
                };
            }

            Dictionary<string, object> root;
            try {
                var serializer = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 };
                root = serializer.Deserialize<Dictionary<string, object>>(json);
            } catch (Exception) {
                return new UpdateCheckResult {
                    IsUpdateAvailable = false,
                    StatusMessage = "Update metadata could not be parsed."
                };
            }
            if (root == null) {
                return new UpdateCheckResult {
                    IsUpdateAvailable = false,
                    StatusMessage = "Update metadata was empty."
                };
            }

            if (ReadBool(root, "draft") || ReadBool(root, "prerelease")) {
                return new UpdateCheckResult {
                    IsUpdateAvailable = false,
                    StatusMessage = "You are running the latest stable release (" + current + ")."
                };
            }

            AppVersion remote;
            string tag = ReadString(root, "tag_name");
            if (!AppVersion.TryParse(tag, out remote)) {
                return new UpdateCheckResult {
                    IsUpdateAvailable = false,
                    StatusMessage = "Release tag '" + (tag ?? "") + "' is not a valid version."
                };
            }

            if (remote.CompareTo(current) <= 0) {
                return new UpdateCheckResult {
                    IsUpdateAvailable = false,
                    StatusMessage = "AriaDock " + current + " is up to date."
                };
            }

            UpdateRelease release = new UpdateRelease {
                Version = remote.ToString(),
                Title = ReadString(root, "name"),
                Notes = ReadString(root, "body") ?? string.Empty,
                ReleaseUrl = SafeHttpsUrl(ReadString(root, "html_url")) ?? AppInfo.ReleasesPageUrl,
                PublishedAt = ReadString(root, "published_at") ?? string.Empty
            };
            if (string.IsNullOrWhiteSpace(release.Title)) release.Title = "AriaDock " + release.Version;

            object assetsObj;
            if (root.TryGetValue("assets", out assetsObj)) {
                SelectMsiAsset(assetsObj as System.Collections.IEnumerable, release);
            }

            if (string.IsNullOrEmpty(release.DownloadUrl)) {
                return new UpdateCheckResult {
                    IsUpdateAvailable = false,
                    StatusMessage = "Release " + release.Version + " does not contain an HTTPS MSI installer."
                };
            }

            return new UpdateCheckResult {
                IsUpdateAvailable = true,
                Release = release,
                StatusMessage = "AriaDock " + release.Version + " is available."
            };
        }

        static void SelectMsiAsset(System.Collections.IEnumerable assets, UpdateRelease release) {
            if (assets == null) return;
            Dictionary<string, object> preferred = null;
            Dictionary<string, object> fallback = null;
            foreach (object item in assets) {
                var asset = item as Dictionary<string, object>;
                if (asset == null) continue;
                string name = ReadString(asset, "name");
                string url = SafeHttpsUrl(ReadString(asset, "browser_download_url"));
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url)) continue;
                if (!name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, "AriaDock-Setup-x64.msi", StringComparison.OrdinalIgnoreCase)) {
                    preferred = asset;
                    break;
                }
                if (fallback == null) fallback = asset;
            }
            Dictionary<string, object> chosen = preferred ?? fallback;
            if (chosen == null) return;
            release.AssetName = ReadString(chosen, "name");
            release.DownloadUrl = SafeHttpsUrl(ReadString(chosen, "browser_download_url"));
            release.AssetSize = ReadLong(chosen, "size");
            release.ExpectedSha256 = ParseSha256Digest(ReadString(chosen, "digest"));
        }

        public static string ParseSha256Digest(string digest) {
            if (string.IsNullOrWhiteSpace(digest)) return null;
            string text = digest.Trim();
            if (text.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                text = text.Substring("sha256:".Length).Trim();
            if (text.Length != 64) return null;
            foreach (char ch in text) {
                bool hex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
                if (!hex) return null;
            }
            return text.ToLowerInvariant();
        }

        public static string VerifyMsiPackage(string filePath, string expectedSha256) {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return "Downloaded installer file is missing.";
            var info = new FileInfo(filePath);
            if (info.Length < 512) return "Downloaded installer file is incomplete.";

            byte[] header = new byte[MsiMagic.Length];
            using (var stream = File.OpenRead(filePath)) {
                int read = stream.Read(header, 0, header.Length);
                if (read < MsiMagic.Length) return "Downloaded file is too small to be a valid MSI package.";
                for (int i = 0; i < MsiMagic.Length; i++) {
                    if (header[i] != MsiMagic[i]) return "Downloaded file is not a valid Windows Installer (.msi) package.";
                }
                if (!string.IsNullOrEmpty(expectedSha256)) {
                    stream.Position = 0;
                    using (var sha = SHA256.Create()) {
                        byte[] hash = sha.ComputeHash(stream);
                        string actual = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
                        if (!string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                            return "Installer checksum verification failed.";
                    }
                }
            }
            return null;
        }

        static string SafeHttpsUrl(string raw) {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            Uri uri;
            if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out uri)) return null;
            return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                ? uri.AbsoluteUri
                : null;
        }

        static string ReadString(Dictionary<string, object> map, string key) {
            object value;
            return map.TryGetValue(key, out value) ? value as string : null;
        }

        static bool ReadBool(Dictionary<string, object> map, string key) {
            object value;
            return map.TryGetValue(key, out value) && value is bool && (bool)value;
        }

        static long ReadLong(Dictionary<string, object> map, string key) {
            object value;
            if (!map.TryGetValue(key, out value) || value == null) return 0;
            if (value is int) return (int)value;
            if (value is long) return (long)value;
            long parsed;
            return long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out parsed) ? parsed : 0;
        }
    }
}
