using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameStudio.App
{
    /// <summary>Tracks the visible state and failure history of pending and completed patch requests.</summary>
    internal sealed class DiffActivityModel
    {
        private readonly Dictionary<string, DiffActivityDto> _items = new(StringComparer.Ordinal);
        private int _notificationDepth;
        private bool _notificationPending;
        private bool _revealPending;
        public bool IsDeferringNotifications
            => _notificationDepth > 0;

        private readonly Dictionary<string, int> _failureNumbers = new(StringComparer.Ordinal);

        public int ActiveCount
            => _items.Values.Count(IsActive);

        public event Action<IReadOnlyList<DiffActivityDto>, bool>? ChangedEvt;

        public event Action<string>? ResultAvailableEvt;
        public event Action<string>? FaultAvailableEvt;

        public IReadOnlyList<DiffActivityDto> Snapshot()
            => Array.AsReadOnly(_items.Values.OrderByDescending(item => item.StartedAt).ThenBy(item => item.DiffId, StringComparer.Ordinal).ToArray());

        public void Begin(string id, string provider, string projectName, string instruction)
            => BeginForAgent(id, provider, projectName, instruction, null);

        public void BeginForAgent(string id, string provider, string projectName, string instruction, AgentDefinitionDto? agent)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(instruction);
            var task = Regex.Replace(instruction, @"\s+", " ").Trim();
            _items.Add(id, new DiffActivityDto(id, provider, projectName, task, "waiting", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), null, null, null,
                Array.Empty<ActivityFailureDto>(), agent));
            _failureNumbers.Add(id, 0);
            PublishChanged(true);
        }

        public void SetState(string id, DiffImportPhaseEnum phase, string message)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentNullException.ThrowIfNull(message);

            if (_items.TryGetValue(id, out var old) == false)
                return;

            var busy = phase is DiffImportPhaseEnum.Waiting or DiffImportPhaseEnum.Processing or DiffImportPhaseEnum.Ready or DiffImportPhaseEnum.Blocked or DiffImportPhaseEnum.Applying or DiffImportPhaseEnum.Rejected;

            var finished = busy
                ? (long?)null
                : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var failure = phase is DiffImportPhaseEnum.Failed or DiffImportPhaseEnum.Rejected
                ? message
                : phase == DiffImportPhaseEnum.Canceled
                    ? old.Error
                    : null;

            var error = ActivityFeedback.Message(failure);
            if (error != null)
            {
                var log = ActivityFeedback.LogPath(failure);
                error = error[..Math.Min(error.Length, 1200)];
                if (log != null)
                    error += " · " + log;
            }

            var failures = old.Failures;
            if (phase is DiffImportPhaseEnum.Failed or DiffImportPhaseEnum.Rejected)
            {
                var detail = string.IsNullOrWhiteSpace(message)
                    ? "The diff failed without an error message."
                    : message;

                var number = ++_failureNumbers[id];

                var entry = new ActivityFailureDto(Guid.NewGuid().ToString("N"), number,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), detail);

                failures = Array.AsReadOnly(new[] { entry }.Concat(failures).ToArray());
            }

            _items[id] = new DiffActivityDto(old.DiffId, old.Provider, old.ProjectName, old.Task,
                phase.ToString().ToLowerInvariant(), old.StartedAt, finished, error, null, failures, old.Agent)
            {
                PendingBody = old.PendingBody, Preview = old.Preview, CanApply = old.CanApply, FeedbackContext = old.FeedbackContext
            };

            if (phase is DiffImportPhaseEnum.Failed or DiffImportPhaseEnum.Rejected)
                FaultAvailableEvt?.Invoke(id);
            if (phase == DiffImportPhaseEnum.Ready && old.Phase != "ready")
                ResultAvailableEvt?.Invoke(id);

            PublishChanged(false);
        }

        public int PatchActiveCount
            => _items.Values.Count(item => item.IsResource == false && IsActive(item));

        public void SetPendingBody(string id, string? body, bool canApply = true, UpdatePreviewDto? preview = null)
        {
            if (_items.TryGetValue(id, out var item))
                _items[id] = item with { PendingBody = body, CanApply = canApply, Preview = preview };
        }

        public void SetFeedbackContext(string id, ActivityFeedbackContextDto context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (_items.TryGetValue(id, out var item))
                _items[id] = item with { FeedbackContext = context };
        }

        public void SetResourceState(string id, string phase, string notice)
        {
            if (_items.TryGetValue(id, out var old) == false || old.IsResource == false)
                return;

            var finished = phase is "succeeded" or "canceled"
                ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                : (long?)null;

            _items[id] = new DiffActivityDto(old.DiffId, old.Provider, old.ProjectName, old.Task, phase,
                old.StartedAt, finished, null, notice, old.Failures, old.Agent);

            if (phase == "resource-error" && (old.Phase != phase || old.Notice != notice))
                FaultAvailableEvt?.Invoke(id);
            if (phase == "ready" && old.Phase != "ready")
                ResultAvailableEvt?.Invoke(id);
            PublishChanged(phase == "ready");
        }

        public bool RemoveFailure(string id, string failureId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentException.ThrowIfNullOrWhiteSpace(failureId);
            if (_items.TryGetValue(id, out var item) == false || item.Failures.Any(failure => failure.Id == failureId) == false)
                return false;

            var remaining = item.Failures.Where(failure => failure.Id != failureId).ToArray();

            _items[id] = new DiffActivityDto(item.DiffId, item.Provider, item.ProjectName, item.Task,
                item.Phase, item.StartedAt, item.FinishedAt, item.Error, item.Notice, remaining, item.Agent)
            {
                FeedbackContext = item.FeedbackContext
            };

            PublishChanged(false);

            return true;
        }

        public void Reset()
        {
            _items.Clear();
            _failureNumbers.Clear();
            PublishChanged(false);
        }

        public bool Dismiss(string id)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            if (_items.TryGetValue(id, out var item) == false || IsActive(item))
                return false;

            _items.Remove(id);
            _failureNumbers.Remove(id);
            PublishChanged(false);

            return true;
        }

        public void ClearInactive()
        {
            var ids = _items.Values.Where(item => IsActive(item) == false).Select(item => item.DiffId).ToArray();
            if (ids.Length == 0)
                return;

            foreach (var id in ids)
            {
                _items.Remove(id);
                _failureNumbers.Remove(id);
            }

            PublishChanged(false);
        }

        public IDisposable DeferNotifications()
        {
            _notificationDepth++;

            return new NotificationScope(this);
        }

        private void PublishChanged(bool reveal)
        {
            if (IsDeferringNotifications)
            {
                _notificationPending = true;
                _revealPending |= reveal;

                return;
            }

            ChangedEvt?.Invoke(Snapshot(), reveal);
        }

        private void EndNotifications()
        {
            _notificationDepth--;
            if (_notificationDepth != 0 || _notificationPending == false)
                return;

            var reveal = _revealPending;
            _notificationPending = false;
            _revealPending = false;
            PublishChanged(reveal);
        }

        private sealed class NotificationScope : IDisposable
        {
            private readonly DiffActivityModel _owner;
            private bool _disposed;

            public NotificationScope(DiffActivityModel owner)
            {
                _owner = owner
                    ?? throw new ArgumentNullException(nameof(owner));
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                _owner.EndNotifications();
            }
        }

        internal static bool CanCancel(DiffActivityDto item)
            => item.Phase is "waiting" or "processing" or "rejected" or "ready" or "blocked" or "resource-error";

        private static bool IsActive(DiffActivityDto item)
            => item.Phase is "waiting" or "processing" or "applying" or "rejected" or "ready" or "blocked" or "resource-error";
    }
}
