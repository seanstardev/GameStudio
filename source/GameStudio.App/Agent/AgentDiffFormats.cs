using System;
using System.IO;

namespace GameStudio.App
{
    /// <summary>Maps each agent's patch preference to the format used for an outgoing request.</summary>
    internal static class AgentDiffFormats
    {
        // Preserve the existing Aider trial selection until a global settings UI owns this preference.
        public static string DefaultFormat { get; } = "aider";

        public static string DefaultCaption
            => "Default (" + (DefaultFormat == "aider"
                ? "Aider"
                : "V4A") + ")";

        /// <summary>Resolves the per-agent preference, including the Studio default, to its wire identifier.</summary>
        public static string Resolve(AgentDiffFormatEnum preference)
            => preference switch
            {
                AgentDiffFormatEnum.Default => DefaultFormat,
                AgentDiffFormatEnum.V4A => "v4a",
                AgentDiffFormatEnum.Aider => "aider",
                AgentDiffFormatEnum.AiderExplicit => "aider-explicit",
                _ => throw new ArgumentOutOfRangeException(nameof(preference))
            };

        public static AgentDiffFormatEnum Read(string? value)
            => value?.Trim().ToLowerInvariant() switch
            {
                null or "" or "default" => AgentDiffFormatEnum.Default,
                "v4a" => AgentDiffFormatEnum.V4A,
                "aider" => AgentDiffFormatEnum.Aider,
                "aider-explicit" => AgentDiffFormatEnum.AiderExplicit,
                _ => throw new InvalidDataException("The agent's diff format must be default, v4a, aider or aider-explicit.")
            };

        public static string Write(AgentDiffFormatEnum preference)
            => preference switch
            {
                AgentDiffFormatEnum.Default => "default",
                AgentDiffFormatEnum.V4A => "v4a",
                AgentDiffFormatEnum.Aider => "aider",
                AgentDiffFormatEnum.AiderExplicit => "aider-explicit",
                _ => throw new ArgumentOutOfRangeException(nameof(preference))
            };
    }
}
