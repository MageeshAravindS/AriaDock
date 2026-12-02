using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using AriaDock.Core;

namespace AriaDock.Tests {
    static class CoreTests {
        const string ExtensionKey =
            "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEArYnDC8odscl/7SbkD0O4fhcHQsNY2l5/0C1ATdV+HISRbKkysLeWPoiZyWv3LqmzBEkYEE4y4b9rIlxs9dEWh1l4jUwNvUX9m4sASLVYR4O9Ef7XGe5f8Vjl8bZ569mlIuqQMbZPJkqBn1YGhH2ST88NFWI7ljlPXiY0bvGSLAy/NK/AudM5pRxDNFyfTwUB00x6AwvHLfuDB8Q6acBOfhPaFwKKUcXBnQh4I9feDWEgGvc+fCA7wX3QfHVXRUM44sG2+Bp7ZFrmIaBjAShaJq3Xzbm0+bA8tRHRUyQf4bw4zWKqbXrbD7Jn8cEYnywSKqp91SAKw60wVpNEJxZ1mQIDAQAB";

        public static void Register(List<KeyValuePair<string, Action>> tests) {
            Action<string, Action> add = (name, action) =>
                tests.Add(new KeyValuePair<string, Action>(name, action));

            add("command line: quotes and escapes", () => {
                Check.Equal("\"plain.exe\"", CommandLine.Quote("plain.exe"));
                Check.Equal("\"\"", CommandLine.Quote(""));
                Check.Equal("\"\"", CommandLine.Quote(null));
                Check.Equal("\"C:\\Program Files\\AriaDock\\\\\"", CommandLine.Quote("C:\\Program Files\\AriaDock\\"));
                Check.Equal("\"a\\\"b\"", CommandLine.Quote("a\"b"));
                Check.Equal("\"\\\\server\\share\"", CommandLine.Quote("\\\\server\\share"));
            });

            add("humanize: byte sizes", () => {
                Check.Equal("0 B", Humanize.FormatBytes(0));
                Check.Equal("512 B", Humanize.FormatBytes(512));
                Check.Equal("1 KiB", Humanize.FormatBytes(1024));
                Check.Equal("1.5 KiB", Humanize.FormatBytes(1536));
                Check.Equal("1 MiB", Humanize.FormatBytes(1024 * 1024));
                Check.Equal("33.2 MiB", Humanize.FormatBytes(34812723));
                Check.Equal("1 MiB/s", Humanize.FormatRate(1024 * 1024));
                Check.Equal("—", Humanize.FormatBytes(-1));
            });

            add("humanize: size parsing", () => {
                long value;
                Check.True(Humanize.TryParseSize("512K", out value), "512K parses");
                Check.Equal(512L * 1024, value);
                Check.True(Humanize.TryParseSize("1.5M", out value), "1.5M parses");
                Check.Equal(1572864L, value);
                Check.True(Humanize.TryParseSize("20M", out value), "20M parses");
                Check.Equal(20L * 1024 * 1024, value);
                Check.True(Humanize.TryParseSize("1MiB/s", out value), "rate syntax parses");
                Check.Equal(1024L * 1024, value);
                Check.True(Humanize.TryParseSize("0", out value), "zero parses");
                Check.Equal(0L, value);
                Check.True(Humanize.TryParseSize("unlimited", out value), "unlimited parses");
                Check.Equal(0L, value);
                Check.False(Humanize.TryParseSize("fast", out value), "text is rejected");
                Check.False(Humanize.TryParseSize("-5", out value), "negative is rejected");
                Check.False(Humanize.TryParseSize("", out value), "empty is rejected");
            });

            add("source: http links normalize", () => {
                DownloadSource source;
                string error;
                Check.True(DownloadSource.TryCreate(" https://Example.COM/files/report.zip#part ",
                    true, true, out source, out error), error);
                Check.Equal(SourceKind.Http, source.Kind);
                Check.Equal("https://example.com/files/report.zip", source.Value);
                Check.Equal("report.zip", source.DisplayName);
                Check.False(source.IsTorrent, "http is not a torrent");
                Check.False(source.IsList, "http is not a list");
                Check.True(DownloadSource.TryCreate("https://example.com/download?id=42",
                    true, true, out source, out error), error);
                Check.Contains(source.Value, "?id=42", "query is preserved");
                Check.True(DownloadSource.TryCreate("ftp://ftp.example.com/pub/file.iso",
                    true, true, out source, out error), error);
                Check.Equal(SourceKind.Ftp, source.Kind);
            });

            add("source: invalid links are rejected", () => {
                DownloadSource source;
                string error;
                Check.False(DownloadSource.TryCreate("", true, true, out source, out error), "empty");
                Check.NotNull(error, "empty has a message");
                Check.False(DownloadSource.TryCreate("example.com/file.zip", true, true, out source, out error), "no scheme");
                Check.False(DownloadSource.TryCreate("javascript:alert(1)", true, true, out source, out error), "script url");
                Check.False(DownloadSource.TryCreate("file:///C:/Windows/notepad.exe", true, true, out source, out error), "file url");
                Check.False(DownloadSource.TryCreate("http://", true, true, out source, out error), "no host");
                Check.False(DownloadSource.TryCreate("https://example.com/a\nb", true, true, out source, out error), "control char");
                Check.False(DownloadSource.TryCreate("https://example.com/" + new string('a', 9000),
                    true, true, out source, out error), "too long");
            });

            add("source: local files classify by extension", () => {
                string directory = TempDirectory();
                try {
                    string torrent = Path.Combine(directory, "sample.torrent");
                    File.WriteAllBytes(torrent, new byte[] { 1, 2, 3 });
                    string list = Path.Combine(directory, "urls.txt");
                    File.WriteAllText(list, "https://example.com/");
                    string other = Path.Combine(directory, "sample.exe");
                    File.WriteAllBytes(other, new byte[] { 1 });

                    DownloadSource source;
                    string error;
                    Check.True(DownloadSource.TryCreate(torrent, true, true, out source, out error), error);
                    Check.Equal(SourceKind.TorrentFile, source.Kind);
                    Check.True(source.IsTorrent, "torrent file is a torrent");
                    Check.Equal(Path.GetFullPath(torrent), source.Value);
                    Check.True(source.DuplicateKey.StartsWith("file:", StringComparison.Ordinal), "files use a file: key");

                    Check.True(DownloadSource.TryCreate(list, true, true, out source, out error), error);
                    Check.Equal(SourceKind.UrlList, source.Kind);
                    Check.True(source.IsList, "txt file is a list");

                    Check.False(DownloadSource.TryCreate(other, true, true, out source, out error), "exe is rejected");
                    Check.False(DownloadSource.TryCreate(torrent, true, false, out source, out error),
                        "a path without local files is rejected as a scheme");
                } finally {
                    Directory.Delete(directory, true);
                }
            });

            add("source: magnet links", () => {
                DownloadSource source;
                string error;
                string hash = "0123456789ABCDEF0123456789ABCDEF01234567";
                string link = "magnet:?xt=urn:btih:" + hash + "&dn=My%20File.iso";
                Check.True(DownloadSource.TryCreate(link, true, true, out source, out error), error);
                Check.Equal(SourceKind.Magnet, source.Kind);
                Check.True(source.IsTorrent, "magnet is a torrent");
                Check.Equal("magnet:" + hash.ToLowerInvariant(), source.DuplicateKey);
                Check.Equal("My File.iso", source.DisplayName);

                Check.False(DownloadSource.TryCreate("magnet:?dn=missing", true, true, out source, out error), "no xt");
                Check.False(DownloadSource.TryCreate("magnet:?xt=urn:btih:xyz", true, true, out source, out error), "bad hash");
                Check.False(DownloadSource.TryCreate(link, false, true, out source, out error), "magnet not allowed");
            });

            add("source: duplicates compare by identity", () => {
                Check.True(DownloadSource.SameSource("https://Example.com/a", "https://example.com/a"), "host case");
                Check.False(DownloadSource.SameSource("https://example.com/a", "https://example.com/A"), "path case");
                Check.False(DownloadSource.SameSource("https://example.com/a", "https://example.com/b"), "different paths");
                string one = "magnet:?xt=urn:btih:0123456789ABCDEF0123456789ABCDEF01234567&dn=one";
                string two = "magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=two";
                Check.True(DownloadSource.SameSource(one, two), "same info hash");
                Check.True(DownloadSource.SameSource(" https://example.com/a ", "https://example.com/a"), "trimmed");
            });

            add("status: download readout", () => {
                TransferStatus status = TransferStatus.Parse("[#facfb9 16KiB/21KiB(73%) CN:1 DL:15KiB]");
                Check.NotNull(status, "line parses");
                Check.Equal("facfb9", status.Gid);
                Check.Equal(73, status.Percent);
                Check.True(status.HasPercent, "has percent");
                Check.Equal(1, status.Connections);
                Check.Equal(15L * 1024, status.DownloadSpeed);
                Check.Equal(16L * 1024, status.DoneBytes);
                Check.Equal(21L * 1024, status.TotalBytes);
                Check.Null(status.Eta, "no eta");
                Check.Equal("DL", status.State);
                Check.Contains(status.Summary(), "15 KiB/s", "summary shows speed");
                Check.Contains(status.Summary(), "Connections 1", "summary shows connections");
            });

            add("status: eta and upload", () => {
                TransferStatus status = TransferStatus.Parse("[#facfb9 16KiB/21KiB(73%) CN:1 DL:5.3KiB UL:2KiB ETA:1s]");
                Check.NotNull(status, "line parses");
                Check.Equal("1s", status.Eta);
                Check.Equal(2L * 1024, status.UploadSpeed);
            });

            add("status: seeding", () => {
                TransferStatus status = TransferStatus.Parse("[#abc123 SEED(0.75) CN:3 SD:10 UL:1.0MiB]");
                Check.NotNull(status, "line parses");
                Check.True(status.Seeding, "seeding detected");
                Check.Equal(100, status.Percent);
                Check.Equal("SEED", status.State);
                Check.Equal(1024L * 1024, status.UploadSpeed);
                Check.True(status.HasSeeders, "has seeders");
                Check.Equal(10, status.Seeders);
                Check.Contains(status.Summary(), "Seeding", "summary says seeding");
            });

            add("status: errors and noise", () => {
                TransferStatus status = TransferStatus.Parse("CUID#7 - Download aborted. errorCode=1");
                Check.NotNull(status, "error line parses");
                Check.True(status.HasError, "error detected");
                Check.Equal("1", status.ErrorCode);
                Check.Equal("ERR", status.State);
                Check.Null(TransferStatus.Parse("Download Results:"), "noise is ignored");
                Check.Null(TransferStatus.Parse(""), "empty is ignored");
                status = TransferStatus.Parse("[#480ae2 0B/0B CN:0 DL:0B]");
                Check.NotNull(status, "zero line parses");
                Check.False(status.HasPercent, "no percentage");
                Check.Equal(0L, status.DoneBytes);
            });

            add("receipt: result table rows", () => {
                DownloadReceipt receipt;
                Check.True(DownloadReceipt.TryParse("facfb9|OK  |   7.2KiB/s|100|C:/Users/me/file.zip",
                    out receipt), "ok row parses");
                Check.True(receipt.Succeeded, "ok row succeeded");
                Check.Equal("C:/Users/me/file.zip", receipt.Path);
                Check.Equal("facfb9", receipt.Gid);

                Check.True(DownloadReceipt.TryParse("480ae2|ERR |       0B/s|  -|https://example.com/x",
                    out receipt), "error row parses");
                Check.False(receipt.Succeeded, "error row failed");
                Check.Equal("ERR", receipt.Status);
                Check.Equal("https://example.com/x", receipt.Path);

                Check.False(DownloadReceipt.TryParse("gid   |stat|avg speed  |  %|path/URI", out receipt), "header");
                Check.False(DownloadReceipt.TryParse("======+====+===========+===+===", out receipt), "separator");
                Check.False(DownloadReceipt.TryParse("nope|OK|x|1|path", out receipt), "bad gid");
                Check.False(DownloadReceipt.TryParse("facfb9|WHAT|x|1|path", out receipt), "bad status");
                Check.False(DownloadReceipt.TryParse("facfb9|OK|x|1", out receipt), "too few columns");
                Check.True(DownloadReceipt.TryParse("   facfb9|OK  | 1KiB/s|100|C:/a b.txt", out receipt),
                    "leading spaces");
                Check.Equal("C:/a b.txt", receipt.Path);
            });

            add("redactor: headers and queries", () => {
                Check.Equal("Authorization: [redacted]", Redactor.Sanitize("Authorization: Bearer abc123"));
                Check.DoesNotContain(Redactor.Sanitize("Cookie: session=xyz"), "xyz", "cookie value");
                Check.Contains(Redactor.Sanitize("Set-Cookie: a=1; Path=/"), "[redacted]", "set-cookie");
                string request = Redactor.Sanitize("GET https://example.com/file?token=abc&x=1 HTTP/1.1");
                Check.Contains(request, "https://example.com/file?[redacted]", "query is removed");
                Check.DoesNotContain(request, "abc", "token is gone");
            });

            add("redactor: credentials in urls and options", () => {
                string url = Redactor.Sanitize("Connecting to https://user:secret@example.com/x");
                Check.Contains(url, "https://user:***@example.com/x", "userinfo masked");
                Check.DoesNotContain(url, "secret", "password gone");
                string options = Redactor.Sanitize("--http-passwd=hunter2 --ftp-passwd=s3cret");
                Check.DoesNotContain(options, "hunter2", "http password gone");
                Check.DoesNotContain(options, "s3cret", "ftp password gone");
                Check.Contains(options, "http-passwd=[redacted]", "option name kept");
            });

            add("redactor: leaves harmless output alone", () => {
                string line = "Saving the segment file C:/downloads/archive.aria2";
                Check.Equal(line, Redactor.Sanitize(line));
                Check.Equal("Writing 512KiB", Redactor.Sanitize("Writing 512KiB"));
            });

            add("options: numeric validation", () => {
                Check.Null(OptionCatalog.Validate("split", "5"), "split 5");
                Check.NotNull(OptionCatalog.Validate("split", "0"), "split 0");
                Check.NotNull(OptionCatalog.Validate("split", "65"), "split 65");
                Check.NotNull(OptionCatalog.Validate("max-connection-per-server", "17"), "connections cap");
                Check.Null(OptionCatalog.Validate("max-connection-per-server", "16"), "16 connections");
                Check.Null(OptionCatalog.Validate("max-tries", "10"), "10 tries");
                Check.NotNull(OptionCatalog.Validate("max-tries", "0"), "0 tries");
                Check.NotNull(OptionCatalog.Validate("max-tries", "101"), "101 tries");
                Check.Null(OptionCatalog.Validate("retry-wait", "0"), "0 wait");
                Check.NotNull(OptionCatalog.Validate("retry-wait", "601"), "wait cap");
                Check.NotNull(OptionCatalog.Validate("timeout", "0"), "timeout 0");
            });

            add("options: ports and sizes", () => {
                Check.Null(OptionCatalog.Validate("listen-port", "6881-6999"), "range");
                Check.Null(OptionCatalog.Validate("listen-port", "6881,51413"), "list");
                Check.NotNull(OptionCatalog.Validate("listen-port", "6999-6881"), "descending range");
                Check.NotNull(OptionCatalog.Validate("listen-port", "80"), "privileged port");
                Check.NotNull(OptionCatalog.Validate("listen-port", "70000"), "port too high");
                Check.NotNull(OptionCatalog.Validate("listen-port", "abc"), "port text");
                Check.Null(OptionCatalog.Validate("min-split-size", "20M"), "20M split");
                Check.NotNull(OptionCatalog.Validate("min-split-size", "512K"), "split too small");
                Check.NotNull(OptionCatalog.Validate("min-split-size", "2G"), "split too big");
                Check.Null(OptionCatalog.Validate("max-overall-download-limit", "512K"), "limit");
                Check.Null(OptionCatalog.Validate("max-overall-download-limit", "unlimited"), "unlimited");
                Check.NotNull(OptionCatalog.Validate("max-overall-download-limit", "fast"), "bad limit");
                Check.Null(OptionCatalog.Validate("enable-dht", "true"), "bool");
                Check.NotNull(OptionCatalog.Validate("enable-dht", "yes"), "bad bool");
                Check.NotNull(OptionCatalog.Validate("out", "a\nb"), "single line only");
            });

            add("options: configuration serialization", () => {
                var settings = new Dictionary<string, string> {
                    { "split", "8" },
                    { "http-passwd", "secret" },
                    { "on-download-complete", "calc.exe" },
                    { "max-tries", "abc" },
                    { "file-allocation", "prealloc" }
                };
                string configuration = OptionCatalog.BuildConfiguration(settings, "file.zip");
                Check.Contains(configuration, "file-allocation=prealloc", "setting overrides base");
                Check.Contains(configuration, "continue=false", "base option");
                Check.Contains(configuration, "split=8", "known option");
                Check.Contains(configuration, "http-passwd=secret", "secret option");
                Check.Contains(configuration, "out=file.zip", "output name");
                Check.DoesNotContain(configuration, "on-download-complete", "unknown key dropped");
                Check.DoesNotContain(configuration, "max-tries", "invalid value dropped");
                Check.DoesNotContain(configuration, "file-allocation=none", "duplicate base removed");
            });

            add("options: with-option replaces a line", () => {
                string updated = OptionCatalog.WithOption("file-allocation=none\nout=old.zip\nsplit=5\n", "out", "new.zip");
                Check.Contains(updated, "out=new.zip", "new value");
                Check.DoesNotContain(updated, "old.zip", "old value");
                Check.Contains(updated, "split=5", "other options kept");
                Check.Equal(1, CountOccurrences(updated, "out="), "one out line");
                Check.Equal("out=x\n", OptionCatalog.WithOption(null, "out", "x"));
                Check.Equal("split=5\n", OptionCatalog.WithOption("split=5\n", "out", "bad\nvalue"), "unsafe value ignored");
            });

            add("torrent path: traversal is blocked", () => {
                string directory = TempDirectory();
                try {
                    string file;
                    Check.True(TorrentPath.TryCombine(directory, "folder/file.txt", out file), "nested path");
                    Check.Equal(Path.GetFullPath(Path.Combine(directory, "folder", "file.txt")), file);
                    Check.False(TorrentPath.TryCombine(directory, "../escape.txt", out file), "parent");
                    Check.False(TorrentPath.TryCombine(directory, "a/../../escape.txt", out file), "double parent");
                    Check.False(TorrentPath.TryCombine(directory, "/absolute.txt", out file), "absolute");
                    Check.False(TorrentPath.TryCombine(directory, "a/./b", out file), "dot segment");
                    Check.False(TorrentPath.TryCombine(directory, "a//b", out file), "empty segment");
                    Check.False(TorrentPath.TryCombine(directory, "trailing. ", out file), "trailing dot space");
                    Check.False(TorrentPath.TryCombine(directory, "CON", out file), "reserved device");
                    Check.False(TorrentPath.TryCombine(directory, "lpt3.txt", out file), "reserved lpt");
                    Check.False(TorrentPath.TryCombine(directory, "bad*name", out file), "invalid char");
                    Check.False(TorrentPath.TryCombine(null, "file.txt", out file), "no directory");
                    Check.False(TorrentPath.TryCombine(directory, "", out file), "no name");
                    Check.Null(TorrentPath.CombineOrNull(directory, "../x"), "combine or null");
                } finally {
                    Directory.Delete(directory, true);
                }
            });

            add("torrent pieces: bitfield math", () => {
                Check.Sequence(new[] { 100 }, TorrentPieces.Compute(new long[] { 0 }, new long[] { 8 }, 4,
                    new byte[] { 0xC0 }), "two of two pieces");
                Check.Sequence(new[] { 50 }, TorrentPieces.Compute(new long[] { 0 }, new long[] { 8 }, 4,
                    new byte[] { 0x80 }), "first piece only");
                Check.Sequence(new[] { 100 }, TorrentPieces.Compute(new long[] { 0 }, new long[] { 4 }, 4,
                    new byte[] { 0x80 }), "single piece");
                Check.Sequence(new[] { 50 }, TorrentPieces.Compute(new long[] { 2 }, new long[] { 4 }, 4,
                    new byte[] { 0x80 }), "unaligned start");
                Check.Sequence(new[] { 100 }, TorrentPieces.Compute(new long[] { 0 }, new long[] { 0 }, 4,
                    new byte[] { 0x00 }), "empty file");
                Check.Sequence(new[] { 0 }, TorrentPieces.Compute(new long[] { 0 }, new long[] { 8 }, 4,
                    null), "missing bitfield");
                Check.Null(TorrentPieces.Compute(null, new long[] { 1 }, 4, new byte[1]), "null starts");
                Check.Null(TorrentPieces.Compute(new long[] { 1 }, new long[0], 4, new byte[1]), "mismatched");
                Check.Null(TorrentPieces.Compute(new long[] { 0 }, new long[] { 1 }, 0, new byte[1]), "bad piece length");
                Check.Null(TorrentPieces.Compute(new long[] { long.MaxValue - 1 }, new long[] { 10 }, 4,
                    new byte[1]), "overflow");
                Check.Null(TorrentPieces.ReadProgress(Path.Combine(Path.GetTempPath(), "missing-" +
                    Guid.NewGuid().ToString("N") + ".aria2"), new long[] { 0 }, new long[] { 1 }), "missing file");
            });

            add("settings: round trip and encryption", () => {
                string directory = TempDirectory();
                try {
                    string path = Path.Combine(directory, "nested", "settings.bin");
                    var store = new SettingsStore(path);
                    AppSettings defaults = AppSettings.Defaults();
                    Check.True(defaults.DownloadFolder.EndsWith("Downloads", StringComparison.OrdinalIgnoreCase),
                        "default folder");

                    defaults.Options["split"] = "8";
                    defaults.Options["http-passwd"] = "top-secret";
                    defaults.Ipv4Only = true;
                    defaults.ShowLog = false;
                    defaults.Maximized = true;
                    defaults.WindowWidth = 1024;
                    defaults.WindowHeight = 800;
                    Check.True(store.Save(defaults), "save succeeds");
                    AppSettings loaded = store.Load();
                    Check.Equal("8", loaded.Options["split"]);
                    Check.Equal("top-secret", loaded.Options["http-passwd"]);
                    Check.True(loaded.Ipv4Only, "ipv4 flag");
                    Check.False(loaded.ShowLog, "log flag");
                    Check.True(loaded.Maximized, "maximized flag");
                    Check.Equal(1024, loaded.WindowWidth);
                    Check.Equal(800, loaded.WindowHeight);
                    Check.DoesNotContain(Encoding.UTF8.GetString(File.ReadAllBytes(path)), "top-secret",
                        "passwords are not stored as plain text");
                    Check.Equal(1, Directory.GetFiles(Path.GetDirectoryName(path)).Length, "no temp files left");
                } finally {
                    Directory.Delete(directory, true);
                }
            });

            add("settings: damaged data falls back safely", () => {
                string directory = TempDirectory();
                try {
                    string path = Path.Combine(directory, "settings.bin");
                    File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4, 5 });
                    AppSettings loaded = new SettingsStore(path).Load();
                    Check.NotNull(loaded, "load returns defaults");
                    Check.Equal(980, loaded.WindowWidth);

                    File.WriteAllText(path, "{\"WindowWidth\": 99999, \"Options\": {\"split\": \"9\"}}");
                    loaded = new SettingsStore(path).Load();
                    Check.Equal(980, loaded.WindowWidth, "plain json is not trusted");

                    var data = AppSettings.Defaults();
                    data.Options["bad\nkey"] = "1";
                    data.Options["split"] = "a\nb";
                    data.Options["ok"] = "yes";
                    data.WindowWidth = 100;
                    data.WindowHeight = 100;
                    AppSettings clean = AppSettings.Sanitize(data);
                    Check.False(clean.Options.ContainsKey("bad\nkey"), "control char key dropped");
                    Check.Equal("yes", clean.Options["ok"]);
                    Check.Equal(720, clean.WindowWidth, "width clamped");
                    Check.Equal(620, clean.WindowHeight, "height clamped");

                    var many = AppSettings.Defaults();
                    for (int i = 0; i < 200; i++) many.Options["key" + i] = "v";
                    Check.Equal(128, AppSettings.Sanitize(many).Options.Count, "option count capped");
                } finally {
                    Directory.Delete(directory, true);
                }
            });

