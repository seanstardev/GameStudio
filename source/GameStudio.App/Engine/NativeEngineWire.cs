using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    // The game receives storage DTOs, never history or filesystem capabilities.
    /// <summary>Maps native records and storage results to the limited interface exposed to a game.</summary>
    internal static class NativeEngineWire
    {
        public static JsonElement? Record(GameRecordDto? record)
        {
            if (record == null)
                return null;

            using var document = JsonDocument.Parse(record.EnvelopeJson, new JsonDocumentOptions { MaxDepth = 128 });

            return document.RootElement.Clone();
        }

        public static async Task<object?> StorageAsync(NativeProjectEngine engine, StorageRequestDto request, bool canSave, bool changesAtRisk,
            bool editorMode = false, Action? onDataCommitted = null)
        {
            ArgumentNullException.ThrowIfNull(engine);
            ArgumentNullException.ThrowIfNull(request);

            var status = new { version = 1, canSave = canSave && editorMode, changesAtRisk };

            switch (request.Action)
            {
                case "ready":
                    var initial = await engine.PrivateRecords.ReadInitialAsync(request.UserKey
                        ?? "slot-1").ConfigureAwait(false);

                    return new
                    {
                        available = true, records = initial.Records.Select(Record).ToArray(),
                        deferred = initial.Deferred.Select(item => new { kind = item.Kind, key = item.Key }).ToArray(),
                        capabilities = new { kinds = new[] { "data", "user" }, maxRecordBytes = 2 * 1024 * 1024, historyKinds = new[] { "data" } },
                        status
                    };
                case "authoring-status":
                    return status;
                case "read":
                    if (request.Kind == "data" && await engine.Session.RecoverAuthoredPublicationAsync().ConfigureAwait(false))
                    {
                        engine.QueueAfterCommit();
                        await engine.FollowUpCompletion.ConfigureAwait(false);
                    }

                    var record = request.Kind == "data"
                        ? (await engine.Session.ReadAuthoredAsync().ConfigureAwait(false)).FirstOrDefault(item => item.Key == request.Key)
                        : await engine.PrivateRecords.ReadAsync(request.Kind!, request.Key!).ConfigureAwait(false);

                    return Record(record);
                case "list":
                    var records = request.Kind == "data"
                        ? await engine.Session.ReadAuthoredAsync().ConfigureAwait(false)
                        : await engine.PrivateRecords.ListAsync(request.Kind!).ConfigureAwait(false);

                    return records.Select(item => new { kind = item.Kind, key = item.Key, revision = item.Revision, updatedAt = item.UpdatedAt }).ToArray();
                case "save":
                case "delete":
                    if (canSave == false)
                        throw new InvalidOperationException(
                            "The game is closing or replacing its source; no new save was started.");
                    if (request.Kind == "data")
                    {
                        if (editorMode == false)
                            throw new UnauthorizedAccessException(
                                "Data can only be saved in Editor mode.");

                        var authored = await engine.Session.WriteAuthoredAsync(request.Key!, request.PayloadJson,
                            request.ExpectedRevision, request.Action == "delete").ConfigureAwait(false);

                        if (authored.Saved)
                        {
                            onDataCommitted?.Invoke();
                            engine.QueueAfterCommit();
                            await engine.FollowUpCompletion.ConfigureAwait(false);
                        }

                        return new { revision = authored.Record?.Revision, deleted = authored.Deleted, saved = authored.Saved, record = Record(authored.Record) };
                    }

                    var written = await engine.PrivateRecords.WriteAsync(request.Kind!, request.Key!, request.PayloadJson,
                        request.ExpectedRevision, request.Action == "delete").ConfigureAwait(false);

                    engine.NotifyUserSavesChanged();

                    return new { revision = written.Record?.Revision, deleted = written.Deleted, record = Record(written.Record) };
                case "discard":
                    return new { reloading = true };
                default:
                    throw new InvalidOperationException(
                        "Unsupported storage request.");
            }
        }
    }
}
