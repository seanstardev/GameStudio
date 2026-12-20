using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace GameStudio.Engine
{
    // The planner supplies the file bytes. The Host binds its answer to this
    // operation and never uses a returned path as a filesystem destination.
    /// <summary>Verifies the planned player save before publication.</summary>
    internal static class UserSavePlan
    {
        internal static (GameRecordDto? Record, byte[]? Bytes) Verify(
            UserSaveRequestDto request, string response, string path, string? currentRevision)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (path == null)
                throw new ArgumentNullException(nameof(path));
            if (string.IsNullOrEmpty(response))
                throw Invalid();

            try
            {
                using var document = JsonDocument.Parse(response, new JsonDocumentOptions { MaxDepth = 2, AllowDuplicateProperties = false });
                var plan = document.RootElement;
                var action = plan.GetProperty("action").GetString();

                if (action == "conflict" && request.ExpectedRevision != currentRevision
                    && plan.GetProperty("currentRevision").GetString() == currentRevision)
                    throw new RecordConflictException(currentRevision);

                if (action == "quota")
                    throw new InvalidDataException(
                        "The User save exceeds the storage limit.");
                if (action == "invalid-payload")
                    throw new InvalidDataException(
                        "The User save payload is invalid.");

                if (request.ExpectedRevision != currentRevision || plan.GetProperty("path").GetString() != path
                    || plan.GetProperty("baseRevision").GetString() != currentRevision)
                    throw Invalid();

                var text = plan.GetProperty("text").GetString();
                var revision = plan.GetProperty("revision").GetString();

                if (request.Payload == null)
                {
                    var expected = currentRevision == null
                        ? "unchanged"
                        : "delete";

                    if (action != expected || text != null || revision != null)
                        throw Invalid();

                    return (null, null);
                }

                if (action != "put" || text == null || revision == null || revision != request.Id || revision == currentRevision)
                    throw Invalid();

                var bytes = Encoding.UTF8.GetBytes(text);
                if (request.OtherBytes + bytes.Length > ContainerCodec.MaximumBytes || (currentRevision == null && request.Count >= 256))
                    throw Invalid();

                var record = PrivateRecordStore.Parse("user", request.Key, bytes, request.Payload);
                if (record.Revision != revision || record.UpdatedAt != DateTimeOffset.Parse(request.UpdatedAt!, System.Globalization.CultureInfo.InvariantCulture))
                    throw Invalid();

                return (record, bytes);
            }
            catch (RecordConflictException)
            {
                throw;
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException or System.Collections.Generic.KeyNotFoundException)
            {
                throw Invalid();
            }
        }

        private static InvalidDataException Invalid()
            => new InvalidDataException(
                "Studio could not verify the User save plan. Progress was not changed.");
    }
}
