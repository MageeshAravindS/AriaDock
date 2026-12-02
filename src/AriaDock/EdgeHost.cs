using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using AriaDock.Core;

namespace AriaDock {
    /// <summary>
    /// Native messaging endpoint used by the Edge extension. Edge starts the app with a
    /// chrome-extension:// argument and exchanges one length-prefixed JSON message over
    /// stdin/stdout. The reply tells the extension whether to cancel or resume its download.
    /// </summary>
    static class EdgeHost {
        const int MaximumMessage = 65536;

        public static void Run() {
            var serializer = new JavaScriptSerializer();
            string result = "edge";
            try {
                using (var input = new BinaryReader(Console.OpenStandardInput())) {
                    int length = input.ReadInt32();
                    if (length < 1 || length > MaximumMessage) throw new InvalidDataException();
                    var request = serializer.Deserialize<Dictionary<string, string>>(
                        Encoding.UTF8.GetString(input.ReadBytes(length)));
                    if (request == null) throw new InvalidDataException();
                    string value;
                    if (!request.TryGetValue("url", out value)) throw new InvalidDataException();

                    DownloadSource source;
                    string error;
                    if (!DownloadSource.TryCreate(value, true, false, out source, out error) ||
                        (source.Kind != SourceKind.Http && source.Kind != SourceKind.Magnet))
                        throw new InvalidDataException();

                    using (var form = new DownloadManager(false)) {
                        form.EnterEdgeMode(source.Value);
                        long expected;
                        if (request.TryGetValue("size", out value) &&
                            long.TryParse(value, out expected) && expected > 0 && expected <= 1L << 40)
                            form.ExpectedBytes = expected;
                        if (request.TryGetValue("userAgent", out value) && IsPrintable(value, 512))
                            form.BrowserAgent = value.Trim();
                        Uri referrer;
                        if (request.TryGetValue("referrer", out value) && IsPrintable(value, 2048) &&
                            Uri.TryCreate(value, UriKind.Absolute, out referrer) &&
                            (referrer.Scheme == "http" || referrer.Scheme == "https"))
                            form.Referrer = referrer.AbsoluteUri;

                        Application.Run(form);
                        result = form.Result;
                    }
                }
            } catch (Exception) {
                result = "edge";
            }
            try {
                byte[] bytes = Encoding.UTF8.GetBytes(serializer.Serialize(new { result = result }));
                using (var output = new BinaryWriter(Console.OpenStandardOutput())) {
                    output.Write(bytes.Length);
                    output.Write(bytes);
                    output.Flush();
                }
            } catch (IOException) { }
        }

        static bool IsPrintable(string value, int maximum) {
            if (value == null || value.Length > maximum) return false;
            foreach (char c in value) if (c < ' ' || c > '\u007e') return false;
            return true;
        }
    }
}
