using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameStudio.App
{
    /// <summary>Captures diagnostic context and redacts sensitive address information.</summary>
    internal static class ErrorDetails
    {
        public static string Address(Uri address)
        {
            ArgumentNullException.ThrowIfNull(address);
            if (address.IsAbsoluteUri == false)
                return "[relative address]";
            if (address.Scheme == "data")
                return "data:[payload omitted]";
            if (address.Scheme == "blob")
                return "blob:[page-owned identifier omitted]";

            return new UriBuilder(address) { UserName = "", Password = "", Query = "", Fragment = "" }.Uri.AbsoluteUri;
        }

        public static string Redact(string value)
        {
            var text = Regex.Replace(value, @"(?i)\b(?:data|blob):[^\s<>""'\x00-\x1F]+", "[inline URL payload redacted]");

            text = Regex.Replace(text, @"https?://[^\s<>""']+", match =>
                Uri.TryCreate(match.Value, UriKind.Absolute, out var uri)
                    ? Address(uri)
                    : "[invalid address redacted]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            text = Regex.Replace(text,
                @"(?i)([""'](?:access_token|refresh_token|token|password|secret|signature|authorization|cookie|credential|auth|api[_-]?key)[""']\s*:\s*)(?<quote>[""'])(?:\\.|(?!\k<quote>)[\s\S])*\k<quote>",
                "$1\"[redacted]\"");

            text = Regex.Replace(text, @"(?im)^(\s*(?:Authorization|Proxy-Authorization|Cookie|Set-Cookie)\s*[:=]).*$", "$1 [redacted]");

            return Regex.Replace(text, @"(?i)((?:access_token|refresh_token|token|password|secret|signature|authorization|cookie|credential|auth)\s*[""']?\s*[:=]\s*[""']?)[^\s,;&}""']+", "$1[redacted]");
        }

        public static string Capture(Exception error)
        {
            ArgumentNullException.ThrowIfNull(error);
            var pending = new List<Exception> { error };
            var ids = new Dictionary<Exception, int>(ReferenceEqualityComparer.Instance) { [error] = 0 };
            var errors = new List<object>();
            for (var index = 0; index < pending.Count; index++)
            {
                var item = pending[index];

                var causes = item is AggregateException aggregate
                    ? aggregate.InnerExceptions.ToArray()
                    : item.InnerException == null
                        ? Array.Empty<Exception>()
                        : new[] { item.InnerException };

                var innerIds = new List<int>();
                foreach (var inner in causes)
                {
                    if (ids.TryGetValue(inner, out var id) == false)
                    {
                        id = pending.Count;
                        ids.Add(inner, id);
                        pending.Add(inner);
                    }
                    innerIds.Add(id);
                }
                var data = new Dictionary<string, string>();
                foreach (DictionaryEntry entry in item.Data)
                {
                    var key = Convert.ToString(entry.Key, CultureInfo.InvariantCulture)
                        ?? "[null key]";

                    var sensitive = Regex.IsMatch(key, "cookie|authorization|password|secret|token|credential|signature|auth|api.?key", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

                    data[key] = sensitive
                        ? "[redacted]"
                        : Redact(Convert.ToString(entry.Value, CultureInfo.InvariantCulture)
                            ?? "[null]");
                }
                errors.Add(new
                {
                    id = index, type = item.GetType().FullName, message = Redact(item.Message),
                    stackTrace = Redact(item.StackTrace
                        ?? ""), hResult = item.HResult,
                    source = item.Source, targetSite = item.TargetSite?.ToString(),
                    httpStatus = item is HttpRequestException http
                        ? (int?)http.StatusCode
                        : null,
                    httpRequestError = item is HttpRequestException request
                        ? request.HttpRequestError.ToString()
                        : null,
                    socketError = item is SocketException socket
                        ? socket.SocketErrorCode.ToString()
                        : null,
                    nativeErrorCode = item is SocketException native
                        ? (int?)native.NativeErrorCode
                        : null,
                    download = item is DownloadFailureException download
                        ? download.Context
                        : null,
                    data, innerIds
                });
            }

            return JsonSerializer.Serialize(new { format = "gamestudio.error/v1", redaction = "URL queries, fragments, embedded credentials, inline URL payloads and authentication values omitted", fullException = Redact(error.ToString()), errors });
        }
    }
}