            add("native host: extension id from key", () => {
                Check.Equal("lcchojbhmhbfbcpmlgmgcnkdabbnonln", NativeHostManifest.ExtensionIdFromKey(ExtensionKey));
                Check.Null(NativeHostManifest.ExtensionIdFromKey("not base64!"), "invalid key");
                Check.Null(NativeHostManifest.ExtensionIdFromKey(""), "empty key");
            });

            add("native host: manifest generation and validation", () => {
                string directory = TempDirectory();
                try {
                    string exe = Path.Combine(directory, "AriaDock", "DownloadManager.exe");
                    string json = NativeHostManifest.BuildJson(exe, "lcchojbhmhbfbcpmlgmgcnkdabbnonln");
                    Check.NotNull(json, "manifest built");
                    var serializer = new JavaScriptSerializer();
                    var manifest = serializer.Deserialize<Dictionary<string, object>>(json);
                    Check.Equal("local.aria2.manager", Convert.ToString(manifest["name"]));
                    Check.Equal("stdio", Convert.ToString(manifest["type"]));
                    Check.Equal(exe, Convert.ToString(manifest["path"]));
                    string firstOrigin = null;
                    foreach (object origin in (System.Collections.IEnumerable)manifest["allowed_origins"]) {
                        firstOrigin = Convert.ToString(origin);
                        break;
                    }
                    Check.Equal("chrome-extension://lcchojbhmhbfbcpmlgmgcnkdabbnonln/", firstOrigin);

                    string path = Path.Combine(directory, "edge-host.json");
                    File.WriteAllText(path, json);
                    Check.Equal(exe, NativeHostManifest.ReadPath(path), "executable path is readable");
                    Check.True(NativeHostManifest.IsCurrent(path, exe, "lcchojbhmhbfbcpmlgmgcnkdabbnonln"),
                        "matching manifest");
                    Check.False(NativeHostManifest.IsCurrent(path, exe + ".other", "lcchojbhmhbfbcpmlgmgcnkdabbnonln"),
                        "different executable");
                    Check.False(NativeHostManifest.IsCurrent(path, exe, "someoneelse"),
                        "different extension");
                    Check.False(NativeHostManifest.IsCurrent(Path.Combine(directory, "missing.json"), exe, "x"),
                        "missing manifest");
                    Check.Null(NativeHostManifest.ReadPath(Path.Combine(directory, "missing.json")),
                        "missing path is null");

                    string extensionManifest = Path.Combine(directory, "manifest.json");
                    File.WriteAllText(extensionManifest, "{\"key\":\"" + ExtensionKey + "\",\"version\":\"1.0\"}");
                    Check.Equal("lcchojbhmhbfbcpmlgmgcnkdabbnonln",
                        NativeHostManifest.ReadExtensionId(extensionManifest));
                    File.WriteAllText(extensionManifest, "{}");
                    Check.Null(NativeHostManifest.ReadExtensionId(extensionManifest), "no key");
                } finally {
                    Directory.Delete(directory, true);
                }
            });

