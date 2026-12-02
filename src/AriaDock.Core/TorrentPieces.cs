using System;
using System.IO;

namespace AriaDock.Core {
    /// <summary>
    /// Reads aria2's BitTorrent control file and turns its completed-piece bitfield into
    /// per-file percentages. The layout starts with version bytes, a length, the piece
    /// length and a bitfield; see aria2's BitfieldMan / ControlFile format.
    /// </summary>
    public static class TorrentPieces {
        public static int[] Compute(long[] starts, long[] lengths, int pieceLength, byte[] bitfield) {
            if (starts == null || lengths == null || starts.Length != lengths.Length) return null;
            if (pieceLength <= 0) return null;
            var result = new int[starts.Length];
            for (int i = 0; i < starts.Length; i++) {
                long start = starts[i];
                long length = lengths[i];
                if (length <= 0) { result[i] = 100; continue; }
                long end = start + length;
                if (end < start) return null;
                long done = 0;
                long first = start / pieceLength;
                long last = (end - 1) / pieceLength;
                for (long piece = first; piece <= last; piece++) {
                    long index = piece / 8;
                    if (bitfield == null || index >= bitfield.Length) continue;
                    if ((bitfield[index] & (128 >> (int)(piece % 8))) == 0) continue;
                    long from = Math.Max(start, piece * pieceLength);
                    long to = Math.Min(end, (piece + 1) * pieceLength);
                    if (to > from) done += to - from;
                }
                result[i] = (int)Math.Min(100, 100.0 * done / length);
            }
            return result;
        }

        /// <summary>Returns per-file percentages, or null when the control file is absent or unreadable.</summary>
        public static int[] ReadProgress(string controlFile, long[] starts, long[] lengths) {
            if (string.IsNullOrEmpty(controlFile) || starts == null || lengths == null) return null;
            try {
                if (!File.Exists(controlFile)) return null;
                using (var stream = new FileStream(controlFile, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new BinaryReader(stream)) {
                    if (reader.ReadByte() != 0 || reader.ReadByte() != 1) return null;
                    stream.Position = 6;
                    if (NetworkInt(reader) != 20) return null;
                    stream.Position += 20;
                    int pieceLength = NetworkInt(reader);
                    stream.Position += 16;
                    int count = NetworkInt(reader);
                    if (pieceLength <= 0 || count < 0) return null;
                    if (count > stream.Length - stream.Position || count > 16 * 1024 * 1024) return null;
                    return Compute(starts, lengths, pieceLength, reader.ReadBytes(count));
                }
            } catch (IOException) {
                return null;
            } catch (UnauthorizedAccessException) {
                return null;
            }
        }

        static int NetworkInt(BinaryReader reader) {
            byte[] bytes = reader.ReadBytes(4);
            if (bytes.Length < 4) throw new EndOfStreamException();
            return (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3];
        }
    }
}
