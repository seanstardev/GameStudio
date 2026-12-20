using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace GameStudio.App
{
    // Presentation deduplication only. Validation identity still includes exact edits and source.
    /// <summary>Suppresses repeated notices for the same open game without discarding validation evidence.</summary>
    internal sealed class RejectedFaultNoticeModel
    {
        private static readonly ConditionalWeakTable<ProjectFilesProxy, RejectedFaultNoticeModel> OpenGames = new();
        public static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(30);
        private readonly TimeProvider _clock;
        private readonly Dictionary<string, long> _published = new(StringComparer.Ordinal);
        private readonly Queue<string> _order = new();
        private readonly object _gate = new();

        public RejectedFaultNoticeModel(TimeProvider clock)
        {
            _clock = clock
                ?? throw new ArgumentNullException(nameof(clock));
        }

        public static RejectedFaultNoticeModel ForOpenGame(ProjectFilesProxy files, TimeProvider clock)
        {
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(clock);

            return OpenGames.GetValue(files, _ => new RejectedFaultNoticeModel(clock));
        }

        public string? SuppressionReason(string key, bool newObservation)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            lock (_gate)
            {
                if (_published.TryGetValue(key, out var stamp) == false)
                    return null;
                if (newObservation == false)
                    return "unchanged-rejected-version";
                if (_clock.GetElapsedTime(stamp) < DuplicateWindow)
                    return "same-fault-within-receipt-window";

                return null;
            }
        }

        public void RecordPublished(string key)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            lock (_gate)
            {
                if (_published.ContainsKey(key) == false)
                {
                    while (_published.Count >= 512)
                        _published.Remove(_order.Dequeue());

                    _order.Enqueue(key);
                }

                _published[key] = _clock.GetTimestamp();
            }
        }
    }
}
