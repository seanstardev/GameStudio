using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using GameStudio.Core.Response;

namespace GameStudio.Engine
{
    // Studio's explicit encoding; decoded lines go straight to the shared Aider model.
    /// <summary>Parses explicit SEARCH/REPLACE blocks into the common patch representation.</summary>
    public static class AiderExplicitParser
    {
        public static ParsedPatchDto Parse(string text)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));
            if (text.Length == 0 || text.Length > PatchRules.MaxCharacters)
                throw PatchRules.Reject(
                    "Supply Aider Explicit blocks within the 2097152-character limit.");

            var body = PatchRules.Metadata(AiderText.Normalize(text), out var summary);
            var lines = body.Split('\n');
            var at = 0;
            SkipFraming(lines, ref at);

            if (at == lines.Length || lines[at] != AiderExplicitSyntax.Header)
                throw PatchRules.Syntax(
                    "Expected " + AiderExplicitSyntax.Header + " before the first document path.",
                    null, null, at + 1, at < lines.Length
                        ? lines[at]
                        : null, "invalid-format");

            at++;
            var operations = new List<PatchOperationDto>();

            while (at < lines.Length)
            {
                SkipFraming(lines, ref at);
                if (at == lines.Length)
                    break;

                var number = operations.Count + 1;
                var path = ReadPath(lines[at], number, at + 1);
                at++;
                Require(lines, ref at, "<<<<<<< SEARCH", path, number);
                var searchLocations = new List<PatchLineLocationDto>();
                var replacementLocations = new List<PatchLineLocationDto>();
                var search = Section(lines, ref at, "=======", "SEARCH", path, number, searchLocations);
                var replacement = Section(lines, ref at, ">>>>>>> REPLACE", "REPLACE", path, number, replacementLocations);

                var responseLine = searchLocations.Count > 0
                    ? searchLocations[0].ResponseLine
                    : at;

                var hunk = new PatchHunkDto(search, replacement, responseLine, anchor: null, endOfFile: false,
                    searchResponseLines: searchLocations.Select(location => location.ResponseLine), contextLines: null,
                    explicitSearchLocations: searchLocations, explicitReplacementLocations: replacementLocations);

                operations.Add(new PatchOperationDto(PatchOperationKindEnum.Update, path, number, responseLine, new[] { hunk }));
                if (operations.Count > PatchRules.MaxOperations)
                    throw PatchRules.Reject(
                        "Too many SEARCH/REPLACE blocks.");
            }

            if (operations.Count == 0)
                throw PatchRules.Reject(
                    "No Aider Explicit SEARCH/REPLACE blocks found.");

            return new ParsedPatchDto(PatchFormatEnum.AiderExplicit, summary, body, operations);
        }

        private static string ReadPath(string value, int block, int responseLine)
        {
            try
            {
                return PatchRules.Path(value);
            }
            catch (PatchRejectedException error)
            {
                throw new PatchRejectedException(error.Message,
                    new PatchDiagnosticDto(error.Diagnostic.Code, value, block, responseLine, column: 1));
            }
        }

        private static void SkipFraming(string[] lines, ref int at)
        {
            while (at < lines.Length && (lines[at].Length == 0 || PatchRules.IsFence(lines[at])))
                at++;
        }

        private static bool IsMarker(string line, string marker)
            => marker == "<<<<<<< SEARCH"
                ? AiderSyntax.IsSearch(line)
                : marker == "======="
                    ? AiderSyntax.IsDivider(line)
                    : AiderSyntax.IsReplace(line) || AiderSyntax.IsDivider(line);

        private static void Require(string[] lines, ref int at, string marker, string path, int block)
        {
            if (at == lines.Length || IsMarker(lines[at], marker) == false)
                throw PatchRules.Syntax(
                    "Expected " + marker + " on its own line.", path, block, at + 1,
                    at < lines.Length
                        ? lines[at]
                        : null, "incomplete-block");

            at++;
        }

        private static List<string> Section(
            string[] lines,
            ref int at,
            string endMarker,
            string section,
            string path,
            int block,
            List<PatchLineLocationDto> locations)
        {
            var start = at;
            while (at < lines.Length && IsMarker(lines[at], endMarker) == false)
                at++;

            if (at == lines.Length)
                throw PatchRules.Syntax(
                    "Incomplete " + section + ": expected " + endMarker + " after its JSON array.",
                    path, block, at, null, "incomplete-block");

            var json = string.Join("\n", lines.Skip(start).Take(at - start));
            at++;
            var lineStarts = new List<int> { 0 };
            for (var index = 0; index < json.Length; index++)
            {
                if (json[index] == '\n')
                    lineStarts.Add(index + 1);
            }

            byte[] bytes;

            try
            {
                bytes = new UTF8Encoding(false, true).GetBytes(json);
            }
            catch (EncoderFallbackException error)
            {
                throw EncodingFailure("Invalid Unicode in the encoded input.", json,
                    error.Index, start, path, block, section, null);
            }

            var reader = new Utf8JsonReader(bytes);
            var values = new List<string>();
            var consumedBytes = 0;
            var consumedCharacters = 0;

            try
            {
                if (reader.Read() == false || reader.TokenType != JsonTokenType.StartArray)
                    throw EncodingFailure("Expected a JSON array of source-line strings.", json, 0, start, path, block, section, 1);

                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndArray)
                    {
                        if (reader.Read())
                            throw EncodingFailure("Unexpected content after the JSON array.", json,
                                CharacterOffset(bytes, reader.TokenStartIndex), start, path, block, section, values.Count + 1);

                        return values;
                    }

                    consumedCharacters += Encoding.UTF8.GetCharCount(bytes, consumedBytes, (int)reader.TokenStartIndex - consumedBytes);
                    consumedBytes = (int)reader.TokenStartIndex;
                    var offset = consumedCharacters;
                    if (reader.TokenType != JsonTokenType.String)
                        throw EncodingFailure("Every array element must be a JSON string.", json, offset, start, path, block, section, values.Count + 1);

                    var value = reader.GetString()!;
                    if (value.IndexOfAny(new[] { '\r', '\n', '\v', '\f', '\x1c', '\x1d', '\x1e', '\x85', '\u2028', '\u2029' }) >= 0)
                        throw EncodingFailure("An element must contain one source line without a line separator.", json, offset, start, path, block, section, values.Count + 1);

                    var end = offset + Encoding.UTF8.GetCharCount(bytes, consumedBytes, (int)reader.BytesConsumed - consumedBytes);
                    var token = json.Substring(offset, Math.Min(120, end - offset));
                    var row = lineStarts.BinarySearch(offset);
                    if (row < 0)
                        row = ~row - 1;

                    locations.Add(new PatchLineLocationDto(start + row + 1, offset - lineStarts[row] + 1, values.Count + 1, token));
                    values.Add(value);
                }

                throw EncodingFailure("Incomplete JSON array.", json, json.Length, start, path, block, section, values.Count + 1);
            }
            catch (InvalidOperationException)
            {
                throw EncodingFailure("Invalid Unicode in a source-line string.", json,
                    CharacterOffset(bytes, reader.TokenStartIndex), start, path, block, section, values.Count + 1);
            }
            catch (JsonException error)
            {
                var row = (int)(error.LineNumber
                    ?? 0);

                var lineStart = 0;
                for (var index = 0; index < row && lineStart < json.Length; index++)
                {
                    var next = json.IndexOf('\n', lineStart);

                    lineStart = next < 0
                        ? json.Length
                        : next + 1;
                }

                var line = Encoding.UTF8.GetBytes(json.Substring(lineStart).Split('\n')[0]);

                var count = (int)Math.Min(error.BytePositionInLine
                    ?? 0, line.Length);

                var offset = lineStart + Encoding.UTF8.GetCharCount(line, 0, count);

                var reason = error.Message.Split('\n')[0];
                var coordinates = reason.IndexOf(" LineNumber:", StringComparison.Ordinal);
                if (coordinates >= 0)
                    reason = reason.Substring(0, coordinates);

                throw EncodingFailure("Invalid JSON line array: " + reason, json,
                    offset, start, path, block, section, values.Count + 1);
            }
        }

        private static int CharacterOffset(byte[] bytes, long offset)
            => Encoding.UTF8.GetCharCount(bytes, 0, (int)offset);

        private static PatchLineLocationDto Location(string json, int offset, int start, int element, string token)
        {
            var line = start + 1;
            var column = 1;
            for (var index = 0; index < offset; index++)
            {
                if (json[index] == '\n')
                {
                    line++;
                    column = 1;
                }
                else
                {
                    column++;
                }
            }

            return new PatchLineLocationDto(line, column, element, token);
        }

        private static PatchRejectedException EncodingFailure(
            string message, string json, int offset, int start, string path, int block, string section, int? element)
        {
            var excerpt = json.Substring(Math.Min(offset, json.Length), Math.Min(120, json.Length - Math.Min(offset, json.Length)));

            var location = Location(json, offset, start, element
                ?? 1, excerpt);

            var detail = JsonSerializer.Serialize(excerpt);

            return new PatchRejectedException(message + " " + section + (element.HasValue
                ? " element " + element
                : " section")
                + ". Received encoded input: " + detail + ".", new PatchDiagnosticDto(
                    "invalid-encoding", path, block, location.ResponseLine, column: location.Column, section: section, element: element));
        }
    }
}
