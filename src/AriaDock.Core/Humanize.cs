using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AriaDock.Core {
    /// <summary>Formats byte counts and parses the size/rate syntax aria2 accepts.</summary>
    public static class Humanize {
        static readonly string[] Units = { "B", "KiB", "MiB", "GiB", "TiB", "PiB" };
        static readonly Regex SizePattern = new Regex(
            @"^(?<number>\d+(?:\.\d+)?)\s*(?<unit>[KMGT]?)(?:i?B)?(?:/s)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string FormatBytes(long bytes) {
            if (bytes < 0) return "—";
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            double value = bytes;
            int unit = 0;
            while (value >= 1024 && unit < Units.Length - 1) { value /= 1024; unit++; }
            string text = value >= 100 ? value.ToString("0", CultureInfo.InvariantCulture)
                : value.ToString("0.#", CultureInfo.InvariantCulture);
            return text + " " + Units[unit];
        }

        public static string FormatRate(long bytesPerSecond) {
            return FormatBytes(bytesPerSecond) + "/s";
        }

        /// <summary>
        /// Accepts "0", "unlimited", "512K", "1.5M", "20MB", "1MiB/s" and plain byte
        /// counts. "unlimited" and "0" both mean zero, matching aria2's convention.
        /// </summary>
        public static bool TryParseSize(string text, out long bytes) {
            bytes = 0;
            if (text == null) return false;
            string value = text.Trim();
            if (value.Length == 0) return false;
            if (value.Equals("unlimited", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("none", StringComparison.OrdinalIgnoreCase)) return true;
            Match match = SizePattern.Match(value);
            if (!match.Success) return false;
            double number;
            if (!double.TryParse(match.Groups["number"].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out number)) return false;
            double scale = 1;
            switch (match.Groups["unit"].Value.ToUpperInvariant()) {
                case "K": scale = 1024d; break;
                case "M": scale = 1024d * 1024; break;
                case "G": scale = 1024d * 1024 * 1024; break;
                case "T": scale = 1024d * 1024 * 1024 * 1024; break;
            }
            double total = number * scale;
            if (total > long.MaxValue || double.IsNaN(total)) return false;
            bytes = (long)Math.Round(total, MidpointRounding.AwayFromZero);
            return true;
        }
    }
}
