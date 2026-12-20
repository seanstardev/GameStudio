using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal sealed class WorkspaceFixture : IDisposable
    {
        internal string Root { get; }
        internal byte[] Game { get; }
        internal FileWorkspaceStorage Storage { get; }
        internal ProjectWorkspace Workspace { get; }

        internal WorkspaceFixture()
        {
            Root = Path.Combine(AppContext.BaseDirectory, "private-workspace-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Game = Encoding.UTF8.GetBytes(ContainerCodec.Write(ContainerChecks.Fixture()));
            Storage = new FileWorkspaceStorage(Root);
            Workspace = new ProjectWorkspace(Storage, new EngineIdentitySource());
        }

        internal static void CheckFork(string folder, byte[] parent)
        {
            var bytes = File.ReadAllBytes(Path.Combine(folder, "game.html"));
            var original = ContainerCodec.Read(Encoding.UTF8.GetString(parent));
            var copy = ContainerCodec.Read(Encoding.UTF8.GetString(bytes));
            Program.Check(copy.GameUid != original.GameUid, "Independent games have distinct UIDs");
            var catalog = original.CopyCatalog();
            catalog["gameUid"] = copy.GameUid;
            Program.Check(ContainerCodec.WriteCatalog(catalog) == Encoding.UTF8.GetString(bytes),
                "Creation preserves the selected source with the new game identity");
            Program.Check(GameArchive.Expand(File.ReadAllBytes(Path.Combine(folder, "state", "base.html"))).AsSpan().SequenceEqual(bytes),
                "The fresh history starts at the exact created game");
        }

        internal static async Task<T> ExpectAsync<T>(Func<Task> work) where T : Exception
        {
            try
            {
                await work();
            }
            catch (T error)
            {
                Program.Check(true, "Expected workspace " + typeof(T).Name);

                return error;
            }

            throw new InvalidOperationException(
                "Expected workspace " + typeof(T).Name);
        }

        public void Dispose()
        {
            var parent = Path.GetDirectoryName(Path.GetFullPath(Root));
            var expected = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);

            if (string.Equals(parent, expected, StringComparison.OrdinalIgnoreCase) == false)
                throw new InvalidOperationException(
                    "Workspace fixture cleanup escaped its test output.");

            Directory.Delete(Root, true);
        }
    }
}
