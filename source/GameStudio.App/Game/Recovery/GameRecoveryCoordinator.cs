using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    // One instance per workspace. The UI thread owns findings and resume intent.
    /// <summary>Collects recovery findings across the workspace and coordinates decisions for affected games.</summary>
    internal sealed class GameRecoveryCoordinator
    {
        private readonly string _root;
        private readonly Dictionary<string, GameRecoveryKindEnum> _findings = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _resumeAfterRepair = new(StringComparer.OrdinalIgnoreCase);

        public int Count
            => _findings.Count;

        public bool ScanStopped { get; private set; }

        public GameRecoveryCoordinator(string root)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            _root = root;
        }

        public void StopScan()
            => ScanStopped = true;

        public bool NeedsReview(string name)
            => _findings.ContainsKey(name);

        public IReadOnlyList<KeyValuePair<string, GameRecoveryKindEnum>> Snapshot()
            => Array.AsReadOnly(_findings.ToArray());

        public async Task<IReadOnlyList<ProjectInfoDto>> OpenChoicesAsync(CancellationToken cancellation)
        {
            var entries = await Task.Run(() => NativeWorkspaceAdapter.DescribeForOpen(_root, true), cancellation);

            return entries.Select(entry => entry with { NeedsRecovery = NeedsReview(entry.Name) }).ToArray();
        }

        public async IAsyncEnumerable<KeyValuePair<string, GameRecoveryKindEnum>> ScanAsync(
            IEnumerable<string> names,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellation)
        {
            foreach (var name in names)
            {
                if (ScanStopped || cancellation.IsCancellationRequested)
                    yield break;

                var result = await Store(name).InspectGameAsync(false, cancellation);
                if (ScanStopped || cancellation.IsCancellationRequested)
                    yield break;

                if (result.Kind != GameRecoveryKindEnum.Healthy)
                    yield return new(name, result.Kind);
            }
        }

        public void Record(KeyValuePair<string, GameRecoveryKindEnum> finding)
            => _findings.TryAdd(finding.Key, finding.Value);

        public void RequestResume(string name)
            => _resumeAfterRepair.Add(name);

        public bool ShouldResume(string name)
            => _resumeAfterRepair.Contains(name);

        public void Complete(string name)
        {
            _resumeAfterRepair.Remove(name);
            _findings.Remove(name);
        }

        public async Task<bool> ReviewFailedOpenAsync(string name, bool restoring, CancellationToken cancellation)
        {
            var result = await Store(name).InspectGameAsync(false, cancellation);
            if (result.Kind == GameRecoveryKindEnum.Healthy && restoring == false)
                return false;

            _findings[name] = result.Kind == GameRecoveryKindEnum.Healthy
                ? GameRecoveryKindEnum.Unavailable
                : result.Kind;

            RequestResume(name);

            return true;
        }

        public async Task<GameRecoveryDto> ReviewAsync(string name)
        {
            var result = await Store(name).InspectGameAsync(true);
            if (result.Kind != GameRecoveryKindEnum.Healthy)
                _findings[name] = result.Kind;

            return result;
        }

        /// <summary>Applies a reviewed decision for the named game using the evidence returned by the Engine.</summary>
        public Task ResolveAsync(string name, GameRecoveryDto review, bool adopt)
            => Store(name).ResolveGameAsync(review, adopt);

        private CheckpointStore Store(string name)
            => new(NativeWorkspaceAdapter.GameFolder(_root, name));
    }
}
