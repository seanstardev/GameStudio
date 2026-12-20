using System;
using System.Collections.Generic;

namespace GameStudio.App
{
    /// <summary>Groups the generated message, instructions and routing identifiers before attachment staging.</summary>
    internal sealed record PacketTextDto(string RequestId, string LaunchMessage, string Instructions, string DiffId)
    {
        public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();
    }
}
