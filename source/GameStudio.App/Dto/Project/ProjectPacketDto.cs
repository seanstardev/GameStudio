using System.Collections.Generic;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Identifies the files and launch message prepared for one agent request.</summary>
    internal sealed record ProjectPacketDto(
        IReadOnlyList<string> Files, string LaunchMessage, string InstructionFile, string DiffId, string ProjectName = "")
    {
        public string ActivityId { get; init; } = DiffId;
        public string? OutgoingFormat { get; init; } = AgentDiffFormats.DefaultFormat;
        public string? ScreenshotFile { get; init; }
        public int? MaxProjectPartBytes { get; init; }
        public ProjectUpload? Upload { get; init; }
        public int? ProjectPartCount { get; init; }
    }
}
