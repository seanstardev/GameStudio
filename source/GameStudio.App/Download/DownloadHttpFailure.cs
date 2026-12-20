using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class DownloadHttpFailure
    {
        // Error responses are diagnostic evidence, never candidate patch/resource content.
        // Bound acquisition, explicitly report clipping, and redact on serialization.
        public static async Task<HttpRequestException> ReadAsync(HttpResponseMessage response, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(response);
            const int maximum = 65536;
            using var bytes = new MemoryStream();
            Exception? readFailure = null;
            var truncated = false;

            try
            {
                using var stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
                var buffer = new byte[8192];
                while (bytes.Length <= maximum)
                {
                    var remaining = (int)Math.Min(buffer.Length, maximum + 1 - bytes.Length);
                    var count = await stream.ReadAsync(buffer.AsMemory(0, remaining), cancellation).ConfigureAwait(false);
                    if (count == 0)
                        break;

                    bytes.Write(buffer, 0, count);
                }
                truncated = bytes.Length > maximum;
            }
            catch (Exception error)
            {
                readFailure = error;
            }

            var captured = bytes.ToArray();
            var length = Math.Min(captured.Length, maximum);

            var failure = new HttpRequestException(
                "Download returned HTTP " + (int)response.StatusCode + " " + response.ReasonPhrase + ".", readFailure, response.StatusCode);

            failure.Data["responseBodyUtf8"] = Encoding.UTF8.GetString(captured, 0, length);
            failure.Data["responseBodyCapturedBytes"] = length;
            failure.Data["responseBodyReadBytes"] = captured.Length;
            failure.Data["responseBodyTruncated"] = truncated;
            failure.Data["responseBodyReadComplete"] = readFailure == null && truncated == false;
            failure.Data["responseBodyPrefixSha256"] = Convert.ToHexString(SHA256.HashData(captured.AsSpan(0, length)));
            failure.Data["responseBodyEncoding"] = "UTF-8 diagnostic decoding; invalid byte sequences replaced; credentials redacted when logged";

            return failure;
        }
    }
}
