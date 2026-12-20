using System;
using System.Net.Http;

namespace GameStudio.App
{
    internal sealed record DownloadHopDto
    {
        public string Address { get; }
        public int Hop { get; }
        public int Status { get; }
        public string? Reason { get; }
        public string? ContentType { get; }
        public long? ContentLength { get; }
        public string? RedirectAddress { get; }
        public bool CookieSupplied { get; }
        public long ElapsedMilliseconds { get; }

        public DownloadHopDto(Uri address, int hop, HttpResponseMessage response, bool cookieSupplied, long elapsedMilliseconds)
        {
            ArgumentNullException.ThrowIfNull(address);
            ArgumentNullException.ThrowIfNull(response);
            Address = ErrorDetails.Address(address);
            Hop = hop;
            Status = (int)response.StatusCode;

            Reason = ErrorDetails.Redact(response.ReasonPhrase
                ?? "");

            ContentType = response.Content.Headers.ContentType?.ToString();
            ContentLength = response.Content.Headers.ContentLength;
            var location = response.Headers.Location;

            RedirectAddress = location == null
                ? null
                : ErrorDetails.Address(new Uri(address, location));

            CookieSupplied = cookieSupplied;
            ElapsedMilliseconds = elapsedMilliseconds;
        }
    }
}
