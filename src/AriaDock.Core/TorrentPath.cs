using System;
using System.IO;

namespace AriaDock.Core {
    /// <summary>
    /// Resolves torrent-relative paths without letting metadata escape the download folder
    /// (absolute paths, "..", reserved device names, reparse points).
    /// </summary>
    public static class TorrentPath {
        public static bool TryCombine(string directory, string relative, out string fullPath) {
            fullPath = null;
            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(relative)) return false;
            if (Path.IsPathRooted(relative)) return false;
            string[] parts = relative.Split('/', '\\');
            foreach (string part in parts) {
                if (part.Length == 0 || part == "." || part == "..") return false;
                if (part.TrimEnd(' ', '.') != part) return false;
                if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
                if (IsReservedName(part)) return false;
            }
            try {
                string root = Path.GetFullPath(directory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                string candidate = Path.GetFullPath(Path.Combine(root, relative));
                if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
                for (string current = candidate; current != null; current = Path.GetDirectoryName(current)) {
                    if ((File.Exists(current) || Directory.Exists(current)) &&
                        (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
                }
                fullPath = candidate;
                return true;
            } catch (Exception) {
                return false;
            }
        }

        public static string CombineOrNull(string directory, string relative) {
            string path;
            return TryCombine(directory, relative, out path) ? path : null;
        }

        static bool IsReservedName(string name) {
            string stem = name;
            int dot = stem.IndexOf('.');
            if (dot >= 0) stem = stem.Substring(0, dot);
            stem = stem.ToUpperInvariant();
            switch (stem) {
                case "CON":
                case "PRN":
                case "AUX":
                case "NUL":
                    return true;
            }
            return stem.Length == 4 &&
                (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                stem[3] >= '1' && stem[3] <= '9';
        }
    }
}
