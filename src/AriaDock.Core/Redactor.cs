using System.Text.RegularExpressions;

namespace AriaDock.Core {
    /// <summary>
    /// Scrubs credentials from aria2 output before it reaches the activity log. The log is
    /// meant to be shareable when reporting a bug, so cookies, authorization headers,
    /// password options and URL query strings are replaced rather than shown.
    /// </summary>
    public static class Redactor {
        static readonly Regex Headers = new Regex(
            @"(?<name>\b(?:Authorization|Proxy-Authorization|Cookie|Set-Cookie)\s*:\s*)[^\r\n]*",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex UserInfo = new Regex(
            @"(?<scheme>[a-z][a-z0-9+.\-]*://)(?<user>[^/\s:@]+):(?<password>[^@\s/]+)@",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex UrlQuery = new Regex(
            @"(?<url>(?:https?|ftp)://[^\s""'<>]*?)\?[^\s""'<>]*",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex SecretPair = new Regex(
            @"(?<key>\b(?:passwd|password|passphrase|token|secret|api[_-]?key|access[_-]?token|refresh[_-]?token|signature|sig|session(?:id)?|auth)\b)(?<separator>\s*[=:]\s*)(?<value>[^\s&;,""']+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string Sanitize(string line) {
            if (string.IsNullOrEmpty(line)) return line;
            string text = Headers.Replace(line, "${name}[redacted]");
            text = UserInfo.Replace(text, "${scheme}${user}:***@");
            text = UrlQuery.Replace(text, "${url}?[redacted]");
            text = SecretPair.Replace(text, "${key}${separator}[redacted]");
            return text;
        }
    }
}
