using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class WorkspaceMutationResultDto
    {
        public MutationOutcomeEnum Outcome { get; }
        public string Name { get; }
        public string? PreviousName { get; }
        public string? SourceHash { get; }
        public IReadOnlyList<string> RecoveryNames { get; }
        public bool RecoveryLocationsVerified { get; }

        internal WorkspaceMutationResultDto(MutationOutcomeEnum outcome, string name,
            string? previousName, string? sourceHash, IEnumerable<string> recoveryNames, bool recoveryLocationsVerified = true)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            if (recoveryNames == null)
                throw new ArgumentNullException(nameof(recoveryNames));

            Outcome = outcome;
            PreviousName = previousName;
            SourceHash = sourceHash;
            RecoveryNames = Array.AsReadOnly(recoveryNames.ToArray());
            RecoveryLocationsVerified = recoveryLocationsVerified;
        }
    }
}
