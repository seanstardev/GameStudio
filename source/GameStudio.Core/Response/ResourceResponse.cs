using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameStudio.Core.Response
{
    /// <summary>Reads and renders resource replies, including the suggested attachment filename.</summary>
    public static class ResourceResponse
    {
        public const int MaximumCharacters = 2097152;
        public const int MaximumFiles = 16;

        public static IReadOnlyList<string> Marked(string text, string id)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));
            ValidateId(id);
            if (text.Length > MaximumCharacters * 2)
                return Array.Empty<string>();

            var pattern = @"(?m)^GAMESTUDIO_RESOURCE_BEGIN:" + Regex.Escape(id)
                + @"\r?\n([\s\S]*?)(?=^GAMESTUDIO_RESOURCE_END:" + Regex.Escape(id) + @"\r?$)";

            return Array.AsReadOnly(Regex.Matches(text, pattern).Cast<Match>()
                .Select(item => item.Groups[1].Value).Where(item => item.Length <= MaximumCharacters)
                .Distinct(StringComparer.Ordinal).Take(17).ToArray());
        }

        public static string Render(string template, string task, string id)
        {
            if (template == null)
                throw new ArgumentNullException(nameof(template));
            if (task == null)
                throw new ArgumentNullException(nameof(task));
            ValidateId(id);

            return Regex.Replace(template, @"\{\{(TASK|RESOURCE_ID)\}\}", match => match.Groups[1].Value == "TASK"
                ? task
                : id);
        }

        public static ResourceReplyDto Parse(string body)
        {
            if (body == null)
                throw new ArgumentNullException(nameof(body));
            if (body.Length > MaximumCharacters)
                throw new InvalidDataException(
                    "The resource reply is larger than 2 MiB of text.");

            var position = 0;
            var name = Field("NAME");
            var description = Field("DESCRIPTION");
            var mode = Field("PAYLOAD");
            if (name.Length == 0 || name.Length > 200 || description.Length > 2000)
                throw new InvalidDataException(
                    "Supply a short resource NAME and DESCRIPTION of at most 2,000 characters.");

            var files = new List<ResourcePayloadFileDto>();
            if (mode.Equals("DOWNLOAD", StringComparison.OrdinalIgnoreCase))
            {
                while (position < body.Length && string.IsNullOrWhiteSpace(body.Substring(position)) == false)
                {
                    var filename = Field("FILE");
                    ValidateFilename(filename);
                    var address = Field("URL");
                    if (address.Length > 32768 || Uri.TryCreate(address, UriKind.Absolute, out var url) == false)
                        throw new InvalidDataException(
                            "Each URL must be an absolute download address or attachment://filename reference.");
                    if (url.UserInfo.Length != 0)
                        throw new InvalidDataException(
                            "Download URLs must not contain embedded usernames or passwords.");
                    if (url.Scheme == "attachment")
                        AttachmentFilename(url);
                    else if (url.Scheme is not ("https" or "http" or "blob" or "data"))
                        throw new InvalidDataException(
                            "Unsupported download address. Use HTTP(S), blob, data or attachment://filename.");
                    files.Add(new ResourcePayloadFileDto(filename, url, null));
                    if (files.Count > MaximumFiles)
                        throw new InvalidDataException(
                            "A resource can contain at most 16 files.");
                }
            }
            else if (mode.Equals("INLINE", StringComparison.OrdinalIgnoreCase))
            {
                var filename = Field("FILENAME");
                ValidateFilename(filename);
                if (Line() != "CONTENT:")
                    throw new InvalidDataException(
                        "Put CONTENT: on its own line before the complete inline file.");
                files.Add(new ResourcePayloadFileDto(filename, null, body.Substring(position)));
            }
            else
                throw new InvalidDataException(
                    "Use PAYLOAD: DOWNLOAD or PAYLOAD: INLINE.");

            if (files.Count == 0 || files.Select(file => file.Filename).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count)
                throw new InvalidDataException(
                    "Supply at least one file and use distinct filenames.");

            return new ResourceReplyDto(name, description, files);

            string Line()
            {
                if (position >= body.Length)
                    return "";
                var end = body.IndexOf('\n', position);
                if (end < 0)
                    end = body.Length;
                var line = body.Substring(position, end - position).TrimEnd('\r');
                position = Math.Min(body.Length, end + 1);

                return line;
            }

            string Field(string key)
            {
                var line = Line();
                while (string.IsNullOrWhiteSpace(line) && position < body.Length)
                    line = Line();
                var prefix = key + ":";
                if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == false)
                    throw new InvalidDataException(
                        "Expected " + prefix + " in the resource response.");

                return line.Substring(prefix.Length).Trim();
            }
        }

        public static string AttachmentFilename(Uri address)
        {
            if (address == null)
                throw new ArgumentNullException(nameof(address));
            const string prefix = "attachment://";
            if (address.IsAbsoluteUri == false || address.Scheme != "attachment"
                || address.UserInfo.Length != 0 || address.Query.Length != 0 || address.Fragment.Length != 0
                || address.OriginalString.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == false)
                throw new InvalidDataException(
                    "Use attachment:// followed by the exact filename shown on the chat attachment.");
            var filename = Uri.UnescapeDataString(address.OriginalString.Substring(prefix.Length));
            ValidateFilename(filename);

            return filename;
        }

        public static void ValidateFilename(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 140 || name != name.Trim() || name.StartsWith(".", StringComparison.Ordinal)
                || name.EndsWith(".", StringComparison.Ordinal) || Regex.IsMatch(name, "[<>:\"/\\\\|?*\\x00-\\x1f\\x7f]")
                || Regex.IsMatch(name, @"\A(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])(?:\.|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw new InvalidDataException(
                    "Resource filenames must be Windows-safe plain filenames, without paths or reserved names.");
        }

        private static void ValidateId(string id)
        {
            if (id == null)
                throw new ArgumentNullException(nameof(id));
            if (Regex.IsMatch(id, @"\Aresource-[a-f0-9]{32}\z") == false)
                throw new ArgumentException(
                    "Supply the complete Studio resource request ID.", nameof(id));
        }
    }
}
