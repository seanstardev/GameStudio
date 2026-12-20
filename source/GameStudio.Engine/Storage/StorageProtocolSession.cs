using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Tracks frame generations and request receipts so a late reply cannot acknowledge a newer session.</summary>
    public sealed class StorageProtocolSession
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, string?> _receipts = new(StringComparer.Ordinal);
        private string? _sessionId;
        private long _generation;

        /// <summary>Starts a new frame generation and drops receipts belonging to the previous one.</summary>
        public void Launch(string sessionId)
        {
            if (sessionId == null)
                throw new ArgumentNullException(nameof(sessionId));
            if (string.IsNullOrWhiteSpace(sessionId))
                throw new ArgumentException(
                    "A frame session ID is required.", nameof(sessionId));

            lock (_gate)
            {
                _sessionId = sessionId;
                _generation++;
                _receipts.Clear();
            }
        }

        /// <summary>Invalidates requests and replies associated with the closing frame.</summary>
        public void End()
        {
            lock (_gate)
            {
                _sessionId = null;
                _generation++;
                _receipts.Clear();
            }
        }

        /// <summary>Parses a request off the calling thread and returns null if the frame changed during parsing.</summary>
        public Task<StorageRequestContextDto?> AcceptAsync(string json, CancellationToken cancellation = default)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));

            string? session;
            long generation;

            lock (_gate)
            {
                session = _sessionId;
                generation = _generation;
            }

            if (session == null)
                return Task.FromResult<StorageRequestContextDto?>(null);

            return Task.Run(() =>
            {
                var request = StorageRequestPolicy.Parse(json, session);

                lock (_gate)
                {
                    if (request == null || _sessionId != session || _generation != generation)
                        return null;

                    return new StorageRequestContextDto(this, generation, session, request);
                }
            }, cancellation);
        }

        /// <summary>Decides whether to execute a request, wait for a pending mutation or replay a completed reply.</summary>
        public StorageAdmissionDto Begin(StorageRequestContextDto context)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            lock (_gate)
            {
                if (Current(context) == false)
                    return new StorageAdmissionDto(StorageAdmissionEnum.Stale);
                if (context.Request.Receipt == false || (context.Request.Action != "save" && context.Request.Action != "delete"))
                    return new StorageAdmissionDto(StorageAdmissionEnum.Run);
                if (_receipts.TryGetValue(context.Request.RequestId, out var reply))
                    return new StorageAdmissionDto(reply == null
                        ? StorageAdmissionEnum.Pending
                        : StorageAdmissionEnum.Replay, reply);

                // Never evict an uncertain mutation just to admit another one.
                if (_receipts.Count >= 32)
                    throw new StorageProtocolException("busy",
                        "Acknowledge outstanding storage outcomes before starting another mutation.");

                // A reserved ID with no reply means the write may still finish. A retry must never start a second write.
                _receipts.Add(context.Request.RequestId, null);

                return new StorageAdmissionDto(StorageAdmissionEnum.Run);
            }
        }

        /// <summary>Builds the reply for the current frame and stores it for replay when the request reserved a receipt.</summary>
        public Task<string?> CompleteAsync(StorageRequestContextDto context, bool success, string resultJson)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            if (resultJson == null)
                throw new ArgumentNullException(nameof(resultJson));

            return Task.Run(() =>
            {
                // Replies can contain the 8 MiB initial batch, not just one 2 MiB record.
                // This trusted result boundary is distinct from untrusted record payload validation.
                if (Encoding.UTF8.GetByteCount(resultJson) > 9 * 1024 * 1024)
                    throw new ArgumentException(
                        "Storage reply exceeds its bounded initial-batch allowance.", nameof(resultJson));
                var result = JsonNode.Parse(resultJson, documentOptions: new JsonDocumentOptions { MaxDepth = 128 });

                var message = new JsonObject
                {
                    ["channel"] = StorageRequestPolicy.Channel,
                    ["sessionId"] = context.SessionId,
                    ["requestId"] = context.Request.RequestId,
                    ["ok"] = success
                };

                var field = success
                    ? "result"
                    : "error";

                message[field] = result;
                var text = message.ToJsonString(EngineJson.RecordCompact);

                lock (_gate)
                {
                    if (Current(context) == false)
                        return null;
                    if (_receipts.ContainsKey(context.Request.RequestId))
                        _receipts[context.Request.RequestId] = text;

                    return text;
                }
            });
        }

        /// <summary>Releases a completed receipt only when the current frame acknowledges its request ID.</summary>
        public bool Acknowledge(StorageRequestContextDto context)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            lock (_gate)
            {
                if (Current(context) == false || context.Request.Action != "ack" || context.Request.TargetRequestId == null
                    || _receipts.TryGetValue(context.Request.TargetRequestId, out var reply) == false || reply == null)
                    return false;

                return _receipts.Remove(context.Request.TargetRequestId);
            }
        }

        private bool Current(StorageRequestContextDto context)
            => ReferenceEquals(context.Owner, this) && _sessionId == context.SessionId && _generation == context.Generation;
    }
}
