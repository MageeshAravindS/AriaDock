using System;
using System.IO;

namespace AriaDock.Core {
    public static class AppPaths {
        public const string NativeHostRegistryKey =
            @"Software\Microsoft\Edge\NativeMessagingHosts\local.aria2.manager";

        /// <summary>Per-user application data (settings, generated browser host manifest).</summary>
        public static string Root {
            get {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AriaDock");
            }
        }

        /// <summary>
        /// Saved queue. The original folder name is kept so queues created by older builds
        /// are still restored after upgrading.
        /// </summary>
        public static string QueueRoot {
            get {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Aria2DownloadManager", "Queue");
            }
        }

        public static string SettingsFile {
            get { return Path.Combine(Root, "settings.bin"); }
        }

        public static string NativeHostManifest {
            get { return Path.Combine(Root, "edge-host.json"); }
        }

        public static string UpdatesRoot {
            get { return Path.Combine(Root, "Updates"); }
        }

        public static string DefaultDownloadFolder {
            get {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
        }
    }

    public static class AppInfo {
        public const string ProductName = "AriaDock";
        public const string Version = "1.1.0";
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/MageeshAravindS/AriaDock/releases/latest";
        public const string ReleasesPageUrl = "https://github.com/MageeshAravindS/AriaDock/releases";
    }
}
