using System.Text.RegularExpressions;

namespace AriaDock.Core {
    /// <summary>
    /// One row of aria2's "Download Results" table, for example:
    /// e92676|OK  |   3.0MiB/s|100|C:/Users/me/Downloads/file.zip
    /// The error form puts the failed URI in the path column: "ERR|0B/s|-|https://…".
    /// </summary>
    public sealed class DownloadReceipt {
        static readonly Regex GidPattern = new Regex("^[0-9a-fA-F]{6,16}$", RegexOptions.Compiled);
        static readonly Regex StatusPattern = new Regex(@"^(OK|ERR|INPR|RM|REMOVED)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public string Gid { get; private set; }
        public string Status { get; private set; }
        public string Path { get; private set; }

        public bool Succeeded {
            get { return Status == "OK"; }
        }

        public static bool TryParse(string line, out DownloadReceipt receipt) {
            receipt = null;
            if (string.IsNullOrEmpty(line) || line.IndexOf('|') < 0) return false;
            string[] parts = line.Split('|');
            if (parts.Length < 5) return false;
            string gid = parts[0].Trim();
            if (!GidPattern.IsMatch(gid)) return false;
            string status = parts[1].Trim();
            if (!StatusPattern.IsMatch(status)) return false;
            string path = parts[parts.Length - 1].Trim();
            if (path.Length == 0 || path == "-") path = null;
            receipt = new DownloadReceipt {
                Gid = gid,
                Status = status.ToUpperInvariant(),
                Path = path
            };
            return true;
        }
    }
}
