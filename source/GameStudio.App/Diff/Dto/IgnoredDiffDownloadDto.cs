using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameStudio.App
{
    internal sealed record IgnoredDiffDownloadDto
    {
        public string Id { get; }
        public string Address { get; }
        public string FinalAddress { get; }
        public int? Status { get; }
        public string? ContentType { get; }
        public long? BodyBytes { get; }
        public JsonElement Responses { get; }
        public bool AddressTruncated { get; }
        public string Sha256 { get; }
        public int Characters { get; }
        public int Utf8Bytes { get; }
        public bool LooksLikeHtml { get; }
        public bool MatchingBegin { get; }
        public bool MatchingEnd { get; }
        public bool OtherBindingMarkers { get; }
        public string Reason { get; }
        public string Preview { get; }
        public bool PreviewTruncated { get; }

        public IgnoredDiffDownloadDto(string id, Uri target, DiffDownloadResultDto result)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(result);
            var address = ErrorDetails.Address(target);
            Address = Clip(address, 512);
            AddressTruncated = address.Length > 512 || result.Address.Length > 512;
            Characters = result.Text.Length;
            Utf8Bytes = Encoding.UTF8.GetByteCount(result.Text);
            Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(result.Text))).ToLowerInvariant();
            Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address + "\n" + result.Address + "\n" + result.Status + "\n" + result.ContentType + "\n" + Sha256))).ToLowerInvariant();

            // Retain transport metadata without retaining the body in the diagnostic object.
            FinalAddress = Clip(result.Address, 512);
            Status = result.Status;

            ContentType = result.ContentType == null
                ? null
                : Clip(ErrorDetails.Redact(result.ContentType), 96);

            BodyBytes = result.BodyBytes;

            Responses = JsonSerializer.SerializeToElement(result.Responses.Select(hop => new
            {
                address = Clip(hop.Address, 512), hop.Hop, hop.Status,
                contentType = Clip(ErrorDetails.Redact(hop.ContentType
                    ?? ""), 96), hop.ContentLength,
                redirectAddress = hop.RedirectAddress == null
                    ? null
                    : Clip(hop.RedirectAddress, 512),
                addressTruncated = hop.Address.Length > 512 || hop.RedirectAddress?.Length > 512,
                hop.CookieSupplied, hop.ElapsedMilliseconds
            }));

            var text = GameStudio.Core.Response.PatchResponse.Normalize(result.Text);
            MatchingBegin = Regex.IsMatch(text, "(?m)^GAMESTUDIO_DIFF_BEGIN:" + Regex.Escape(id) + "\\r?$");
            MatchingEnd = Regex.IsMatch(text, "(?m)^GAMESTUDIO_DIFF_END:" + Regex.Escape(id) + "\\r?$");
            OtherBindingMarkers = Regex.IsMatch(text, "(?m)^GAMESTUDIO_DIFF_(?:BEGIN|END):(?!" + Regex.Escape(id) + "\\r?$)[^\\r\\n]+\\r?$");

            LooksLikeHtml = result.ContentType?.Equals("text/html", StringComparison.OrdinalIgnoreCase) == true
                || Regex.IsMatch(text[..Math.Min(text.Length, 4096)], @"\A\s*(?:<!doctype\s+html\b|<html\b|<head\b|<body\b)", RegexOptions.IgnoreCase);

            Reason = LooksLikeHtml
                ? "html-without-matching-envelope"
                : MatchingBegin == false && MatchingEnd == false
                    ? "missing-both-markers"
                    : MatchingBegin == false
                        ? "missing-begin-marker"
                        : MatchingEnd == false
                            ? "missing-end-marker"
                            : "no-complete-nonempty-envelope";

            // HTML previews contain tag names only: no attributes, script values or page text.
            var preview = LooksLikeHtml
                ? string.Join(" ", Regex.Matches(text[..Math.Min(text.Length, 8192)], @"</?[a-zA-Z][a-zA-Z0-9:-]*\b")
                    .Select(match => match.Value + ">").Take(40))
                : ErrorDetails.Redact(text);

            Preview = preview[..Math.Min(preview.Length, 512)];
            PreviewTruncated = LooksLikeHtml || preview.Length > 512;
        }

        private static string Clip(string value, int limit)
            => value[..Math.Min(value.Length, limit)];
    }
}
