using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GameStudio.Engine
{
    /// <summary>Reads and publishes authored data documents inside a game.</summary>
    public static class AuthoredDocumentStore
    {
        public static GameRecordDto? Read(GameContainerDto container, string key)
        {
            if (container == null)
                throw new ArgumentNullException(nameof(container));

            var path = RecordValidation.Path("data", key);

            var identity = ValidationIdentity.Text("authored-data-records/data-user-v1", container.CatalogJson);

            if (ValidationReuse.DataRecords.Find(identity) is { } known && known.Input == container.CatalogJson)
                return known.Value.FirstOrDefault(record => record.Key == key);

            return ReadCore(container, key, path);
        }

        public static IReadOnlyList<GameRecordDto> List(GameContainerDto container)
        {
            if (container == null)
                throw new ArgumentNullException(nameof(container));

            var input = container.CatalogJson;
            var identity = ValidationIdentity.Text("authored-data-records/data-user-v1", input);

            if (ValidationReuse.DataRecords.Find(identity) is { } known && known.Input == input)
                return known.Value;

            var entries = container.Resources.Where(resource => resource.Path.StartsWith("data/", StringComparison.Ordinal))
                .Select(resource => (Key: Key(resource.Path), Uid: (string?)resource.Uid, Text: JsonSource(resource)))
                .OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();

            if (entries.Length > 256)
                throw new InvalidDataException(
                    "Too many authored documents.");

            var records = RecordReader.ReadMany("data", entries, default);

            var bytes = 512L + input.Length * 2L + records.Sum(record =>
                256L + (record.PayloadJson.Length + record.EnvelopeJson.Length) * 2L);

            ValidationReuse.DataRecords.Store(identity, new VerifiedTextDto<IReadOnlyList<GameRecordDto>>(input, records), bytes);

            return records;
        }

        internal static PatchPlanDto Publish(GameContainerDto container, string key, string path,
            string uid, string? text, GameRecordDto? result, string? baseRevision, System.Threading.CancellationToken cancellation)
        {
            var (html, updated) = ContainerCodec.PublishData(container, path, uid, text, result, baseRevision, cancellation);

            var summary = result == null
                ? "Delete data document: " + key
                : "Save data document: " + key;

            var operation = result == null
                ? "delete"
                : baseRevision == null
                    ? "add"
                    : "modify";

            return new PatchPlanDto(html, summary, updated, new[] { new AppliedEditDto(operation, path, summary, uid) });
        }

        private static GameRecordDto? ReadCore(GameContainerDto container, string key, string path)
        {
            var entry = container.Resources.FirstOrDefault(resource => resource.Path == path);

            if (entry == null)
                return null;
            return RecordReader.Read("data", key, entry.Uid, JsonSource(entry));
        }

        private static string JsonSource(GameResourceDto entry)
        {
            if (entry.MediaType != "application/json")
                throw new InvalidDataException(
                    "Authored document must be JSON: " + entry.Path);

            return entry.Text;
        }

        private static string Key(string path)
        {
            if (path.EndsWith(".json", StringComparison.Ordinal) == false)
                throw new InvalidDataException(
                    "Invalid authored resource path.");

            var key = path.Substring("data/".Length, path.Length - "data/".Length - 5);

            if (RecordValidation.Path("data", key) != path)
                throw new InvalidDataException(
                    "Invalid authored resource path.");

            return key;
        }
    }
}
