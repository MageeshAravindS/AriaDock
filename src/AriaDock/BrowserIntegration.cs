using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using AriaDock.Core;

namespace AriaDock {
    /// <summary>
    /// Registers the native messaging host for Edge. The manifest must contain an absolute
    /// path, which the installer cannot know at build time, so the app writes it on first
    /// run and repairs it whenever the executable or extension identity changes.
    /// </summary>
    static class BrowserIntegration {
        public static bool EnsureRegistered(bool force, out string message) {
            message = null;
            try {
                string executable = Application.ExecutablePath;
                string extensionDirectory = FindExtensionDirectory(executable);
                if (extensionDirectory == null) {
                    message = "The EdgeExtension folder was not found next to AriaDock.";
                    return false;
                }
                string extensionId = NativeHostManifest.ReadExtensionId(
                    Path.Combine(extensionDirectory, "manifest.json"));
                if (extensionId == null) {
                    message = "The Edge extension manifest could not be read.";
                    return false;
                }
                string manifestPath = AppPaths.NativeHostManifest;
                bool manifestCurrent = NativeHostManifest.IsCurrent(manifestPath, executable, extensionId);
                string registered = ReadRegisteredPath();
                bool registryCurrent = string.Equals(registered, manifestPath,
                    StringComparison.OrdinalIgnoreCase);
                if (!force && !registryCurrent && !string.IsNullOrEmpty(registered)) {
                    // Do not steal the browser hand-off from an installed build when this is
                    // a development copy running from another folder. Older installers wrote
                    // a relative path, which resolves against the manifest's own folder.
                    string owner = NativeHostManifest.ReadPath(registered);
                    try {
                        if (!string.IsNullOrEmpty(owner) && !Path.IsPathRooted(owner)) {
                            string directory = Path.GetDirectoryName(registered);
                            owner = Path.GetFullPath(Path.Combine(directory ?? string.Empty, owner));
                        }
                    } catch (Exception) {
                        owner = null;
                    }
                    if (!string.IsNullOrEmpty(owner) && File.Exists(owner) &&
                        !string.Equals(owner, executable, StringComparison.OrdinalIgnoreCase)) {
                        message = "Edge is registered to another AriaDock build (" + owner +
                            "). Use Repair edge integration to switch to this one.";
                        return false;
                    }
                }
                if (!force && manifestCurrent && registryCurrent) {
                    message = "Browser integration is ready (extension " + extensionId + ").";
                    return true;
                }
                Directory.CreateDirectory(AppPaths.Root);
                string json = NativeHostManifest.BuildJson(executable, extensionId);
                if (json == null) throw new InvalidOperationException("The browser host manifest could not be built.");
                File.WriteAllText(manifestPath, json, new UTF8Encoding(false));
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(AppPaths.NativeHostRegistryKey)) {
                    if (key == null) throw new InvalidOperationException("The Edge registry key could not be created.");
                    key.SetValue(null, manifestPath, RegistryValueKind.String);
                }
                RegisterMagnetProtocol(executable, force);
                message = "Browser integration registered for extension " + extensionId + ".";
                return true;
            } catch (Exception ex) {
                message = "Browser integration setup failed: " + ex.Message;
                return false;
            }
        }

        public static string ExtensionDirectory {
            get { return FindExtensionDirectory(Application.ExecutablePath); }
        }

        static void RegisterMagnetProtocol(string executable, bool force) {
            const string magnetKey = @"Software\Classes\magnet";
            string command = "\"" + executable + "\" \"%1\"";
            if (!force) {
                try {
                    using (RegistryKey existing = Registry.CurrentUser.OpenSubKey(magnetKey + @"\shell\open\command")) {
                        string current = existing == null ? null : Convert.ToString(existing.GetValue(null));
                        if (!string.IsNullOrWhiteSpace(current) &&
                            !string.Equals(current, command, StringComparison.OrdinalIgnoreCase)) {
                            string existingExe = ExtractCommandExecutable(current);
                            if (!string.IsNullOrEmpty(existingExe) && File.Exists(existingExe)) return;
                        }
                    }
                } catch (Exception) { }
            }
            using (RegistryKey root = Registry.CurrentUser.CreateSubKey(magnetKey)) {
                if (root == null) return;
                root.SetValue(null, "URL:Magnet Protocol", RegistryValueKind.String);
                root.SetValue("URL Protocol", string.Empty, RegistryValueKind.String);
                using (RegistryKey icon = root.CreateSubKey("DefaultIcon")) {
                    if (icon != null) icon.SetValue(null, "\"" + executable + "\",0", RegistryValueKind.String);
                }
                using (RegistryKey cmd = root.CreateSubKey(@"shell\open\command")) {
                    if (cmd != null) cmd.SetValue(null, command, RegistryValueKind.String);
                }
            }
        }

        static string ExtractCommandExecutable(string command) {
            if (string.IsNullOrWhiteSpace(command)) return null;
            string trimmed = command.Trim();
            if (trimmed.StartsWith("\"", StringComparison.Ordinal)) {
                int end = trimmed.IndexOf('"', 1);
                return end > 1 ? trimmed.Substring(1, end - 1) : null;
            }
            int space = trimmed.IndexOf(' ');
            return space > 0 ? trimmed.Substring(0, space) : trimmed;
        }

        static string ReadRegisteredPath() {
            try {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppPaths.NativeHostRegistryKey))
                    return key == null ? null : Convert.ToString(key.GetValue(null));
            } catch (Exception) {
                return null;
            }
        }

        static string FindExtensionDirectory(string executable) {
            string baseDirectory = Path.GetDirectoryName(executable);
            if (string.IsNullOrEmpty(baseDirectory)) return null;
            string[] candidates = {
                Path.Combine(baseDirectory, "EdgeExtension"),
                Path.GetFullPath(Path.Combine(baseDirectory, "..", "EdgeExtension")),
                Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "EdgeExtension"))
            };
            foreach (string candidate in candidates) {
                try {
                    if (File.Exists(Path.Combine(candidate, "manifest.json"))) return candidate;
                } catch (Exception) { }
            }
            return null;
        }
    }
}
