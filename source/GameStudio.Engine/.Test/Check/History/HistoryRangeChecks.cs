using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class HistoryRangeChecks
    {
        internal static async Task RunAsync()
        {
            await WholeChainPreflightAsync();

            await ChangedMetadataAsync();

            await QueuedAuthoringAsync();

            await FifoAndCancellationAsync();
        }

        private static async Task WholeChainPreflightAsync()
        {
            using var fixture = await MixedFixture.CreateAsync();
            var middle = "state/applied/" + fixture.Names[1];
            var record = XElement.Parse(fixture.Storage.Text(middle)!);

            record.Element("Undo")!.Value = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("unrelated"));
            fixture.Storage.Seed(middle, record.ToString(SaveOptions.DisableFormatting));
            var writes = fixture.Storage.Writes.Count;

            await ExpectAsync<InvalidDataException>(() => fixture.Session.PrepareHistoryAsync(HistoryDirectionEnum.Undo, fixture.Names));

            Program.Check(fixture.Storage.Text("game.html") == fixture.Final && fixture.Storage.Writes.Count == writes, "Broken middle snapshot rejects whole range before any write");
            Program.Expect<ArgumentException>(() => fixture.Session.PrepareHistoryAsync(HistoryDirectionEnum.Undo, Array.Empty<string>()));
            Program.Expect<ArgumentException>(() => fixture.Session.PrepareHistoryAsync(HistoryDirectionEnum.Undo, new[] { fixture.Names[0], fixture.Names[0] }));
        }

        private static async Task ChangedMetadataAsync()
        {
            using var fixture = await MixedFixture.CreateAsync();
            using var prepared = await fixture.Session.PrepareHistoryAsync(HistoryDirectionEnum.Undo, fixture.Names);
            var path = "state/applied/" + fixture.Names[1];
            var record = XElement.Parse(fixture.Storage.Text(path)!);

            record.Element("Metadata")!.Element("Summary")!.Value = "Externally changed";
            fixture.Storage.Seed(path, record.ToString(SaveOptions.DisableFormatting));
            var error = await ExpectAsync<ProjectMutationException>(() => prepared.CommitAsync());

            Program.Check(error.Result.Completed == 1 && error.Result.HistoryName == fixture.Names[1], "Changed second journal stops after exactly one committed step");
            Program.Check(error.Result.Outcome == MutationOutcomeEnum.PartiallyCommitted, "Known completed range prefix is distinct from an uncertain write");
            var rows = await fixture.Session.ReadHistoryAsync();

            Program.Check(rows[0].State == HistoryStateEnum.Undone && rows[1].State == HistoryStateEnum.Applied, "Metadata mismatch never mutates affected history entry");
        }

        private static async Task QueuedAuthoringAsync()
        {
            using var fixture = await MixedFixture.CreateAsync();
            using var prepared = await fixture.Session.PrepareHistoryAsync(HistoryDirectionEnum.Undo, fixture.Names);
            var queued = fixture.Session.WriteAuthoredAsync("later", "{\"ok\":true}", null);

            Program.Check(queued.IsCompleted == false, "Authored write queues behind prepared range");
            await prepared.CommitAsync();

            await queued;

            var rows = await fixture.Session.ReadHistoryAsync();

            Program.Check(rows.All(row => fixture.Names.Contains(row.Name) == false), "Queued authoring invalidates redo only after the whole Undo range commits");
            Program.Check((await fixture.Session.ReadAuthoredAsync()).Single().Key == "later", "Queued authoring starts from fully restored game");
        }

        private static async Task FifoAndCancellationAsync()
        {
            var storage = new MemoryProjectStorage();

            storage.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
            using var session = await ProjectSession.OpenAsync(storage);
            using var hold = await session.PreparePatchAsync("diff-hold", Patch("b", "B"));
            var first = session.ApplyAsync("diff-first", Patch("a", "A"));
            var conflict = session.ApplyAsync("diff-conflict", Patch("a", "Z"));
            var last = session.ApplyAsync("diff-last", Patch("c", "C"));
            using var cancellation = new CancellationTokenSource();
            var cancelled = session.PreparePatchAsync("diff-cancel", Patch("c", "D"), cancellation.Token);

            cancellation.Cancel();
            await hold.CommitAsync();

            await first;

            await ExpectAsync<PatchRejectedException>(() => conflict);

            await last;

            await ExpectAsync<OperationCanceledException>(() => cancelled);

            Program.Check((await session.ReadHistoryAsync()).Select(row => row.Name).SequenceEqual(new[] { "diff-last.xml", "diff-first.xml", "diff-hold.xml" }), "Invocation order survives worker scheduling, rejection and cancellation");
            var text = ContainerCodec.Read(storage.Text("game.html")!).Resources.Single(resource => resource.Path == "x.js").Text;

            Program.Check(text == "A\nB\nC\n", "Nonoverlapping changes survive a conflicting middle request");
            using var next = await session.PreparePatchAsync("diff-after-cancel", Patch("C", "D"));

            Program.Check(next.Kind == ProjectChangeKindEnum.Patch, "Cancelled queue admission does not strand semaphore");
        }

        private static string Patch(string before, string after)
            => "*** Begin Patch\n*** Update File: x.js\n@@\n-" + before + "\n+" + after + "\n*** End Patch\n";

        private static async Task<T> ExpectAsync<T>(Func<Task> operation) where T : Exception
        {
            try
            {
                await operation();
            }
            catch (T error)
            {
                Program.Check(true, "Expected " + typeof(T).Name);

                return error;
            }

            throw new InvalidOperationException(
                "Expected " + typeof(T).Name);
        }

        private sealed class MixedFixture : IDisposable
        {
            internal MemoryProjectStorage Storage { get; }
            internal ProjectSession Session { get; }
            internal string[] Names { get; }
            internal string Final { get; }

            private MixedFixture(MemoryProjectStorage storage, ProjectSession session, string[] names, string final)
            {
                Storage = storage;
                Session = session;
                Names = names;
                Final = final;
            }

            internal static async Task<MixedFixture> CreateAsync()
            {
                var storage = new MemoryProjectStorage();

                storage.Seed("game.html", ContainerCodec.Write(ContainerChecks.Fixture()));
                var session = await ProjectSession.OpenAsync(storage);
                session.DataPlanner = TestUserPlanner.Instance;

                await session.ApplyAsync("diff-source", Patch("b", "B"));

                await session.WriteAuthoredAsync("layout", "{\"x\":1}", null);

                await session.WriteAuthoredAsync("config", "{\"speed\":2}", null);

                var names = (await session.ReadHistoryAsync()).Select(row => row.Name).ToArray();

                return new MixedFixture(storage, session, names, storage.Text("game.html")!);
            }

            public void Dispose()
                => Session.Dispose();
        }
    }
}
