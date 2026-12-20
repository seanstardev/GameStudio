using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class GoldenPatchChecks
    {
        internal static void Run()
        {
            var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "patch-vectors.json");
            using var document = JsonDocument.Parse(File.ReadAllBytes(file));
            using var changes = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "v4a-policy-deltas.json")));
            using var aiderChanges = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "aider-policy-deltas.json")));

            var reviewed = changes.RootElement.EnumerateArray().Concat(aiderChanges.RootElement.EnumerateArray())
                .ToDictionary(item => item.GetProperty("index").GetInt32());

            var index = 0;
            var reviewedCount = 0;

            foreach (var item in document.RootElement.EnumerateArray())
            {
                index++;
                JsonNode? actual = null;
                Exception? rejection = null;

                try
                {
                    actual = Execute(item);
                }
                catch (Exception error) when (error is PatchRejectedException or InvalidDataException)
                {
                    rejection = error;
                }

                var label = item.GetProperty("command").GetString() + " " + item.GetProperty("context").ToString();

                if (reviewed.TryGetValue(index, out var delta))
                {
                    reviewedCount++;
                    var inputHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.GetRawText())));
                    Program.Check(inputHash == delta.GetProperty("inputHash").GetString(), "Reviewed format policy delta pins its original input");
                    var accepted = delta.GetProperty("accepted").GetBoolean();
                    Program.Check(accepted == (rejection == null), "Reviewed format verdict: " + index + " " + delta.GetProperty("reason"));
                    var expected = JsonNode.Parse(delta.GetProperty("expected").GetRawText());
                    if (accepted)
                    {
                        if (item.GetProperty("command").GetString() is "applyV4a" or "applySearchReplace")
                        {
                            actual = GoldenPlanChecks.Normalize(actual!, item.GetProperty("args")[0]);
                            GoldenPlanChecks.ApplyNameCutover(expected!, item.GetProperty("args")[0]);
                        }

                        Program.Check(JsonNode.DeepEquals(actual, expected), "Reviewed format result: " + index);
                    }
                    else
                    {
                        Program.Check(rejection!.Message == expected!["message"]!.GetValue<string>(), "Reviewed format complete diagnostic: " + index);
                        var diagnostic = Diagnostic(((PatchRejectedException)rejection).Diagnostic);
                        Program.Check(JsonNode.DeepEquals(diagnostic, expected["diagnostic"]), "Reviewed format diagnostic coordinates: " + index);
                    }
                    continue;
                }

                if (item.GetProperty("command").GetString() == "applyV4aText")
                {
                    var args = item.GetProperty("args");
                    var edit = args[1];

                    var operation = new PatchOperationDto(PatchOperationKindEnum.Update,
                        edit.GetProperty("path").GetString()!, edit.GetProperty("number").GetInt32(),
                        edit.GetProperty("responseLine").GetInt32(), edit.GetProperty("chunks").EnumerateArray().Select(Hunk));

                    var expectedText = V4aUpstreamChecks.Reference(args[0].GetString()!, operation);
                    if (expectedText != null)
                    {
                        Program.Check(rejection == null && actual!.GetValue<string>() == expectedText,
                            "Frozen V4A vector replayed under upstream matching: " + label);
                        continue;
                    }
                }

                if (item.TryGetProperty("error", out var expectedError))
                {
                    Program.Check(rejection != null, "Golden rejection: " + label);
                    var expected = expectedError.GetProperty("diagnostic");

                    if (expected.ValueKind == JsonValueKind.Object)
                    {
                        Program.Check(rejection is PatchRejectedException, "Golden typed diagnostic: " + label);
                        var diagnostic = Diagnostic(((PatchRejectedException)rejection!).Diagnostic);

                        foreach (var field in expected.EnumerateObject())
                        {
                            Program.Check(JsonNode.DeepEquals(diagnostic[field.Name], JsonNode.Parse(field.Value.GetRawText())),
                                "Golden diagnostic " + field.Name + ": " + label);
                        }
                    }
                    else
                    {
                        Program.Check(rejection is InvalidDataException, "Golden container rejection stays distinct from patch syntax: " + label);
                    }
                }
                else
                {
                    Program.Check(rejection == null, "Golden acceptance: " + label + " " + rejection?.Message);
                    var expected = JsonNode.Parse(item.GetProperty("result").GetRawText());

                    var command = item.GetProperty("command").GetString();

                    if (command is "applySearchReplace" or "applyV4a")
                    {
                        actual = GoldenPlanChecks.Normalize(actual!, item.GetProperty("args")[0]);
                        expected = GoldenPlanChecks.Normalize(expected!, item.GetProperty("args")[0]);
                        GoldenPlanChecks.ApplyNameCutover(expected, item.GetProperty("args")[0]);
                    }

                    Program.Check(JsonNode.DeepEquals(actual, expected), "Golden result: " + label);
                }
            }
            Program.Check(reviewedCount == reviewed.Count, "Every documented format policy delta was exercised");
        }

        private static JsonNode? Execute(JsonElement item)
        {
            var args = item.GetProperty("args");

            if (item.GetProperty("command").GetString() == "validateProjectModules")
                return GoldenModuleChecks.Execute(args[0]);

            if (item.GetProperty("command").GetString() is "applySearchReplace" or "applyV4a")
                return GoldenPlanChecks.Execute(item.GetProperty("command").GetString()!, args);

            var text = args[0].GetString()!;

            switch (item.GetProperty("command").GetString())
            {
                case "parseSearchReplace":
                    return JsonSerializer.SerializeToNode(AiderParser.Parse(text).Operations.Select(operation => new
                    {
                        path = operation.Path,
                        search = operation.Hunks[0].Search,
                        replacement = operation.Hunks[0].Replacement,
                        number = operation.Number,
                        responseLine = operation.ResponseLine
                    }));
                case "parseV4a":
                    var operations = new JsonArray();

                    foreach (var operation in V4aParser.Parse(text).Operations)
                    {
                        var entry = new JsonObject
                        {
                            ["kind"] = operation.Kind.ToString().ToLowerInvariant(),
                            ["path"] = operation.Path,
                            ["number"] = operation.Number,
                            ["responseLine"] = operation.ResponseLine,
                            ["chunks"] = JsonSerializer.SerializeToNode(operation.Hunks.Select(hunk => new
                            {
                                anchor = hunk.Anchor,
                                search = hunk.Search,
                                replacement = hunk.Replacement,
                                responseLine = hunk.ResponseLine,
                                eof = hunk.EndOfFile
                            }))
                        };

                        if (operation.Kind == PatchOperationKindEnum.Add)
                            entry["lines"] = JsonSerializer.SerializeToNode(operation.AddedLines);
                        if (operation.MoveTo != null)
                            entry["move"] = operation.MoveTo;

                        operations.Add(entry);
                    }

                    return operations;
                case "applySearchReplaceText":
                    var block = args[1];
                    var aiderHunk = Hunk(block);

                    return JsonValue.Create(TextPatcher.ApplyAider(text, aiderHunk, block.GetProperty("path").GetString()!, block.GetProperty("number").GetInt32()));
                case "applyV4aText":
                    var edit = args[1];

                    var v4a = new PatchOperationDto(
                        PatchOperationKindEnum.Update, edit.GetProperty("path").GetString()!,
                        edit.GetProperty("number").GetInt32(), edit.GetProperty("responseLine").GetInt32(),
                        edit.GetProperty("chunks").EnumerateArray().Select(Hunk));

                    return JsonValue.Create(TextPatcher.ApplyV4a(text, v4a));
                default:
                    throw new InvalidOperationException(
                        "Unknown golden operation.");
            }
        }

        private static PatchHunkDto Hunk(JsonElement value)
        {
            var anchor = value.TryGetProperty("anchor", out var found)
                ? found.GetString()
                : null;

            var eof = value.TryGetProperty("eof", out var ending) && ending.GetBoolean();

            return new PatchHunkDto(
                value.GetProperty("search").EnumerateArray().Select(line => line.GetString()!),
                value.GetProperty("replacement").EnumerateArray().Select(line => line.GetString()!),
                value.GetProperty("responseLine").GetInt32(), anchor, eof);
        }

        private static JsonObject Diagnostic(PatchDiagnosticDto value)
        {
            return new JsonObject
            {
                ["code"] = value.Code,
                ["path"] = value.Path,
                ["block"] = value.Block,
                ["responseLine"] = value.ResponseLine,
                ["sourceLine"] = value.SourceLine,
                ["sourceEndLine"] = value.SourceEndLine,
                ["column"] = value.Column,
                ["matches"] = value.Matches
            };
        }
    }
}
