using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Decodes stored game records for individual reads and listings.</summary>
    internal static class RecordReader
    {
        internal static GameRecordDto Read(string kind, string key, string? uid, string text,
            string? submitted = null, CancellationToken cancellation = default)
            => ReadMany(kind, new[] { (key, uid, text) }, cancellation, submitted).Single();

        internal static IReadOnlyList<GameRecordDto> ReadMany(string kind,
            IEnumerable<(string Key, string? Uid, string Text)> entries, CancellationToken cancellation, string? submitted = null)
        {
            if (entries == null)
                throw new ArgumentNullException(nameof(entries));

            var records = new List<GameRecordDto>();
            var batch = new List<(string Key, string? Uid, string Text)>();
            var length = 0;

            foreach (var item in entries)
            {
                cancellation.ThrowIfCancellationRequested();
                RecordValidation.Path(kind, item.Key);
                if (batch.Count != 0 && length + item.Text.Length > RecordValidation.MaximumRecordBytes)
                {
                    Append();
                    batch.Clear();
                    length = 0;
                }

                batch.Add(item);
                length += item.Text.Length;
            }

            if (batch.Count != 0)
                Append();

            return records.AsReadOnly();

            void Append()
            {
                var rows = batch.Select(item => new { key = item.Key, uid = item.Uid, text = item.Text });
                var input = JsonSerializer.Serialize(new { kind, rows, submitted }, EngineJson.Compact);
                var output = ContainerCodec.Transform("records", input, cancellation);
                using var document = JsonDocument.Parse(output);
                var results = document.RootElement;
                if (results.GetArrayLength() != batch.Count)
                    throw new InvalidDataException(
                        "The record count changed during inspection.");

                for (var i = 0; i < batch.Count; i++)
                {
                    var item = batch[i];
                    var result = results[i];
                    if (result.GetProperty("key").GetString() != item.Key)
                        throw new InvalidDataException(
                            "The record key changed during inspection.");

                    var updated = result.GetProperty("updated");

                    DateTimeOffset? timestamp = updated.ValueKind == JsonValueKind.Null
                        ? null
                        : DateTimeOffset.FromUnixTimeMilliseconds(updated.GetInt64());

                    // Keep exact disk identity for reset, even if two JSON values normalise identically.
                    var hash = kind == "user"
                        ? ContentIdentity.Hash(Encoding.UTF8.GetBytes(item.Text))
                        : null;

                    records.Add(new GameRecordDto(kind, item.Key, result.GetProperty("revision").GetString()!,
                        timestamp, result.GetProperty("payload").GetString()!, result.GetProperty("envelope").GetString()!,
                        result.GetProperty("size").GetInt32(), hash));
                }
            }
        }
    }
}
