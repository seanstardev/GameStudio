using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class RoutedResponseDto
    {
        public int Generation { get; }
        public string BindingId { get; }
        public IReadOnlyList<string> Bodies { get; }

        internal RoutedResponseDto(int generation, string bindingId, IEnumerable<string> bodies)
        {
            Generation = generation;

            BindingId = bindingId
                ?? throw new ArgumentNullException(nameof(bindingId));

            if (bodies == null)
                throw new ArgumentNullException(nameof(bodies));

            Bodies = Array.AsReadOnly(bodies.ToArray());
        }
    }
}
