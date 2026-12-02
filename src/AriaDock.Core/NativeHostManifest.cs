using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace AriaDock.Core {
    /// <summary>
    /// Builds the Edge/Chrome native messaging host manifest. The extension ID is derived
    /// from the public key embedded in the extension manifest, so bundled and developer
    /// builds stay in sync instead of relying on a hard-coded, easily stale ID.
    /// </summary>
    public static class NativeHostManifest {
        public const string HostName = "local.aria2.manager";

        /// <summary>Chrome's rule: first 16 bytes of SHA-256 over the DER public key, a-p per nibble.</summary>
        public static string ExtensionIdFromKey(string base64Key) {
            if (string.IsNullOrWhiteSpace(base64Key)) return null;
            try {
                byte[] der = Convert.FromBase64String(base64Key.Trim());
                using (SHA256 sha = SHA256.Create()) {
                    byte[] hash = sha.ComputeHash(der);
                    var id = new StringBuilder(32);
                    for (int i = 0; i < 16; i++) {
                        id.Append((char)('a' + (hash[i] >> 4)));
                        id.Append((char)('a' + (hash[i] & 0x0f)));
                    }
                    return id.ToString();
                }
            } catch (Exception) {
                return null;
            }
        }

        public static string BuildJson(string executablePath, string extensionId) {
            if (string.IsNullOrEmpty(executablePath) || string.IsNullOrEmpty(extensionId)) return null;
            var manifest = new Dictionary<string, object> {
                { "name", HostName },
                { "description", "AriaDock download manager" },
                { "path", executablePath },
                { "type", "stdio" },
                { "allowed_origins", new[] { "chrome-extension://" + extensionId + "/" } }
            };
            return new JavaScriptSerializer().Serialize(manifest);
        }

        /// <summary>Reads the "key" field from an unpacked extension manifest.</summary>
        public static string ReadExtensionId(string extensionManifestPath) {
            try {
                var serializer = new JavaScriptSerializer();
                var manifest = serializer.Deserialize<Dictionary<string, object>>(
                    File.ReadAllText(extensionManifestPath));
                object key;
                return manifest != null && manifest.TryGetValue("key", out key)
                    ? ExtensionIdFromKey(Convert.ToString(key))
                    : null;
            } catch (Exception) {
                return null;
            }
        }

        /// <summary>True when the manifest on disk already points at this executable and allowed origin.</summary>
        public static bool IsCurrent(string manifestPath, string executablePath, string extensionId) {
            try {
                string path = ReadPath(manifestPath);
                if (!string.Equals(path, executablePath, StringComparison.OrdinalIgnoreCase)) return false;
                var serializer = new JavaScriptSerializer();
                var manifest = serializer.Deserialize<Dictionary<string, object>>(
                    File.ReadAllText(manifestPath));
                if (manifest == null) return false;
                object value;
                if (!manifest.TryGetValue("name", out value) || Convert.ToString(value) != HostName) return false;
                if (!manifest.TryGetValue("allowed_origins", out value)) return false;
                var origins = value as System.Collections.IEnumerable;
                if (origins == null) return false;
                foreach (object origin in origins) {
                    if (string.Equals(Convert.ToString(origin), "chrome-extension://" + extensionId + "/",
                        StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            } catch (Exception) {
                return false;
            }
        }

        /// <summary>Reads the absolute executable path from an existing host manifest.</summary>
        public static string ReadPath(string manifestPath) {
            try {
                var serializer = new JavaScriptSerializer();
                var manifest = serializer.Deserialize<Dictionary<string, object>>(
                    File.ReadAllText(manifestPath));
                object value;
                return manifest != null && manifest.TryGetValue("path", out value)
                    ? Convert.ToString(value)
                    : null;
            } catch (Exception) {
                return null;
            }
        }
    }
}
