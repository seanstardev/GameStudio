using System;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class StorageProtocolChecks
    {
        internal static async Task RunAsync()
        {
            var session = new StorageProtocolSession();

            session.Launch("session-1");
            var deep = new string('[', 64) + "0" + new string(']', 64);
            var request = Request("limit").Replace("{\"x\":1}", deep);

            var limit = await session.AcceptAsync(request);

            Program.Check(limit?.Request.PayloadJson == deep, "The request envelope leaves room for a full-depth payload");

            var result = await session.CompleteAsync(limit!, true, "{\"records\":[{\"payload\":" + deep + "}]}");

            Program.Check(result != null && result.Contains(deep), "The reply envelope preserves a full-depth payload");

            var original = await session.AcceptAsync(Request("original"));

            Program.Check(original != null && session.Begin(original).Status == StorageAdmissionEnum.Run, "Validated mutation is admitted once");
            Program.Check(session.Begin(original!).Status == StorageAdmissionEnum.Pending, "Pending mutation is never executed twice");
            var reply = await session.CompleteAsync(original!, true, "{\"revision\":\"committed\"}");
            var repeat = session.Begin(original!);

            Program.Check(repeat.Status == StorageAdmissionEnum.Replay && repeat.ReplyJson == reply, "Repeated completed request returns exact committed result");

            var ackJson = new JsonObject
            {
                ["channel"] = StorageRequestPolicy.Channel,
                ["sessionId"] = "session-1",
                ["requestId"] = "ack-original",
                ["action"] = "ack",
                ["targetRequestId"] = "original"
            }.ToJsonString();

            var ack = await session.AcceptAsync(ackJson);

            Program.Check(session.Acknowledge(ack!), "Acknowledgement releases only completed receipt");

            for (var index = 0; index < 32; index++)
            {
                var context = await session.AcceptAsync(Request("pending-" + index));

                Program.Check(session.Begin(context!).Status == StorageAdmissionEnum.Run, "Bounded pending mutation admitted");
            }

            var overflow = await session.AcceptAsync(Request("overflow"));
            Program.Expect<StorageProtocolException>(() => session.Begin(overflow!));
            session.End();

            Program.Check(session.Begin(original!).Status == StorageAdmissionEnum.Stale, "Hard session cutoff invalidates accepted requests");
            Program.Check(await session.CompleteAsync(original!, true, "{}") == null, "Late completion cannot reply into a replacement frame");
            session.Launch("session-1");

            Program.Check(session.Begin(original!).Status == StorageAdmissionEnum.Stale, "Even reused visible session ID cannot resurrect old context");
            var fresh = await session.AcceptAsync(Request("fresh"));

            Program.Check(session.Begin(fresh!).Status == StorageAdmissionEnum.Run, "Launch clears old uncertain receipts for a new frame generation");
            Program.Check(await session.AcceptAsync(Request("foreign").Replace("session-1", "other")) == null, "Foreign session is ignored before storage admission");
            Program.Check(await session.AcceptAsync("not json") == null, "Malformed transport is ignored without IO");
            var unsupported = JsonNode.Parse(Request("unsafe"))!.AsObject();

            unsupported["path"] = "../escape";
            Program.Expect<StorageProtocolException>(() => StorageRequestPolicy.Parse(unsupported.ToJsonString(), "session-1"));
            unsupported.Remove("path");
            unsupported.Remove("expectedRevision");
            Program.Expect<StorageProtocolException>(() => StorageRequestPolicy.Parse(unsupported.ToJsonString(), "session-1"));
            unsupported["expectedRevision"] = null;
            unsupported["receipt"] = false;
            Program.Expect<StorageProtocolException>(() => StorageRequestPolicy.Parse(unsupported.ToJsonString(), "session-1"));
            var batch = new JsonObject { ["records"] = new JsonArray(new string('x', 3 * 1024 * 1024)) }.ToJsonString();
            var batchReply = await session.CompleteAsync(fresh!, true, batch);

            Program.Check(batchReply != null && batchReply.Length > 3 * 1024 * 1024,
                "Initial-batch replies can exceed the individual record allowance");
            var oversized = new JsonObject { ["records"] = new string('x', 10 * 1024 * 1024) }.ToJsonString();

            try
            {
                await session.CompleteAsync(fresh!, true, oversized);
                throw new InvalidOperationException(
                    "An oversized protocol reply was accepted.");
            }
            catch (ArgumentException)
            {
                Program.Check(true, "Replies retain a separate bounded initial-batch allowance");
            }

            var retired = JsonNode.Parse(Request("retired"))!.AsObject();
            retired["kind"] = "settings";
            Program.Expect<StorageProtocolException>(() => StorageRequestPolicy.Parse(retired.ToJsonString(), "session-1"));
            retired["kind"] = "data";
            retired["historyKind"] = "editor";
            Program.Expect<StorageProtocolException>(() => StorageRequestPolicy.Parse(retired.ToJsonString(), "session-1"));
            Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidateFile("storage/user/slot-1.json"));
            Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidateDirectory("storage/user"));

            var foreignOwner = new StorageProtocolSession();

            foreignOwner.Launch("session-1");
            Program.Check(foreignOwner.Begin(fresh!).Status == StorageAdmissionEnum.Stale, "Context cannot cross protocol owners");
        }

        private static string Request(string id)
            => new JsonObject
            {
                ["channel"] = StorageRequestPolicy.Channel,
                ["sessionId"] = "session-1",
                ["requestId"] = id,
                ["action"] = "save",
                ["kind"] = "data",
                ["key"] = "layout",
                ["payload"] = new JsonObject { ["x"] = 1 },
                ["expectedRevision"] = null,
                ["receipt"] = true
            }.ToJsonString();
    }
}
