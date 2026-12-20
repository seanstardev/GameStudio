using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class GoldenModuleChecks
    {
        internal static JsonObject Execute(JsonElement bundle)
        {
            var entries = bundle.GetProperty("entries").EnumerateArray().Select(entry => new GameResourceDto(
                entry.TryGetProperty("uid", out var uid)
                    ? uid.GetString()!
                    : "uid_fixture",
                entry.GetProperty("path").GetString()!,
                entry.GetProperty("mediaType").GetString()!,
                entry.GetProperty("lines").EnumerateArray().Select(line => line.GetString()!))).ToArray();

            var result = new ModuleValidator().Validate(entries);
            var plans = new JsonObject();

            foreach (var module in result)
                plans[module.Path] = new JsonObject { ["source"] = module.Source, ["type"] = module.MediaType };

            return new JsonObject { ["plans"] = plans };
        }
    }
}
