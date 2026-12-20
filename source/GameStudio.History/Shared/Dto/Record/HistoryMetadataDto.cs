using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.History
{
    public sealed class HistoryMetadataDto
    {
        public string Id { get; }
        public string GameId { get; }
        public string? ParentId { get; }
        public string? CheckpointId { get; }
        public string Summary { get; }
        public string Kind { get; }
        public string? DocumentKey { get; }
        public string SourceFormat { get; }
        public string? SourceFormatVersion { get; }
        public DateTimeOffset? CreatedAt { get; }
        public DateTimeOffset CapturedAt { get; }
        public HistoryAgentDto? Agent { get; }
        public string State { get; }
        public DateTimeOffset? UndoneAt { get; }
        public DateTimeOffset? RedoneAt { get; }
        public IReadOnlyList<HistoryOperationDto> Operations { get; }
        public ImageIdentityDto Before { get; }
        public ImageIdentityDto After { get; }

        public HistoryMetadataDto(
            string id,
            string gameId,
            string? parentId,
            string summary,
            string kind,
            string sourceFormat,
            DateTimeOffset? createdAt,
            DateTimeOffset capturedAt,
            ImageIdentityDto before,
            ImageIdentityDto after,
            IEnumerable<HistoryOperationDto> operations,
            HistoryAgentDto? agent = null,
            string? documentKey = null,
            string? sourceFormatVersion = null,
            string state = "prepared",
            DateTimeOffset? undoneAt = null,
            DateTimeOffset? redoneAt = null)
        {
            if (state != "prepared" && state != "applied" && state != "undone")
                throw new ArgumentException(
                    "Invalid history state.", nameof(state));

            State = state;
            UndoneAt = undoneAt?.ToUniversalTime();
            RedoneAt = redoneAt?.ToUniversalTime();
            Id = HistoryIdentity.Identifier(id, nameof(id));
            GameId = HistoryIdentity.Identifier(gameId, nameof(gameId));

            ParentId = parentId == null
                ? null
                : HistoryIdentity.Identifier(parentId, nameof(parentId));

            if (Id == ParentId)
                throw new ArgumentException(
                    "A history record cannot be its own parent.", nameof(parentId));

            Summary = HistoryIdentity.Required(summary, nameof(summary));
            Kind = HistoryIdentity.Required(kind, nameof(kind), 64);
            SourceFormat = HistoryIdentity.Identifier(sourceFormat, nameof(sourceFormat));
            SourceFormatVersion = sourceFormatVersion;
            CreatedAt = createdAt?.ToUniversalTime();
            CapturedAt = capturedAt.ToUniversalTime();

            Before = before
                ?? throw new ArgumentNullException(nameof(before));

            After = after
                ?? throw new ArgumentNullException(nameof(after));

            if (operations == null)
                throw new ArgumentNullException(nameof(operations));

            var copy = operations.ToArray();

            if (copy.Length > 4096 || copy.Any(item => item == null))
                throw new ArgumentException(
                    "History operations are invalid or excessive.", nameof(operations));

            Operations = Array.AsReadOnly(copy);
            Agent = agent;
            DocumentKey = documentKey;
        }

        private HistoryMetadataDto(HistoryMetadataDto source, string checkpointId)
            : this(source.Id, source.GameId, source.ParentId, source.Summary, source.Kind, source.SourceFormat,
                source.CreatedAt, source.CapturedAt, source.Before, source.After, source.Operations, source.Agent,
                source.DocumentKey, source.SourceFormatVersion, source.State, source.UndoneAt, source.RedoneAt)
        {
            CheckpointId = checkpointId;
        }

        public HistoryMetadataDto WithCheckpointId(string checkpointId)
        {
            var identity = HistoryIdentity.Identifier(checkpointId, nameof(checkpointId));
            if (CheckpointId == identity)
                return this;

            return new HistoryMetadataDto(this, identity);
        }

        internal HistoryMetadataDto WithStatus(string operation, DateTimeOffset time)
        {
            var state = operation == "undo"
                ? "undone"
                : "applied";

            var undone = operation == "undo"
                ? time
                : UndoneAt;

            var redone = operation == "redo"
                ? time
                : RedoneAt;

            var updated = new HistoryMetadataDto(
                Id, GameId, ParentId, Summary, Kind, SourceFormat, CreatedAt, CapturedAt,
                Before, After, Operations, Agent, DocumentKey, SourceFormatVersion, state, undone, redone);

            return CheckpointId == null
                ? updated
                : updated.WithCheckpointId(CheckpointId);
        }
    }
}
