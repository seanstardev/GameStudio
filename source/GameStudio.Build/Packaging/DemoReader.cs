using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using static GameStudio.Build.BuildFiles;

namespace GameStudio.Build
{
    /// <summary>Consults Engine's checkpoint reader only when the author has candidate releases.</summary>
    internal sealed class DemoReader : IDisposable
    {
        private DirectoryInfo? _temp;

        internal ReleaseDto[] Read(string games)
        {
            var candidates = ContentPackage.Children(games).Where(project =>
                ContentPackage.Children(Path.Combine(project, "checkpoint")).Any(folder =>
                    Regex.IsMatch(Path.GetFileName(folder), @"^\d+-checkpoint-(alpha|beta)-") == false)).ToArray();

            if (candidates.Length == 0)
                return [];

            // A normal Engine reference would create a cycle. Build the existing reader once in isolation.
            if (_temp == null)
            {
                _temp = Directory.CreateTempSubdirectory("gs-release-reader-");
                Run("", "build", BuildRoot + "/ReleaseDemos.cs", "--artifacts-path", _temp.FullName,
                    "-c", "Release", "-o", Path.Combine(_temp.FullName, "out"));
            }

            var json = Run(Json(candidates), Path.Combine(_temp.FullName, "out", "ReleaseDemos.dll"));

            return JsonSerializer.Deserialize<ReleaseDto[]>(json, JsonSerializerOptions.Web)!;
        }

        private static string Run(string input, params string[] arguments)
        {
            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = Utf8,
                StandardOutputEncoding = Utf8
            };

            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(input);
            process.StandardInput.Close();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new InvalidDataException(output.Result + errors.Result);

            return output.Result;
        }

        internal byte[] Game(byte[] bytes)
        {
            var match = Regex.Match(Utf8.GetString(bytes), "<script type=\"application/json\" id=\"gamestudio-bundle\">([^<]+)</script>");
            if (match.Success == false)
                throw new InvalidDataException("Missing demo catalogue.");

            using var header = JsonDocument.Parse(match.Groups[1].Value);
            var root = header.RootElement;
            if (root.TryGetProperty("format", out var format) && format.GetString() == "gamestudio.single-file/v1")
            {
                // Older readable releases use Engine's lossless archive writer. Never rewrite the checkpoint.
                var output = Run(Convert.ToBase64String(bytes), Path.Combine(_temp!.FullName, "out", "ReleaseDemos.dll"), "--pack");

                return Convert.FromBase64String(output);
            }

            var length = root.GetProperty("decodedBytes").GetInt32();
            if (root.GetProperty("encoding").GetString() != "gzip-base64/v1" || root.EnumerateObject().Count() != 3
                || length <= 0 || length > 64 * 1024 * 1024)
                throw new InvalidDataException("Invalid demo archive.");

            var data = root.GetProperty("payload").GetBytesFromBase64();
            if (Convert.ToBase64String(data) != root.GetProperty("payload").GetString())
                throw new InvalidDataException("Invalid demo encoding.");

            using var stream = new MemoryStream(data);
            using var gzip = new GZipStream(stream, CompressionMode.Decompress);
            var decoded = new byte[length];
            gzip.ReadExactly(decoded);
            using var catalog = JsonDocument.Parse(decoded);
            if (gzip.ReadByte() != -1 || catalog.RootElement.GetProperty("format").GetString() != "gamestudio.single-file/v1")
                throw new InvalidDataException("Invalid demo catalogue.");

            return bytes;
        }

        public void Dispose()
            => _temp?.Delete(true);
    }
}
