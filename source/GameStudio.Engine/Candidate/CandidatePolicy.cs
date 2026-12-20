using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Core.Response;

namespace GameStudio.Engine
{
    /// <summary>Assesses candidate replies against the current request and its supplied examples.</summary>
    public sealed class CandidatePolicy
    {
        private readonly string _gameUid;
        private readonly string _binding;
        private readonly HashSet<string> _examples = new(StringComparer.Ordinal);
        private readonly string? _initialInstructions;
        private bool _examplesReady;
        private readonly Dictionary<string, CandidateFaultDto> _rejected = new(StringComparer.Ordinal);
        private readonly Queue<string> _cacheOrder = new();
        private readonly SemaphoreSlim _gate = new(1, 1);

        public CandidatePolicy(string gameUid, string binding, string? suppliedInstructions = null)
        {
            _gameUid = Required(gameUid, nameof(gameUid));
            _binding = Required(binding, nameof(binding));
            if (suppliedInstructions?.Length > 4194304)
                throw new ArgumentException(
                    "Instruction text exceeds its bounded length.", nameof(suppliedInstructions));

            _initialInstructions = suppliedInstructions;
        }

        public Task RememberInstructionsAsync(string instructions, CancellationToken cancellation = default)
        {
            if (instructions == null)
                throw new ArgumentNullException(nameof(instructions));
            if (instructions.Length > 4194304)
                throw new ArgumentException(
                    "Instruction text exceeds its bounded length.", nameof(instructions));

            return Task.Run(async () =>
            {
                await _gate.WaitAsync(cancellation).ConfigureAwait(false);

                try
                {
                    EnsureExamples();
                    _examples.UnionWith(InstructionExamples.Read(_binding, instructions).Select(value => ContentIdentity.EditHash(InstructionExamples.ComparisonText(value))));
                }
                finally
                {
                    _gate.Release();
                }
            }, cancellation);
        }

        public Task<CandidateReadResultDto> AssessAsync(
            string readId, string activityId, byte[] html, IEnumerable<ResponseCandidateDto> candidates,
            IEnumerable<string> appliedHashes, CancellationToken cancellation = default)
        {
            Required(readId, nameof(readId));
            Required(activityId, nameof(activityId));

            if (html == null)
                throw new ArgumentNullException(nameof(html));
            if (candidates == null)
                throw new ArgumentNullException(nameof(candidates));
            if (appliedHashes == null)
                throw new ArgumentNullException(nameof(appliedHashes));

            var owned = html.ToArray();
            var inputs = candidates.ToArray();
            var applied = new HashSet<string>(appliedHashes, StringComparer.Ordinal);

            if (inputs.Any(item => item == null))
                throw new ArgumentException(
                    "Candidates cannot contain null.", nameof(candidates));
            if (inputs.Length > 16 || inputs.Sum(item => (long)item.Text.Length) > 4194304)
                throw new ArgumentException(
                    "Candidate read exceeds its bounded count or text limit.", nameof(candidates));

            return Task.Run(() => AssessCoreAsync(readId, activityId, owned, inputs, applied, cancellation), cancellation);
        }

