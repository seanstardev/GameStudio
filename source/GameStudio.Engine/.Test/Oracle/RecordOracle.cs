using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    // Drive production adapters with deterministic Host facts and compare against frozen pre-cutover results.
    internal sealed class RecordOracle : IEngineIdentitySource, IEngineClock
    {
        public DateTimeOffset UtcNow
            => DateTimeOffset.UnixEpoch;

        public string NewId()
            => "testid";

        internal static async Task RunAsync()
        {
            var oracle = new RecordOracle();

            while (await Console.In.ReadLineAsync() is { } line)
            {
                var input = JsonNode.Parse(line)!.AsObject();

                var result = await oracle.InspectAsync(input);

                Console.WriteLine(JsonSerializer.Serialize(result));
            }
        }

        private async Task<object> InspectAsync(JsonObject input)
        {
            var kind = input["kind"]!.GetValue<string>();
            var key = input["key"]!.GetValue<string>();
            var current = input["current"]?.GetValue<string>();
            var expected = input["expectedRevision"]?.GetValue<string>();
            var payload = input["payload"]?.GetValue<string>();
            var delete = input["delete"]?.GetValue<bool>() == true;

            try
            {
                if (kind == "source")
                    return new { text = DataJsonFormatter.FormatSource(payload!, "data/source.json") };

                var path = RecordValidation.Path(kind, key);

                if (kind == "user")
                {
                    RecordValidation.Revision(expected);

                    var previous = current == null
                        ? null
                        : RecordReader.Read("user", key, null, current);

                    var request = new UserSaveRequestDto(key, expected, current, delete
                        ? null
                        : payload, NewId(), UtcNow, 0, 0);

                    var reply = await TestUserPlanner.Instance.PlanUserAsync(request, default);

                    var (saved, bytes) = UserSavePlan.Verify(request, reply, path, previous?.Revision);

                    var action = delete
                        ? current == null
                            ? "unchanged"
                            : "delete"
                        : "put";

                    return new
                    {
                        action, revision = saved?.Revision,
                        text = bytes == null
                            ? null
                            : System.Text.Encoding.UTF8.GetString(bytes),
                        payload = saved?.PayloadJson
                    };
                }

                var root = ContainerChecks.Fixture().CopyCatalog();

                if (current != null)
                {
                    root["entries"]!.AsArray().Add(new JsonObject
                    {
                        ["uid"] = "uid_seed",
                        ["path"] = path,
                        ["mediaType"] = "application/json",
                        ["lines"] = ContainerCodec.Lines(current)
                    });
                }

                var game = ContainerCodec.ReadCatalog(root.ToJsonString());

                if (input["patch"]?.GetValue<string>() is { } patch)
                {
                    var changed = new PatchPlanner().Plan(game, patch);

                    return new { text = changed.Container.Resources.Single(item => item.Path == path).Text };
                }

                RecordValidation.Revision(expected);

                var (plan, record) = await DataSavePlan.PrepareAsync(TestUserPlanner.Instance, game, key,
                    delete
                        ? null
                        : payload, expected, this, default);

                var result = plan == null
                    ? "unchanged"
                    : delete
                        ? "delete"
                        : "put";

                var source = plan?.Container
                    ?? game;

                var text = record == null
                    ? null
                    : source.Resources.Single(item => item.Path == path).Text;

                return new { action = result, revision = record?.Revision, text, payload = record?.PayloadJson };
            }
            catch (RecordConflictException error)
            {
                return new { error = "conflict", revision = error.CurrentRevision };
            }
            catch (Exception error) when (error is ArgumentException or InvalidDataException or JsonException or PatchRejectedException)
            {
                return new { error = "invalid" };
            }
        }
    }
}
