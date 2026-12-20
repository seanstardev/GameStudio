using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class ResponseRoutingResultDto
    {
        public IReadOnlyList<RoutedResponseDto> Matches { get; }
        public int AmbiguousBindings { get; }
        public int ExcludedPromptEchoes { get; }
        public bool LimitExceeded { get; }

        internal ResponseRoutingResultDto(IEnumerable<RoutedResponseDto> matches, int ambiguous, int echoes, bool limitExceeded)
        {
            if (matches == null)
                throw new ArgumentNullException(nameof(matches));

            Matches = Array.AsReadOnly(matches.ToArray());
            AmbiguousBindings = ambiguous;
            ExcludedPromptEchoes = echoes;
            LimitExceeded = limitExceeded;
        }
    }
}