        private async Task<CandidateReadResultDto> AssessCoreAsync(
            string readId, string activityId, byte[] html, ResponseCandidateDto[] candidates,
            HashSet<string> applied, CancellationToken cancellation)
        {
            await _gate.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                var container = ContainerCodec.Read(new UTF8Encoding(false, true).GetString(html));

                if (container.GameUid != _gameUid)
                    throw new InvalidOperationException(
                        "The candidate read belongs to a different game.");

                var sourceHash = ContentIdentity.Hash(html);
                EnsureExamples();
                var faults = new List<CandidateFaultDto>();
                var observations = new List<CandidateObservationDto>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var report = false;
                var planner = new PatchPlanner();

                for (var index = 0; index < candidates.Length; index++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var candidate = candidates[index];
                    var marked = PatchResponse.Marked(candidate.Text, _binding);

                    IReadOnlyList<string> bodies = marked.Count > 0
                        ? marked
                        : candidate.BoundBody
                            ? new[] { candidate.Text }
                            : Array.Empty<string>();

                    if (bodies.Count == 0)
                        observations.Add(new CandidateObservationDto("no-complete-matching-markers", candidate.Origin, null, index + 1, 0));
                    if (bodies.Count > 16)
                        throw new ArgumentException(
                            "Too many marked bodies in one acquisition candidate.");

                    for (var bodyIndex = 0; bodyIndex < bodies.Count; bodyIndex++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var body = PatchResponse.Normalize(bodies[bodyIndex]);
                        var hash = ContentIdentity.EditHash(body);
                        var key = hash + ":" + sourceHash;
                        var decision = "validation-rejected";

                        if (seen.Add(hash) == false)
                        {
                            observations.Add(new CandidateObservationDto("duplicate-within-read", candidate.Origin, hash, index + 1, bodyIndex + 1));

                            if (candidate.NewObservation && faults.Any(fault => fault.Hash == hash && fault.Repeated))
                            {
                                report = true;
                                observations.Add(new CandidateObservationDto("duplicate-within-read-reposted", candidate.Origin, hash, index + 1, bodyIndex + 1));
                            }

                            continue;
                        }

                        if (applied.Contains(hash))
                        {
                            observations.Add(new CandidateObservationDto("already-applied", candidate.Origin, hash, index + 1, bodyIndex + 1));

                            continue;
                        }

                        var repeated = _rejected.TryGetValue(key, out var previous);
                        PatchRejectedException? rejection = null;

                        if (repeated == false)
                        {
                            try
                            {
                                planner.Plan(container, body, cancellation);
                            }
                            catch (PatchRejectedException error)
                            {
                                rejection = error;
                            }
                            catch (InvalidDataException error)
                            {
                                rejection = new PatchRejectedException(error.Message, new PatchDiagnosticDto("invalid-edit"));
                            }

                            if (rejection == null)
                            {
                                observations.Add(new CandidateObservationDto("valid-selected", candidate.Origin, hash, index + 1, bodyIndex + 1));

                                return new CandidateReadResultDto(readId, activityId, sourceHash, body, false, Array.Empty<CandidateFaultDto>(), observations);
                            }
                        }

                        var fault = new CandidateFaultDto(hash, candidate.Origin,
                            previous?.Reason
                                ?? rejection!.Message,
                            previous?.Diagnostic
                                ?? rejection!.Diagnostic,
                            repeated, index + 1, bodyIndex + 1);

                        if (repeated == false)
                            Remember(key, fault);

                        // Compare only invalid edit bodies. Surrounding instruction prose is irrelevant.
                        if (_examples.Contains(ContentIdentity.EditHash(InstructionExamples.ComparisonText(body))))
                        {
                            observations.Add(new CandidateObservationDto("invalid-instruction-example", candidate.Origin, hash, index + 1, bodyIndex + 1));

                            continue;
                        }

                        if (repeated)
                            decision = candidate.NewObservation
                                ? "identical-rejected-edits-reposted"
                                : "same-response-still-observed";

                        observations.Add(new CandidateObservationDto(decision, candidate.Origin, hash, index + 1, bodyIndex + 1));
                        faults.Add(fault);
                        report |= repeated == false || candidate.NewObservation;
                    }
                }

                return new CandidateReadResultDto(readId, activityId, sourceHash, null, report, faults, observations);
            }
            finally
            {
                _gate.Release();
            }
        }

        private void Remember(string key, CandidateFaultDto fault)
        {
            // Cache only bounded diagnostics. Never retain patch/game text or make this cache write permission.
            var pathLength = fault.Diagnostic.Path?.Length
                ?? 0;

            if (fault.Reason.Length + pathLength > 8192)
                return;

            while (_rejected.Count >= 128)
                _rejected.Remove(_cacheOrder.Dequeue());

            _rejected.Add(key, fault);
            _cacheOrder.Enqueue(key);
        }

        private void EnsureExamples()
        {
            if (_examplesReady)
                return;

            _examples.UnionWith(InstructionExamples.Read(_binding, _initialInstructions).Select(value => ContentIdentity.EditHash(InstructionExamples.ComparisonText(value))));
            _examplesReady = true;
        }

        private static string Required(string value, string parameter)
        {
            if (value == null)
                throw new ArgumentNullException(parameter);
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(
                    "A nonempty acquisition identity is required.", parameter);

            return value;
        }
    }
}