            add("app info: version is set", () => {
                Check.True(AppInfo.Version.StartsWith("1.", StringComparison.Ordinal), "version starts at 1.x");
                Check.Equal("AriaDock", AppInfo.ProductName);
                Check.True(AppInfo.LatestReleaseApiUrl.StartsWith("https://", StringComparison.Ordinal), "https release url");
            });

            add("updater: version parsing and comparison", () => {
                AppVersion v1, v2, v3;
                Check.True(AppVersion.TryParse("1.1.0", out v1), "plain");
                Check.True(AppVersion.TryParse("v1.2.0", out v2), "leading v");
                Check.True(AppVersion.TryParse("v1.2.0-rc1", out v3), "suffix stripped");
                Check.Equal("1.2.0", v2.ToString());
                Check.True(v2.CompareTo(v1) > 0, "1.2.0 > 1.1.0");
                Check.Equal(0, v2.CompareTo(v3), "same numeric version");
                Check.False(AppVersion.TryParse("1.2", out v1), "two parts");
                Check.False(AppVersion.TryParse("abc", out v1), "non-numeric");
            });

            add("updater: github release parsing", () => {
                string json = "{" +
                    "\"tag_name\":\"v1.2.0\"," +
                    "\"name\":\"AriaDock 1.2.0\"," +
                    "\"body\":\"- Faster UI\\n- OTA updates\"," +
                    "\"html_url\":\"https://github.com/MageeshAravindS/AriaDock/releases/tag/v1.2.0\"," +
                    "\"published_at\":\"2026-12-03T00:00:00Z\"," +
                    "\"draft\":false,\"prerelease\":false," +
                    "\"assets\":[{" +
                        "\"name\":\"AriaDock-Setup-x64.msi\"," +
                        "\"browser_download_url\":\"https://github.com/MageeshAravindS/AriaDock/releases/download/v1.2.0/AriaDock-Setup-x64.msi\"," +
                        "\"size\":2666496," +
                        "\"digest\":\"sha256:" + new string('a', 64) + "\"" +
                    "}]" +
                "}";
                UpdateCheckResult result = AppUpdater.ParseGitHubRelease(json, "1.1.0");
                Check.True(result.IsUpdateAvailable, "newer version available");
                Check.NotNull(result.Release, "release populated");
                Check.Equal("1.2.0", result.Release.Version);
                Check.Equal("AriaDock-Setup-x64.msi", result.Release.AssetName);
                Check.Equal(2666496L, result.Release.AssetSize);
                Check.Equal(new string('a', 64), result.Release.ExpectedSha256);

                UpdateCheckResult same = AppUpdater.ParseGitHubRelease(json, "1.2.0");
                Check.False(same.IsUpdateAvailable, "same version is up to date");

                string prerelease = json.Replace("\"prerelease\":false", "\"prerelease\":true");
                Check.False(AppUpdater.ParseGitHubRelease(prerelease, "1.1.0").IsUpdateAvailable, "prerelease ignored");

                string insecure = json.Replace("https://github.com/MageeshAravindS/AriaDock/releases/download/", "http://evil.example/");
                Check.False(AppUpdater.ParseGitHubRelease(insecure, "1.1.0").IsUpdateAvailable, "http asset rejected");

                Check.False(AppUpdater.ParseGitHubRelease("{bad json", "1.1.0").IsUpdateAvailable, "invalid json safe");
            });

