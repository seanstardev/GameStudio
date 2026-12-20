using System;
using System.IO;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace GameStudio.App
{
    internal static class AgentAvailabilityTests
    {
        public static async Task RunAsync(string root)
        {
            var folder = Path.Combine(root, "agent-availability");
            NativeProjectFixture.Directories(folder);
            File.WriteAllText(Path.Combine(folder, "Data", "index.html"), "fixture shell");
            var state = Path.Combine(folder, "Workspace");
            Directory.CreateDirectory(state);
            File.WriteAllText(Path.Combine(state, "settings.xml"),
                "<GameStudioSettings>\n  <Theme>Default</Theme><Future keep='yes'><Value>unchanged</Value></Future></GameStudioSettings>");
            var settings = new AppSettings(state);
            var until = new DateTimeOffset(2027, 1, 2, 12, 30, 0, TimeSpan.FromHours(2));
            settings.SaveAgentAvailability("claude", until);
            Check(File.ReadAllText(Path.Combine(state, "settings.xml")).Replace("\r\n", "\n", StringComparison.Ordinal)
                .Contains("\n  <AgentAvailability>\n    <Agent ", StringComparison.Ordinal),
                "Settings XML is indented with separate readable nested elements");
            Check(File.ReadAllText(Path.Combine(state, "settings.xml")).Replace("\r\n", "\n", StringComparison.Ordinal)
                .Contains("\n  <Future keep=\"yes\">\n    <Value>unchanged</Value>", StringComparison.Ordinal),
                "Saving mixed compact settings reformats unknown elements while preserving their values");
            var restarted = new AppSettings(state);
            Check(restarted.LoadAgentAvailability()["claude"] == until.ToUniversalTime(), "Agent wake timestamps restore in UTC across restarts");
            Check(XDocument.Load(Path.Combine(state, "settings.xml")).Root?.Element("AgentAvailability")?.Element("Agent")?.Attribute("availableAtUtc")?.Value.EndsWith('Z') == true, "Agent wake timestamps are written as UTC Z values");
            await Task.WhenAll(Task.Run(() => settings.SaveLastGame(folder, "Willowmere")), Task.Run(() => settings.SaveAgentAvailability("gemini", DateTimeOffset.UtcNow.AddHours(5))));
            Check(settings.LoadLastGame(folder) == "Willowmere" && settings.LoadAgentAvailability().ContainsKey("gemini"), "Concurrent workspace and availability saves preserve both settings");
            settings.SaveAgentAvailability("claude", null);
            Check(settings.LoadAgentAvailability().ContainsKey("claude") == false && settings.LoadAgentAvailability().ContainsKey("gemini"), "Mark available removes only that agent's exhaustion state");
            settings.SaveAgentAvailability("expired", DateTimeOffset.UtcNow.AddHours(-1));
            Check(settings.LoadAgentAvailability()["expired"] < DateTimeOffset.UtcNow, "Expired timestamps remain distinguishable from future sleep");
            settings.SaveAgentAvailability("indefinite", DateTimeOffset.UtcNow.AddYears(1));
            Check(settings.LoadAgentAvailability()["indefinite"] > DateTimeOffset.UtcNow.AddDays(364), "Indefinite sleep persists a year-long UTC deadline");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(
                    message);

            Console.WriteLine("PASS " + message);
        }
    }
}
