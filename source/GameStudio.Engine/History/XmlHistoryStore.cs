using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Archive = GameStudio.History;

namespace GameStudio.Engine
{
    /// <summary>Connects project changes and history navigation to the XML journal.</summary>
    internal sealed class XmlHistoryStore
    {
        private readonly IProjectStorage _storage;
        private readonly IEngineClock _clock;
        private readonly string _gameId;
        private readonly Archive.HistoryWorkingSet _workingSet = new();
        private readonly ConditionalWeakTable<Archive.HistoryMetadataDto, HistoryEntryDto> _entries = new();
        private readonly ConditionalWeakTable<HistoryEntryDto, string> _patchHashes = new();

        internal void Invalidate()
            => _workingSet.Invalidate();

        internal XmlHistoryStore(IProjectStorage storage, IEngineClock clock, string gameId)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));

            _clock = clock
                ?? throw new ArgumentNullException(nameof(clock));

            _gameId = gameId
                ?? throw new ArgumentNullException(nameof(gameId));
        }

        internal Task<IReadOnlyList<HistoryEntryDto>> ListAsync(IProjectMutation mutation, CancellationToken cancellation, string? expected = null)
            => Task.Run<IReadOnlyList<HistoryEntryDto>>(() =>
            {
                var overview = Session(mutation, cancellation).ReadOverview(cancellation);
                if (expected != null && expected != overview.Position.CurrentSha256)
                    throw new InvalidDataException("The game differs from its last save.");

                var rows = overview.Entries;

                return Array.AsReadOnly(rows.Select((row, index) => _entries.GetValue(row, item => XmlHistoryMapper.Entry(item, rows.Count - index))).ToArray());
            }, cancellation);

        internal Task<XmlHistoryRecordDto?> ReadAsync(IProjectMutation mutation, string name, CancellationToken cancellation)
        {
            Name(name);

            return Task.Run(() =>
            {
                try
                {
                    return new XmlHistoryRecordDto(Session(mutation, cancellation).ReadChange(Id(name), cancellation));
                }
                catch (FileNotFoundException)
                {
                    return null;
                }
            }, cancellation);
        }

        internal Task<Archive.HistoryImagesDto> ImagesAsync(IProjectMutation mutation, string name, CancellationToken cancellation)
        {
            Name(name);

            return Task.Run(() => Session(mutation, cancellation).ReadImagesFromBaseline(Id(name), cancellation), cancellation);
        }

        internal Task<HistoryEntryDto> CommitAsync(
            IProjectMutation mutation, PreparedProjectChange prepared, CancellationToken cancellation)
            => Task.Run(() =>
            {
                var session = Session(mutation, cancellation);
                using (var lease = new EngineHistoryStorage(_storage, mutation, cancellation, _gameId).Acquire(cancellation))
                using (var input = lease.OpenRead("state/applied/" + prepared.DiffId + ".xml"))
                {
                    if (input != null)
                    {
                        var existing = Archive.HistoryXml.Read(input);

                        if (existing.Metadata.State != "prepared"
                            || ContentIdentity.EditHash(existing.SourceText) != ContentIdentity.EditHash(prepared.Body!)
                            || existing.Metadata.Before.Sha256 != ContentIdentity.Hash(prepared.Before)
                            || existing.Metadata.After.Sha256 != ContentIdentity.Hash(prepared.Patch!.CopyHtml()))
                            throw new InvalidDataException(
                                "Retried history does not match its original prepared change.");

                        input.Dispose();
                        lease.Dispose();

                        if (prepared.HistoryPlan != null)
                        {
                            prepared.HistoryPlan.Commit(existing, _clock.UtcNow, cancellation);

                            return XmlHistoryMapper.Entry(existing.Metadata);
                        }

                        session.Commit(existing, _clock.UtcNow, cancellation);

                        return XmlHistoryMapper.Entry(session.ReadChange(existing.Metadata.Id, cancellation).Metadata);
                    }
                }

                var overview = prepared.HistoryPlan?.Overview
                    ?? session.ReadOverview(cancellation);

                var position = overview.Position;
                var history = overview.Entries;
                var plan = prepared.Patch!;
                var now = _clock.UtcNow;
                var capture = now.ToUnixTimeMilliseconds();

                foreach (var entry in history)
                    capture = Math.Max(capture, entry.CapturedAt.ToUnixTimeMilliseconds() + 1);

                var format = prepared.HistoryKind != "regular"
                    ? "none"
                    : plan.SourceFormat == PatchFormatEnum.Aider
                        ? "aider"
                        : plan.SourceFormat == PatchFormatEnum.AiderExplicit
                            ? "aider-explicit"
                        : plan.SourceFormat == PatchFormatEnum.V4a
                            ? "v4a"
                            : "unknown";

                var agent = prepared.Agent == null
                    ? null
                    : new Archive.HistoryAgentDto(prepared.Agent.Name, prepared.Agent.Id, prepared.Agent.Url, prepared.Agent.IconSource);

                var operations = plan.Operations.Select(op => new Archive.HistoryOperationDto(op.Operation, op.Path, op.Description, op.Uid)).ToArray();

                var metadata = new Archive.HistoryMetadataDto(
                    prepared.DiffId!, _gameId, position.CursorId, plan.Summary, prepared.HistoryKind, format,
                    now, DateTimeOffset.FromUnixTimeMilliseconds(capture), Archive.ImageIdentityDto.From(prepared.Before),
                    Archive.ImageIdentityDto.From(plan.CopyHtml()), operations, agent, prepared.DocumentKey);

                var source = prepared.Body!;

                if (prepared.HistoryKind != "regular")
                {
                    var payload = new JsonObject
                    {
                        ["format"] = "scg.history/v2", ["diffId"] = prepared.DiffId, ["summary"] = plan.Summary,
                        ["historyKind"] = prepared.HistoryKind, ["documentKey"] = prepared.DocumentKey,
                        ["operations"] = new JsonArray(plan.Operations.Select(op => (JsonNode)new JsonObject
                        {
                            ["op"] = op.Operation, ["path"] = op.Path, ["description"] = op.Description, ["uid"] = op.Uid
                        }).ToArray())
                    };

                    source = payload.ToJsonString(EngineJson.Compact);
                }

                var generated = Archive.HistoryChangeDto.Create(metadata, Encoding.UTF8.GetBytes(source), prepared.Before, plan.CopyHtml());
                var record = generated;

                if (prepared.HistoryPlan != null)
                {
                    prepared.HistoryPlan.Commit(record, now, cancellation);

                    return XmlHistoryMapper.Entry(metadata);
                }

                session.Commit(record, now, cancellation);

                return XmlHistoryMapper.Entry(session.ReadChange(metadata.Id, cancellation).Metadata);
            }, cancellation);

        internal Task ChangeStepAsync(IProjectMutation mutation, string name, bool undo, CancellationToken cancellation)
        {
            Name(name);

            return Task.Run(() =>
            {
                var session = Session(mutation, cancellation);
                var time = _clock.UtcNow.ToUnixTimeMilliseconds();

                foreach (var entry in session.List(cancellation))
                {
                    if (entry.UndoneAt.HasValue)
                        time = Math.Max(time, entry.UndoneAt.Value.ToUnixTimeMilliseconds() + 1);
                    if (entry.RedoneAt.HasValue)
                        time = Math.Max(time, entry.RedoneAt.Value.ToUnixTimeMilliseconds() + 1);
                }

                if (undo)
                    session.UndoThrough(Id(name), DateTimeOffset.FromUnixTimeMilliseconds(time), cancellation);
                else
                    session.RedoThrough(Id(name), DateTimeOffset.FromUnixTimeMilliseconds(time), cancellation);
            }, cancellation);
        }

        internal Task<bool> ConfirmAsync(IProjectMutation mutation, string name, ProjectChangeKindEnum kind)
        {
            var operation = kind == ProjectChangeKindEnum.Undo
                ? "undo"
                : kind == ProjectChangeKindEnum.Redo
                    ? "redo"
                    : "commit";

            return Task.Run(() => Session(mutation, CancellationToken.None).ConfirmTransition(Id(name), operation));
        }

        internal Task<bool> RecoverAsync(IProjectMutation mutation, CancellationToken cancellation)
            => Task.Run(() => Session(mutation, cancellation).Recover(cancellation), cancellation);

        // A receipt write can fail after publication. Remember only the fallback hash of each immutable patch row.
        internal Task<string?> FindPatchAsync(IProjectMutation mutation, IReadOnlyList<HistoryEntryDto> history, string hash,
            CancellationToken cancellation)
            => Task.Run(() =>
            {
                var session = Session(mutation, cancellation);
                foreach (var entry in history)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (entry.Kind != "regular" || (entry.State != HistoryStateEnum.Applied && entry.State != HistoryStateEnum.Undone))
                        continue;

                    var identity = _patchHashes.GetValue(entry, row =>
                        ContentIdentity.EditHash(session.ReadChange(Id(row.Name), cancellation).SourceText));

                    if (identity == hash)
                        return entry.Name;
                }

                return null;
            }, cancellation);

        internal Archive.HistorySession Session(IProjectMutation mutation, CancellationToken cancellation)
            => new Archive.HistorySession(new EngineHistoryStorage(_storage, mutation, cancellation, _gameId), _workingSet);

        internal static void Name(string name)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            if (Regex.IsMatch(name, "\\Adiff-[A-Za-z0-9_-]+\\.xml\\z", RegexOptions.CultureInvariant) == false)
                throw new ArgumentException(
                    "A scoped XML history filename is required.", nameof(name));
        }

        internal static string Id(string name)
        {
            Name(name);

            return name.Substring(0, name.Length - 4);
        }
    }
}
