using System.Text;

namespace AriaDock.Core {
    /// <summary>
    /// Quotes a value for a Windows command line using the rules aria2 (and CRT argument
    /// parsing) expects: backslashes are only special in front of a quote, and quotes are
    /// escaped with a backslash. Always quoted so empty values survive the round trip.
    /// </summary>
    public static class CommandLine {
        public static string Quote(string value) {
            if (value == null) value = string.Empty;
            var text = new StringBuilder(value.Length + 2);
            text.Append('"');
            int backslashes = 0;
            foreach (char c in value) {
                if (c == '\\') { backslashes++; continue; }
                if (c == '"') {
                    text.Append('\\', backslashes * 2 + 1);
                    text.Append('"');
                    backslashes = 0;
                    continue;
                }
                if (backslashes > 0) { text.Append('\\', backslashes); backslashes = 0; }
                text.Append(c);
            }
            if (backslashes > 0) text.Append('\\', backslashes * 2);
            text.Append('"');
            return text.ToString();
        }
    }
}
