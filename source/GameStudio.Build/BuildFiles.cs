using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace GameStudio.Build
{
    /// <summary>All build inputs are resolved from the source directory supplied by MSBuild.</summary>
    internal static class BuildFiles
    {
        private static readonly JsonSerializerOptions Compact = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        internal static readonly UTF8Encoding Utf8 = new(false, true);
        internal const string Content = "GameStudio.Content";
        internal const string BuildRoot = Content + "/Build";
        internal const string Shell = BuildRoot + "/Shell";
        internal const string Assets = "GameStudio.App/Assets";
        internal const string Engine = "GameStudio.Engine";
        internal const string Runtime = Engine + "/Container/Runtime";
        internal const string Explorer = "GameStudio.StudioExplorer";

        internal static string Read(string path)
            => Utf8.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");

        internal static string StudioVersion()
        {
            var value = Read("StudioVersion.txt").Trim();
            if (Version.TryParse(value, out var version) == false || version.Build < 0
                || version.Revision >= 0 || version.ToString() != value)
                throw new InvalidDataException("StudioVersion.txt must contain Major.Minor.Patch.");

            return value;
        }

        internal static string Hash(byte[] bytes)
            => Convert.ToHexStringLower(SHA256.HashData(bytes));

        internal static string Json(object value)
            => JsonSerializer.Serialize(value, Compact);

        // Only escape at the final HTML boundary. Nested scripts must retain their original text.
        internal static string Quote(object value)
            => Json(value).Replace("<", "\\u003c");

        internal static string Verified(string path, string hash)
        {
            var value = Read(path);
            if (Hash(Utf8.GetBytes(value)) != hash)
                throw new InvalidDataException("Unexpected dependency contents in " + path);

            return value;
        }

        internal static void Write(string path, string text)
            => Write(path, Utf8.GetBytes(text));

        internal static void Write(string path, byte[] bytes)
        {
            if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                return;

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + "." + Guid.NewGuid() + ".tmp";

            try
            {
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, path, true);
            }
            finally
            {
                File.Delete(temp);
            }
        }
    }
}
