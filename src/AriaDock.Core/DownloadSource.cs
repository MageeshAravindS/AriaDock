using System;
using System.IO;
using System.Text;

namespace AriaDock.Core {
    public enum SourceKind {
        Invalid = 0,
        Http,
        Ftp,
        Magnet,
        TorrentFile,
        Metalink,
        UrlList
    }

    /// <summary>
    /// Classifies and normalizes everything the queue accepts: web links, magnet links and
    /// local .torrent/.metalink/.txt files. Validation happens once, before anything touches
    /// aria2, so the rest of the app can trust Source.Value.
    /// </summary>
    public sealed class DownloadSource {
        DownloadSource(SourceKind kind, string value, string displayName, string duplicateKey) {
            Kind = kind;
            Value = value;
            DisplayName = displayName;
            DuplicateKey = duplicateKey;
        }

        public SourceKind Kind { get; private set; }
        public string Value { get; private set; }
        public string DisplayName { get; private set; }
        public string DuplicateKey { get; private set; }

        public bool IsTorrent {
            get { return Kind == SourceKind.Magnet || Kind == SourceKind.TorrentFile; }
        }

        public bool IsList {
            get { return Kind == SourceKind.UrlList; }
        }

        public static bool TryCreate(string input, bool allowMagnet, bool allowLocalFiles,
            out DownloadSource source, out string error) {
            source = null;
            error = null;
            if (input == null) { error = "Enter a download link or choose a file."; return false; }
            string text = input.Trim();
            if (text.Length == 0) { error = "Enter a download link or choose a file."; return false; }
            if (text.Length > 8192) { error = "That address is too long."; return false; }
            foreach (char c in text) {
                if (c < ' ' || c == '\u007f') { error = "The address contains control characters."; return false; }
            }

            if (allowLocalFiles && File.Exists(text)) return TryCreateFile(text, out source, out error);
            if (allowMagnet && text.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase))
                return TryCreateMagnet(text, out source, out error);

            Uri uri;
            if (!Uri.TryCreate(text, UriKind.Absolute, out uri)) {
                error = "Enter a full http, https or ftp address, a magnet link, or a torrent file.";
                return false;
            }
            string scheme = uri.Scheme.ToLowerInvariant();
            if (scheme != "http" && scheme != "https" && scheme != "ftp") {
                error = allowMagnet
                    ? "Only http, https, ftp and magnet links are supported."
                    : "Only http, https and ftp links are supported here.";
                return false;
            }
            if (string.IsNullOrEmpty(uri.Host)) { error = "That address has no host name."; return false; }

            Uri normalized;
            try {
                var builder = new UriBuilder(uri) { Fragment = string.Empty };
                normalized = builder.Uri;
            } catch (Exception) {
                error = "That address is not valid.";
                return false;
            }
            SourceKind kind = scheme == "ftp" ? SourceKind.Ftp : SourceKind.Http;
            source = new DownloadSource(kind, normalized.AbsoluteUri, NameFromUri(normalized), normalized.AbsoluteUri);
            return true;
        }

        /// <summary>True when two queue entries point at the same resource.</summary>
        public static bool SameSource(string left, string right) {
            DownloadSource a, b;
            string error;
            if (TryCreate(left, true, true, out a, out error) && TryCreate(right, true, true, out b, out error))
                return string.Equals(a.DuplicateKey, b.DuplicateKey, StringComparison.Ordinal);
            return string.Equals((left ?? string.Empty).Trim(), (right ?? string.Empty).Trim(),
                StringComparison.OrdinalIgnoreCase);
        }

        static bool TryCreateFile(string path, out DownloadSource source, out string error) {
            source = null;
            error = null;
            SourceKind kind;
            switch (Path.GetExtension(path).ToLowerInvariant()) {
                case ".torrent": kind = SourceKind.TorrentFile; break;
                case ".meta4":
                case ".metalink": kind = SourceKind.Metalink; break;
                case ".txt":
                case ".list": kind = SourceKind.UrlList; break;
                default:
                    error = "Choose a .torrent, .metalink or .txt URL list file.";
                    return false;
            }
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception) { error = "That file path is not valid."; return false; }
            string name = Path.GetFileName(full);
            source = new DownloadSource(kind, full, name, "file:" + full.ToLowerInvariant());
            return true;
        }

        static bool TryCreateMagnet(string value, out DownloadSource source, out string error) {
            source = null;
            error = null;
            string infoHash = null;
            string displayName = null;
            string query = value.Substring("magnet:?".Length);
            foreach (string part in query.Split('&')) {
                if (part.Length == 0) continue;
                int separator = part.IndexOf('=');
                if (separator <= 0) continue;
                string key = Decode(part.Substring(0, separator));
                string item = Decode(part.Substring(separator + 1));
                if (key == "xt" && infoHash == null) infoHash = item;
                else if (key == "dn" && displayName == null) displayName = item;
            }
            if (string.IsNullOrEmpty(infoHash)) {
                error = "The magnet link has no xt info hash.";
                return false;
            }
            bool v2 = infoHash.StartsWith("urn:btmh:", StringComparison.OrdinalIgnoreCase);
            bool v1 = infoHash.StartsWith("urn:btih:", StringComparison.OrdinalIgnoreCase);
            if (!v1 && !v2) {
                error = "That magnet link is not a BitTorrent info hash.";
                return false;
            }
            string hash = infoHash.Substring(infoHash.LastIndexOf(':') + 1).Trim();
            if (hash.Length == 0 || (v1 && !IsV1Hash(hash)) || (v2 && hash.Length < 32)) {
                error = "The magnet link has an invalid info hash.";
                return false;
            }
            if (string.IsNullOrEmpty(displayName)) displayName = "magnet " + hash.Substring(0, 8);
            if (displayName.Length > 120) displayName = displayName.Substring(0, 120);
            source = new DownloadSource(SourceKind.Magnet, value, displayName,
                "magnet:" + hash.ToLowerInvariant());
            return true;
        }

        static bool IsV1Hash(string hash) {
            if (hash.Length != 40 && hash.Length != 32 && hash.Length != 64) return false;
            foreach (char c in hash) {
                bool base32 = c >= 'A' && c <= 'Z' || c >= '2' && c <= '7';
                bool hex = c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F';
                if (!base32 && !hex) return false;
            }
            return true;
        }

        static string Decode(string value) {
            try { return Uri.UnescapeDataString(value); }
            catch (Exception) { return value; }
        }

        static string NameFromUri(Uri uri) {
            string path;
            try { path = Uri.UnescapeDataString(uri.AbsolutePath); }
            catch (Exception) { path = uri.AbsolutePath; }
            int slash = path.LastIndexOf('/');
            if (slash >= 0) path = path.Substring(slash + 1);
            path = path.Trim();
            if (path.Length == 0) path = uri.Host;
            if (path.Length > 120) path = path.Substring(0, 120);
            var clean = new StringBuilder(path);
            foreach (char invalid in Path.GetInvalidFileNameChars()) clean.Replace(invalid, '_');
            return clean.ToString();
        }
    }
}
