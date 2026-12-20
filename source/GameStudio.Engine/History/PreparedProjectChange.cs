using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Holds a proposed change until its owner commits or releases it.</summary>
    public sealed class PreparedProjectChange : IDisposable
    {
        private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _phase;

        internal ProjectSession Owner { get; }
        internal IProjectMutation Mutation { get; }
        internal byte[] Before { get; }
        internal string? DiffId { get; }
        internal string? Body { get; }
        internal PatchPlanDto? Patch { get; }
        internal IReadOnlyList<HistoryRangeStepDto> Range { get; }
        internal bool Duplicate { get; }
        internal bool Unchanged { get; }
        internal string HistoryKind { get; }
        internal string? DocumentKey { get; }
        internal string? DuplicateHistoryName { get; }
        internal HistoryAgentDto? Agent { get; }
        internal GameRecordDto? DataRecord { get; }
        internal GameStudio.History.HistoryCommitPlan? HistoryPlan { get; }

        public bool HasChanges
            => Duplicate == false && Unchanged == false;

        public ProjectChangeKindEnum Kind { get; }
        public string ExpectedSourceSha256 { get; }
        public string? Summary
            => Patch?.Summary;

        public IReadOnlyList<AppliedEditDto> Operations
            => Patch?.Operations
                ?? Array.Empty<AppliedEditDto>();

        public IReadOnlyList<string> HistoryNames { get; }
        public Task Completion
            => _completion.Task;

        internal PreparedProjectChange(
            ProjectSession owner,
            IProjectMutation mutation,
            byte[] before,
            ProjectChangeKindEnum kind,
            IEnumerable<HistoryRangeStepDto> range,
            string? diffId = null,
            string? body = null,
            PatchPlanDto? patch = null,
            bool duplicate = false,
            bool unchanged = false,
            string historyKind = "regular",
            string? documentKey = null,
            string? duplicateHistoryName = null,
            HistoryAgentDto? agent = null,
            GameRecordDto? dataRecord = null,
            GameStudio.History.HistoryCommitPlan? historyPlan = null)
        {
            Owner = owner
                ?? throw new ArgumentNullException(nameof(owner));

            Mutation = mutation
                ?? throw new ArgumentNullException(nameof(mutation));

            if (before == null)
                throw new ArgumentNullException(nameof(before));
            if (range == null)
                throw new ArgumentNullException(nameof(range));

            Before = before.ToArray();
            ExpectedSourceSha256 = ContentIdentity.Hash(Before);
            Kind = kind;
            Range = Array.AsReadOnly(range.ToArray());
            HistoryNames = Array.AsReadOnly(Range.Select(step => step.Name).ToArray());
            DiffId = diffId;
            Body = body;
            Patch = patch;
            Duplicate = duplicate;
            Unchanged = unchanged;

            HistoryKind = historyKind
                ?? throw new ArgumentNullException(nameof(historyKind));

            DocumentKey = documentKey;
            DuplicateHistoryName = duplicateHistoryName;
            Agent = agent;
            DataRecord = dataRecord;
            HistoryPlan = historyPlan;
        }

        /// <summary>Submits this prepared change to its owning session for publication.</summary>
        public Task<ProjectMutationResultDto> CommitAsync()
            => Owner.CommitAsync(this);

        public void Dispose()
        {
            // Closing an unused preparation releases it. An admitted commit must drain instead.
            if (Interlocked.CompareExchange(ref _phase, 2, 0) == 0)
                _ = Task.Run(ReleaseAsync);
        }

        internal bool Begin()
            => Interlocked.CompareExchange(ref _phase, 1, 0) == 0;

        internal async Task FinishAsync()
        {
            if (Interlocked.Exchange(ref _phase, 2) != 2)
                await ReleaseAsync().ConfigureAwait(false);

            await Completion.ConfigureAwait(false);
        }

        private async Task ReleaseAsync()
        {
            try
            {
                HistoryPlan?.Dispose();
                Mutation.Dispose();

                await Mutation.Completion.ConfigureAwait(false);
                Owner.Release(this);
                _completion.TrySetResult(true);
            }
            catch (Exception error)
            {
                Owner.Release(this);
                _completion.TrySetException(error);
            }
        }
    }
}
