using System;
using System.Linq;
using Archive = GameStudio.History;

namespace GameStudio.Engine
{
    /// <summary>Converts stored History metadata into the entry shown to Engine clients.</summary>
    internal static class XmlHistoryMapper
    {
        internal static HistoryEntryDto Entry(Archive.HistoryMetadataDto row, long? sequence = null)
        {
            var state = row.State == "undone"
                ? HistoryStateEnum.Undone
                : row.State == "prepared"
                    ? HistoryStateEnum.Applying
                    : HistoryStateEnum.Applied;

            var agent = row.Agent == null
                ? null
                : new HistoryAgentDto(row.Agent.Name, row.Agent.Id, row.Agent.Url, row.Agent.IconSource);

            return new HistoryEntryDto(
                row.Id + ".xml", row.Id, row.Summary, row.Kind, Archive.HistoryXml.MetadataFingerprint(row),
                row.CapturedAt, row.CreatedAt, row.UndoneAt, row.RedoneAt, state,
                row.Operations.Select(op => new AppliedEditDto(op.Operation, op.Path, op.Description, op.Uid)),
                agent, row.SourceFormat, row.SourceFormatVersion, sequence);
        }

    }
}
