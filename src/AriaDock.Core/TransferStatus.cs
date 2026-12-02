using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AriaDock.Core {
    /// <summary>
    /// One parsed console-readout line from aria2, for example:
    /// [#2089b0 400.0KiB/33.2MiB(1%) CN:1 DL:115.7KiB ETA:4m51s]
    /// </summary>
    public sealed class TransferStatus {
        static readonly Regex Bracket = new Regex(
            @"\[#(?<gid>[0-9a-fA-F]{6,16})\s+(?<body>[^\]]*)\]",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex Piece = new Regex(
            @"(?<done>[\d.]+\s*[KMGTP]?i?B?)\s*/\s*(?<total>[\d.]+\s*[KMGTP]?i?B?)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex PercentPattern = new Regex(@"\((?<percent>\d{1,3})%\)", RegexOptions.Compiled);
        static readonly Regex SeedingPattern = new Regex(@"\bSEED(?:\((?<ratio>[\d.]+)\))?", RegexOptions.Compiled);
        static readonly Regex DownloadRate = new Regex(@"\bDL:(?<value>[^\s\]]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex UploadRate = new Regex(@"\bUL:(?<value>[^\s\]]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex ConnectionsPattern = new Regex(@"\bCN:(?<value>\d+)", RegexOptions.Compiled);
        static readonly Regex SeedersPattern = new Regex(@"\bSD:(?<value>\d+)", RegexOptions.Compiled);
        static readonly Regex EtaPattern = new Regex(@"\bETA:(?<value>[^\s\]]+)", RegexOptions.Compiled);
        static readonly Regex ErrorCodePattern = new Regex(@"errorCode=(?<code>[^\s,)]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public string Gid { get; private set; }
        public string State { get; private set; }
        public string Eta { get; private set; }
        public int Percent { get; private set; }
        public bool HasPercent { get; private set; }
        public long DoneBytes { get; private set; }
        public long TotalBytes { get; private set; }
        public long DownloadSpeed { get; private set; }
        public long UploadSpeed { get; private set; }
        public int Connections { get; private set; }
        public int Seeders { get; private set; }
        public bool HasSeeders { get; private set; }
        public bool Seeding { get; private set; }
        public bool HasError { get; private set; }
        public string ErrorCode { get; private set; }

        public static TransferStatus Parse(string line) {
            if (string.IsNullOrEmpty(line)) return null;
            Match bracket = Bracket.Match(line);
            string body = bracket.Success ? bracket.Groups["body"].Value : line;
            TransferStatus status = new TransferStatus {
                Gid = bracket.Success ? bracket.Groups["gid"].Value : null,
                State = bracket.Success ? "DL" : null
            };

            Match seeding = SeedingPattern.Match(body);
            if (seeding.Success) {
                status.Seeding = true;
                status.Percent = 100;
                status.HasPercent = true;
                status.State = "SEED";
            }
            Match percent = PercentPattern.Match(body);
            if (percent.Success) {
                int value;
                if (int.TryParse(percent.Groups["percent"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) {
                    status.Percent = Math.Max(0, Math.Min(100, value));
                    status.HasPercent = true;
                    if (!status.Seeding) status.State = "DL";
                }
            }
            Match progress = Piece.Match(body);
            if (progress.Success) {
                long done, total;
                if (TryParseAmount(progress.Groups["done"].Value, out done)) status.DoneBytes = done;
                if (TryParseAmount(progress.Groups["total"].Value, out total)) status.TotalBytes = total;
            }
            status.DownloadSpeed = Amount(DownloadRate, body);
            status.UploadSpeed = Amount(UploadRate, body);
            int count;
            status.Connections = TryCount(ConnectionsPattern, body, out count) ? count : 0;
            status.HasSeeders = TryCount(SeedersPattern, body, out count);
            status.Seeders = count;
            Match eta = EtaPattern.Match(body);
            if (eta.Success) status.Eta = eta.Groups["value"].Value;
            Match error = ErrorCodePattern.Match(line);
            if (error.Success) { status.HasError = true; status.ErrorCode = error.Groups["code"].Value; }
            if (status.State == null && status.HasError) status.State = "ERR";
            return bracket.Success || status.HasError || status.HasPercent ? status : null;
        }

        /// <summary>Compact one-line summary for the Transfer column.</summary>
        public string Summary() {
            var text = new StringBuilder();
            if (Seeding) text.Append("Seeding  ↑ ").Append(Humanize.FormatRate(UploadSpeed));
            else text.Append("↓ ").Append(Humanize.FormatRate(DownloadSpeed));
            if (!Seeding && UploadSpeed > 0) text.Append("   ↑ ").Append(Humanize.FormatRate(UploadSpeed));
            if (Connections > 0) text.Append("   Connections ").Append(Connections);
            if (HasSeeders) text.Append("   Seeders ").Append(Seeders);
            if (!string.IsNullOrEmpty(Eta)) text.Append("   ETA ").Append(Eta);
            return text.ToString();
        }

        /// <summary>Short arithmetic mean speed for the status bar.</summary>
        public long PrimarySpeed {
            get { return Seeding ? UploadSpeed : DownloadSpeed; }
        }

        static bool TryCount(Regex pattern, string body, out int count) {
            count = 0;
            Match match = pattern.Match(body);
            return match.Success && int.TryParse(match.Groups["value"].Value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out count);
        }

        static long Amount(Regex pattern, string body) {
            Match match = pattern.Match(body);
            long value;
            return match.Success && TryParseAmount(match.Groups["value"].Value, out value) ? value : 0;
        }

        static bool TryParseAmount(string text, out long bytes) {
            bytes = 0;
            if (string.IsNullOrEmpty(text)) return false;
            string value = text.Trim();
            // aria2 prints rates like "115.7KiB" and sizes like "400.0KiB"; both parse as sizes.
            return Humanize.TryParseSize(value, out bytes);
        }
    }
}
