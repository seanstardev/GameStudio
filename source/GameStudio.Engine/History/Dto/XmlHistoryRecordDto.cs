using System;
using System.Text.Json.Nodes;
using Archive = GameStudio.History;

namespace GameStudio.Engine
{
    internal sealed class XmlHistoryRecordDto
    {
        internal Archive.HistoryChangeDto Change { get; }
        internal HistoryEntryDto Entry { get; }
        internal string SourceText
            => Change.SourceText;
        internal JsonObject Extra { get; }

        internal XmlHistoryRecordDto(Archive.HistoryChangeDto change)
        {
            Change = change
                ?? throw new ArgumentNullException(nameof(change));

            Entry = XmlHistoryMapper.Entry(change.Metadata);
            var extras = change.CopyLegacyExtras();

            Extra = extras.Length == 0
                ? new JsonObject()
                : EngineJson.Object(System.Text.Encoding.UTF8.GetString(extras))["root"]?.AsObject()
                    ?? new JsonObject();
        }
    }
}
