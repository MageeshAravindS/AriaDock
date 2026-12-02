using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AriaDock.Core {
    public sealed class OptionField {
        public OptionField(string group, string key, string label, string defaultValue, params string[] presets) {
            Group = group;
            Key = key;
            Label = label;
            DefaultValue = defaultValue;
            Presets = presets ?? new string[0];
        }

        public string Group { get; private set; }
        public string Key { get; private set; }
        public string Label { get; private set; }
        public string DefaultValue { get; private set; }
        public string[] Presets { get; private set; }

        public bool IsSecret {
            get { return Key.EndsWith("-passwd", StringComparison.Ordinal); }
        }

        /// <summary>True when only the listed presets are valid, so the editor shows a closed list.</summary>
        public bool FixedChoices {
            get {
                return Key == "file-allocation" ||
                    Presets.Length == 2 && Presets[0] == "false" && Presets[1] == "true";
            }
        }

        public string PresetText {
            get { return string.Join(" ", Presets); }
        }
    }

    /// <summary>The aria2 options the app exposes, plus validation and .conf serialization.</summary>
    public static class OptionCatalog {
        static readonly Regex SafeKey = new Regex("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.Compiled);
        static readonly Regex SafeValue = new Regex(@"^[^\r\n\0]*$", RegexOptions.Compiled);
        static readonly Regex PortRange = new Regex(@"^\d+(?:-\d+)?(?:,\d+(?:-\d+)?)*$", RegexOptions.Compiled);

        public static readonly OptionField[] Fields = {
            new OptionField("Downloads", "out", "Output filename (optional)", ""),
            new OptionField("Downloads", "split", "Connections per file", "5", "1", "2", "4", "5", "8", "16"),
            new OptionField("Downloads", "max-connection-per-server", "Connections per server", "1", "1", "2", "4", "8", "16"),
            new OptionField("Downloads", "min-split-size", "Minimum split size", "20M", "1M", "5M", "10M", "20M", "64M"),
            new OptionField("Downloads", "max-concurrent-downloads", "Parallel jobs in a URL list", "5", "1", "2", "3", "5", "8"),
            new OptionField("Downloads", "file-allocation", "Disk allocation method", "none", "none", "prealloc", "trunc", "falloc"),
            new OptionField("Downloads", "continue", "Resume partial files", "false", "false", "true"),
            new OptionField("Downloads", "check-integrity", "Verify available hashes", "false", "false", "true"),
            new OptionField("Downloads", "force-sequential", "Fetch URL arguments in order", "false", "false", "true"),
            new OptionField("Downloads", "max-tries", "Retries per download", "5", "1", "2", "3", "5", "10"),
            new OptionField("Downloads", "retry-wait", "Seconds between retries", "0", "0", "5", "10", "30"),
            new OptionField("Downloads", "timeout", "Socket timeout (seconds)", "60", "30", "60", "120"),
            new OptionField("Downloads", "connect-timeout", "Connect timeout (seconds)", "60", "10", "30", "60"),
            new OptionField("Downloads", "remote-time", "Use the server's file time", "false", "false", "true"),
            new OptionField("Downloads", "auto-file-renaming", "Rename when the file exists", "true", "true", "false"),
            new OptionField("Downloads", "allow-overwrite", "Overwrite existing files", "false", "false", "true"),
            new OptionField("Downloads", "log", "Log file path (optional)", ""),

            new OptionField("Limits", "max-overall-download-limit", "Total download limit (0 = unlimited)", "0", "0", "128K", "512K", "1M", "5M", "10M"),
            new OptionField("Limits", "max-overall-upload-limit", "Total upload limit (0 = unlimited)", "0", "0", "64K", "128K", "256K", "1M", "5M"),

            new OptionField("Torrents", "max-upload-limit", "Upload per torrent (0 = unlimited)", "0", "0", "64K", "256K", "1M"),
            new OptionField("Torrents", "listen-port", "Incoming TCP ports", "6881-6999", "6881-6999", "6881", "51413"),
            new OptionField("Torrents", "dht-listen-port", "Peer discovery UDP ports", "6881-6999", "6881-6999", "6881", "51413"),
            new OptionField("Torrents", "enable-dht", "IPv4 peer discovery (DHT)", "true", "false", "true"),
            new OptionField("Torrents", "enable-dht6", "IPv6 peer discovery (DHT)", "false", "false", "true"),
            new OptionField("Torrents", "dht-listen-addr6", "IPv6 bind address (optional)", ""),

            new OptionField("Authentication", "http-user", "HTTP username", ""),
            new OptionField("Authentication", "http-passwd", "HTTP password", ""),
            new OptionField("Authentication", "ftp-user", "FTP username", ""),
            new OptionField("Authentication", "ftp-passwd", "FTP password", ""),
            new OptionField("Authentication", "load-cookies", "Cookie file path (optional)", "")
        };

        public static OptionField Find(string key) {
            foreach (OptionField field in Fields) if (field.Key == key) return field;
            return null;
        }

        /// <summary>Returns a user-facing error, or null when the value is acceptable.</summary>
        public static string Validate(string key, string value) {
            if (value == null) value = string.Empty;
            if (value.Length > 2048) return "That value is too long.";
            if (!SafeValue.IsMatch(value)) return "Enter a single line.";
            string text = value.Trim();
            int number;
            switch (key) {
                case "split":
                case "max-concurrent-downloads":
                case "max-connection-per-server":
                    if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) || number < 1)
                        return "Enter a positive whole number.";
                    if (key == "max-connection-per-server" && number > 16) return "Choose 1 to 16 connections.";
                    if (number > 64) return "Choose 64 or fewer.";
                    return null;
                case "max-tries":
                    if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) || number < 1 || number > 100)
                        return "Enter 1 to 100 retries.";
                    return null;
                case "retry-wait":
                    if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) || number < 0 || number > 600)
                        return "Enter 0 to 600 seconds.";
                    return null;
                case "timeout":
                case "connect-timeout":
                    if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) || number < 1 || number > 86400)
                        return "Enter 1 to 86400 seconds.";
                    return null;
                case "listen-port":
                case "dht-listen-port":
                    return ValidatePorts(text);
                case "min-split-size":
                    long split;
                    if (!Humanize.TryParseSize(text, out split)) return "Enter a size, for example 20M.";
                    if (split < 1024 * 1024 || split > 1024L * 1024 * 1024) return "Choose a size from 1M to 1024M.";
                    return null;
                case "max-overall-download-limit":
                case "max-overall-upload-limit":
                case "max-upload-limit":
                    long limit;
                    if (!Humanize.TryParseSize(text, out limit)) return "Enter bytes or use K or M, for example 512K.";
                    return null;
                case "enable-dht":
                case "enable-dht6":
                case "continue":
                case "check-integrity":
                case "force-sequential":
                case "remote-time":
                case "auto-file-renaming":
                case "allow-overwrite":
                    if (text != "true" && text != "false") return "Choose true or false.";
                    return null;
                case "file-allocation":
                    if (text != "none" && text != "prealloc" && text != "trunc" && text != "falloc")
                        return "Choose none, prealloc, trunc or falloc.";
                    return null;
            }
            return null;
        }

        static string ValidatePorts(string text) {
            if (!PortRange.IsMatch(text)) return "Enter ports or ranges, such as 6881-6999.";
            foreach (string part in text.Split(',')) {
                string[] ends = part.Split('-');
                int previous = 1024;
                foreach (string end in ends) {
                    int number;
                    if (!int.TryParse(end, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) ||
                        number < previous || number > 65535)
                        return "Use ascending port ranges between 1024 and 65535.";
                    previous = number;
                }
            }
            return null;
        }

        /// <summary>
        /// Serializes a .conf file. Invalid or unsafe entries are skipped rather than written,
        /// so a hand-edited settings file can never inject extra aria2 options.
        /// </summary>
        public static string BuildConfiguration(IDictionary<string, string> settings, string outputName) {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            values["file-allocation"] = "none";
            values["continue"] = "false";
            if (settings != null) {
                foreach (KeyValuePair<string, string> pair in settings) {
                    if (string.IsNullOrEmpty(pair.Value)) continue;
                    if (!SafeKey.IsMatch(pair.Key)) continue;
                    if (!SafeValue.IsMatch(pair.Value)) continue;
                    if (Find(pair.Key) == null) continue;
                    if (Validate(pair.Key, pair.Value) != null) continue;
                    values[pair.Key] = pair.Value;
                }
            }
            if (!string.IsNullOrEmpty(outputName) && SafeValue.IsMatch(outputName)) values["out"] = outputName;
            var text = new StringBuilder();
            foreach (KeyValuePair<string, string> pair in values)
                text.Append(pair.Key).Append('=').Append(pair.Value).Append('\n');
            return text.ToString();
        }

        /// <summary>Replaces one option in an already serialized configuration.</summary>
        public static string WithOption(string configuration, string key, string value) {
            if (!SafeKey.IsMatch(key) || value == null || !SafeValue.IsMatch(value)) return configuration;
            var text = new StringBuilder();
            if (!string.IsNullOrEmpty(configuration)) {
                foreach (string line in configuration.Split('\n')) {
                    if (line.Length == 0) continue;
                    if (line.StartsWith(key + "=", StringComparison.Ordinal)) continue;
                    text.Append(line.TrimEnd('\r')).Append('\n');
                }
            }
            text.Append(key).Append('=').Append(value).Append('\n');
            return text.ToString();
        }
    }
}