            add("updater: msi verification and schedule policy", () => {
                string directory = TempDirectory();
                try {
                    string msi = Path.Combine(directory, "test.msi");
                    byte[] payload = new byte[1024];
                    byte[] magic = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };
                    Array.Copy(magic, payload, magic.Length);
                    File.WriteAllBytes(msi, payload);

                    string expectedHash;
                    using (var sha = System.Security.Cryptography.SHA256.Create()) {
                        expectedHash = BitConverter.ToString(sha.ComputeHash(payload)).Replace("-", "").ToLowerInvariant();
                    }
                    Check.Null(AppUpdater.VerifyMsiPackage(msi, expectedHash), "valid msi and hash");
                    Check.NotNull(AppUpdater.VerifyMsiPackage(msi, new string('0', 64)), "wrong hash rejected");

                    File.WriteAllBytes(msi, new byte[1024]);
                    Check.NotNull(AppUpdater.VerifyMsiPackage(msi, null), "bad magic rejected");

                    AppSettings s = AppSettings.Defaults();
                    DateTime now = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
                    Check.True(AppUpdater.ShouldAutoCheck(s, now), "first check allowed");
                    s.LastUpdateCheckUtcTicks = now.AddHours(-2).Ticks;
                    Check.False(AppUpdater.ShouldAutoCheck(s, now), "throttled within 12h");
                    s.LastUpdateCheckUtcTicks = now.AddHours(-13).Ticks;
                    Check.True(AppUpdater.ShouldAutoCheck(s, now), "allowed after 12h");
                    s.AutoCheckUpdates = false;
                    Check.False(AppUpdater.ShouldAutoCheck(s, now), "disabled");

                    var rel = new UpdateRelease { Version = "1.2.0" };
                    Check.True(AppUpdater.ShouldNotify(rel, s), "not skipped");
                    s.SkippedVersion = "1.2.0";
                    Check.False(AppUpdater.ShouldNotify(rel, s), "skipped version suppressed");
                } finally {
                    Directory.Delete(directory, true);
                }
            });
        }

        static int CountOccurrences(string text, string value) {
            int count = 0, index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0) { count++; index += value.Length; }
            return count;
        }

        static string TempDirectory() {
            string path = Path.Combine(Path.GetTempPath(), "ariadock-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
