using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.App
{
    // Native-only metadata. The project proxy supplies a guarded path under its IO gate.
    /// <summary>Stores per-game agent bindings and Studio preferences separately from editable game content.</summary>
    internal static class ProjectStudioState
    {
        public static string PairId(string path, string agentId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
            if (Regex.IsMatch(agentId, "\\A[a-zA-Z0-9_-]{1,64}\\z") == false)
                throw new ArgumentException(
                    "A stable catalog agent ID is required.", nameof(agentId));

            var document = Read(path);
            var root = document.Root!.Element("Listeners")!;
            var pair = root.Elements("Agent").SingleOrDefault(item => (string?)item.Attribute("id") == agentId);
            if (pair != null)
                return "diff-" + (string)pair.Attribute("uid")!;

            var uid = Guid.NewGuid().ToString("N");
            root.Add(new XElement("Agent", new XAttribute("id", agentId), new XAttribute("uid", uid)));
            Write(path, document);

            return "diff-" + uid;
        }

        public static bool Contains(string path, string hash)
        {
            ValidateHash(hash);

            return Read(path).Root!.Element("Listeners")!.Elements("Applied").Any(item => (string?)item.Attribute("sha256") == hash);
        }

        public static void Record(string path, string hash)
        {
            ValidateHash(hash);
            var document = Read(path);
            if (document.Root!.Element("Listeners")!.Elements("Applied").Any(item => (string?)item.Attribute("sha256") == hash))
                return;

            document.Root!.Element("Listeners")!.Add(new XElement("Applied", new XAttribute("sha256", hash)));
            Write(path, document);
        }

        private static void ValidateHash(string hash)
        {
            ArgumentNullException.ThrowIfNull(hash);
            if (Regex.IsMatch(hash, "\\A[a-f0-9]{64}\\z") == false)
                throw new ArgumentException(
                    "A SHA-256 patch fingerprint is required.", nameof(hash));
        }

        public static string? LastAgent(string path)
        {
            var value = (string?)Read(path).Root!.Element("Preferences")?.Attribute("lastAgent");

            return value != null && Regex.IsMatch(value, "\\A[a-zA-Z0-9_-]{1,64}\\z")
                ? value
                : null;
        }

        public static void SaveLastAgent(string path, string agentId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
            if (Regex.IsMatch(agentId, "\\A[a-zA-Z0-9_-]{1,64}\\z") == false)
                throw new ArgumentException(
                    "A stable catalog agent ID is required.", nameof(agentId));

            SavePreference(path, "lastAgent", agentId);
        }

        public static void SaveResourceMode(string path, bool enabled)
            => SavePreference(path, "resourceMode", enabled
                ? "true"
                : "false");

        public static bool IncludeScreenshot(string path)
            => bool.TryParse((string?)Read(path).Root!.Element("Preferences")?.Attribute("includeScreenshot"), out var value) == false || value;

        public static void SaveIncludeScreenshot(string path, bool includeScreenshot)
            => SavePreference(path, "includeScreenshot", includeScreenshot
                ? "true"
                : "false");

        private static void SavePreference(string path, string name, string value)
        {
            var document = Read(path);
            var preferences = document.Root!.Element("Preferences");
            if (preferences == null)
            {
                preferences = new XElement("Preferences");
                document.Root.AddFirst(preferences);
            }
            if ((string?)preferences.Attribute(name) == value)
                return;

            preferences.SetAttributeValue(name, value);
            Write(path, document);
        }

        private static XDocument Read(string path)
        {
            if (File.Exists(path))
                return ReadCurrent(path);

            // Only missing state starts empty. An invalid existing file must survive for recovery.
            var document = new XDocument(new XElement("StudioState", new XAttribute("version", "1"),
                new XElement("Preferences"), new XElement("Listeners")));

            Write(path, document);
            var verified = ReadCurrent(path);
            if (XNode.DeepEquals(document.Root, verified.Root) == false)
                throw new InvalidDataException(
                    "The new Studio state could not be verified.");

            return verified;
        }

        private static XDocument ReadCurrent(string path)
        {
            var document = ReadXml(path);
            var root = document.Root;
            if (root?.Name != "StudioState" || (string?)root.Attribute("version") != "1"
                || root.Elements("Listeners").Count() != 1 || root.Elements("Preferences").Count() > 1)
                throw new InvalidDataException(
                    "Invalid Studio state; the existing file has been preserved.");

            ValidateListeners(root.Element("Listeners"));

            return document;
        }

        private static XDocument ReadXml(string path)
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, MaxCharactersInDocument = 16777216
            });

            return XDocument.Load(reader);
        }

        private static void ValidateListeners(XElement? root)
        {
            if (root?.Name != "Listeners"
                || root.Elements("Agent").Any(item => item.Attribute("id") is not { } id
                    || Regex.IsMatch(id.Value, "\\A[a-zA-Z0-9_-]{1,64}\\z") == false)
                || root.Elements("Agent").Any(item => Guid.TryParseExact((string?)item.Attribute("uid"), "N", out _) == false)
                || root.Elements("Agent").GroupBy(item => (string?)item.Attribute("id")).Any(group => group.Count() != 1)
                || root.Elements("Agent").GroupBy(item => (string?)item.Attribute("uid")).Any(group => group.Count() != 1)
                || root.Elements("Applied").Any(item => item.Attribute("sha256") is not { } hash
                    || Regex.IsMatch(hash.Value, "\\A[a-f0-9]{64}\\z") == false))
                throw new InvalidDataException(
                    "Invalid listener metadata; the existing file has been preserved.");
        }

        private static void Write(string path, XDocument document)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                {
                    var text = document.ToString();
                    if (text.Length > 16777216)
                        throw new InvalidDataException(
                            "Studio state exceeds its 16 MiB character limit.");

                    var bytes = new UTF8Encoding(false).GetBytes(text);
                    stream.Write(bytes);
                    stream.Flush(true);
                }

                File.Move(temporary, path, true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }
}
