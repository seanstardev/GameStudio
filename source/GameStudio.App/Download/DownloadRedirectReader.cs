using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace GameStudio.App
{
    // Reads declarative destinations only. Never evaluates downloaded JavaScript.
    internal static class DownloadRedirectReader
    {
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant;
        private static readonly TimeSpan MatchLimit = TimeSpan.FromMilliseconds(100);

        public static Uri? Find(Uri source, string text, string? refresh = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(text);
            if (text.Length > 2097152)
                return null;

            try
            {
                if (refresh != null)
                    return Refresh(source, refresh);
                if (Match(text, @"\A\s*(?:<!doctype\s+html\b[^>]*>\s*)?<(?:html|head|meta)\b").Success == false
                    || text.Contains("<!--", StringComparison.Ordinal)
                    || Match(text, @"<(?:base|template|noscript)\b").Success)
                    return null;

                Uri? destination = null;
                foreach (Match tag in Regex.Matches(text, @"<meta\b(?<attrs>[^>]*)>", Options, MatchLimit))
                {
                    var attributes = Attributes(tag.Groups["attrs"].Value);
                    if (attributes == null || attributes.TryGetValue("http-equiv", out var name) == false
                        || name.Equals("refresh", StringComparison.OrdinalIgnoreCase) == false)
                        continue;
                    if (destination != null || attributes.TryGetValue("content", out var content) == false)
                        return null;
                    destination = Refresh(source, content);
                    if (destination == null)
                        return null;
                }
                if (destination != null)
                    return destination;

                var scripts = Regex.Matches(text, @"<script\b(?<attrs>[^>]*)>(?<body>.*?)</script\s*>", Options, MatchLimit);
                if (scripts.Count != 1)
                    return null;
                var script = scripts[0];
                var scriptAttributes = Attributes(script.Groups["attrs"].Value);
                if (scriptAttributes == null || scriptAttributes.ContainsKey("src")
                    || scriptAttributes.TryGetValue("type", out var type)
                        && type.ToLowerInvariant() is not ("" or "text/javascript" or "application/javascript"))
                    return null;

                var statement = Regex.Match(script.Groups["body"].Value,
                    "\\A\\s*(?:(?:window|document)\\s*\\.\\s*)?location\\s*(?:\\.\\s*(?:replace|assign)\\s*\\(\\s*(?<literal>\"(?:[^\"\\\\\\r\\n]|\\\\.)*\"|'(?:[^'\\\\\\r\\n]|\\\\.)*')\\s*\\)|(?:\\.\\s*href\\s*)?=\\s*(?<literal>\"(?:[^\"\\\\\\r\\n]|\\\\.)*\"|'(?:[^'\\\\\\r\\n]|\\\\.)*'))\\s*;?\\s*\\z", RegexOptions.Singleline | RegexOptions.CultureInvariant, MatchLimit);

                if (statement.Success == false)
                    return null;
                var literal = Literal(statement.Groups["literal"].Value);

                return literal == null
                    ? null
                    : Target(source, literal);
            }
            catch (RegexMatchTimeoutException)
            {
                return null;
            }
        }

        private static Match Match(string text, string pattern)
            => Regex.Match(text, pattern, Options, MatchLimit);

        private static Uri? Refresh(Uri source, string value)
        {
            if (value.Length > 32768)
                return null;
            var match = Match(value, @"\A\s*0(?:\.0+)?\s*;\s*url\s*=\s*(?<url>.*?)\s*\z");
            if (match.Success == false)
                return null;
            var url = match.Groups["url"].Value;
            if (url.Length >= 2 && (url[0] == '\'' || url[0] == '"') && url[^1] == url[0])
                url = url[1..^1];

            return Target(source, url);
        }

        private static Uri? Target(Uri source, string value)
        {
            if (value.Length is 0 or > 32768)
                return null;
            foreach (var character in value)
                if (char.IsControl(character))
                    return null;

            return Uri.TryCreate(source, value, out var target) && (target.Scheme is "http" or "https") && target.UserInfo.Length == 0
                ? target
                : null;
        }

        private static Dictionary<string, string>? Attributes(string text)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var position = 0;
            foreach (Match attribute in Regex.Matches(text, "(?<name>[a-z_:][a-z0-9_.:-]*)(?:\\s*=\\s*(?:\"(?<value>[^\"]*)\"|'(?<value>[^']*)'|(?<value>[^\\s\"'=<>`]+)))?", Options, MatchLimit))
            {
                if (text[position..attribute.Index].Trim().Length != 0 || result.ContainsKey(attribute.Groups["name"].Value))
                    return null;
                result.Add(attribute.Groups["name"].Value, WebUtility.HtmlDecode(attribute.Groups["value"].Value));
                position = attribute.Index + attribute.Length;
            }

            return text[position..].Trim().TrimEnd('/').Trim().Length == 0
                ? result
                : null;
        }

        private static string? Literal(string text)
        {
            var result = new StringBuilder();
            for (var index = 1; index < text.Length - 1; index++)
            {
                var character = text[index];
                if (character == '\\')
                {
                    character = text[++index];
                    if (character is 'u' or 'x')
                    {
                        var count = character == 'u'
                            ? 4
                            : 2;

                        if (index + count >= text.Length - 1
                            || int.TryParse(text.AsSpan(index + 1, count), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) == false)
                            return null;
                        character = (char)code;
                        index += count;
                    }
                    else if (character is not ('\\' or '/' or '\'' or '"'))
                        return null;
                }
                result.Append(character);
            }

            return result.ToString();
        }
    }
}
