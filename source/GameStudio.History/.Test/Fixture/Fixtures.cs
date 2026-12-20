using System;
using System.Text;

namespace GameStudio.History.Test
{
    internal static class Fixtures
    {
        internal static byte[] Text(string value)
            => Encoding.UTF8.GetBytes(value);

        internal static HistoryChangeDto Change(
            string id, string? parent, byte[] before, byte[] after, string format = "aider", string kind = "regular")
        {
            var time = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);

            var operations = new[]
            {
                new HistoryOperationDto("modify", "source/main.js", "Changed function", "uid-123")
            };

            var agent = new HistoryAgentDto("User-created agent", "agent-123", "https://example.com/", "favicon");

            var metadata = new HistoryMetadataDto(
                id, "test-game", parent, "Test edit", kind, format, time, time,
                ImageIdentityDto.From(before), ImageIdentityDto.From(after), operations, agent,
                kind == "editor"
                    ? "scene-layout"
                    : null, "1");

            var patch = Text("source/main.js\r\n<<<<<<< SEARCH\r\n@@ + - ]]>\r\n=======\r\n  replacement\r\n>>>>>>> REPLACE\r\n");

            return HistoryChangeDto.Create(metadata, patch, before, after);
        }
    }
}
