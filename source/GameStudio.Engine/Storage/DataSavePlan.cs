using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Prepares the authored record and corresponding project patch together.</summary>
    internal static class DataSavePlan
    {
        internal static async Task<(PatchPlanDto? Plan, GameRecordDto? Record)> PrepareAsync(
            IDataSavePlanner? planner, GameContainerDto container, string key, string? payload,
            string? expected, IEngineIdentitySource identities, CancellationToken cancellation)
        {
            if (container == null)
                throw new ArgumentNullException(nameof(container));
            if (identities == null)
                throw new ArgumentNullException(nameof(identities));
            if (planner == null)
                throw new IOException(
                    "Data saving is unavailable. No changes were written.");

            var path = RecordValidation.Path("data", key);
            var resource = container.Resources.SingleOrDefault(item => item.Path == path);
            var current = AuthoredDocumentStore.Read(container, key);
            var count = container.Resources.Count(item => item.Path.StartsWith("data/", StringComparison.Ordinal));

            var id = resource == null && payload != null
                ? identities.NewId()
                : null;

            var request = new DataSaveRequestDto(key, expected, resource?.Uid, resource?.Text, payload, id, count);
            var response = await planner.PlanDataAsync(request, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();

            return Verify(container, request, current, path, response, cancellation);
        }

        private static (PatchPlanDto?, GameRecordDto?) Verify(GameContainerDto container,
            DataSaveRequestDto request, GameRecordDto? current, string path, string response, CancellationToken cancellation)
        {
            if (string.IsNullOrEmpty(response))
                throw Invalid();

            try
            {
                using var document = JsonDocument.Parse(response, new JsonDocumentOptions { MaxDepth = 2, AllowDuplicateProperties = false });
                var plan = document.RootElement;
                var action = plan.GetProperty("action").GetString();

                if (action == "conflict" && request.ExpectedRevision != current?.Revision
                    && plan.GetProperty("currentRevision").GetString() == current?.Revision)
                    throw new RecordConflictException(current?.Revision);

                if (action == "quota")
                    throw new InvalidDataException(
                        "The Data save exceeds the storage limit.");
                if (action == "invalid-payload")
                    throw new JsonException(
                        "The Data payload is invalid.");

                if (request.ExpectedRevision != current?.Revision || plan.GetProperty("path").GetString() != path
                    || plan.GetProperty("baseRevision").GetString() != current?.Revision)
                    throw Invalid();

                var text = plan.GetProperty("text").GetString();
                var revision = plan.GetProperty("revision").GetString();

                if (request.Payload == null)
                {
                    if (text != null || revision != null)
                        throw Invalid();
                    if (action == "unchanged" && current == null)
                        return (null, null);
                    if (action != "delete" || current == null)
                        throw Invalid();

                    return (AuthoredDocumentStore.Publish(container, request.Key, path, request.CurrentUid!, null, null, current.Revision, cancellation), null);
                }

                var uid = request.CurrentUid
                    ?? "uid_authored_" + request.Id;

                if (text == null || action is not ("put" or "unchanged"))
                    throw Invalid();

                var record = RecordReader.Read("data", request.Key, uid, text, request.Payload, cancellation);
                if (record.Revision != revision)
                    throw Invalid();
                if (action == "unchanged" && current != null && text == request.CurrentText && revision == current.Revision)
                    return (null, current);
                if (action != "put" || record.PayloadJson == current?.PayloadJson)
                    throw Invalid();

                return (AuthoredDocumentStore.Publish(container, request.Key, path, uid, text, record, current?.Revision, cancellation), record);
            }
            catch (RecordConflictException)
            {
                throw;
            }
            catch (Exception error) when (error is InvalidOperationException or System.Collections.Generic.KeyNotFoundException)
            {
                throw Invalid();
            }
        }

        private static InvalidDataException Invalid()
            => new InvalidDataException(
                "Studio could not verify the Data save plan. No changes were written.");
    }
}
