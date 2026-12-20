using System;
using System.IO;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Seeds an isolated workspace with the game states exercised by the recovery launch profile.</summary>
    internal static class RecoveryScenario
    {
        public static async Task SeedAsync(string root, AppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            var names = new[] { "Lantern", "Harbour", "Orchard", "Summit", "Meadow", "Lighthouse" };
            foreach (var name in names)
            {
                NativeWorkspaceAdapter.Create(root, name);
                var folder = NativeWorkspaceAdapter.GameFolder(root, name);
                var file = Path.Combine(folder, "game.html");
                var original = File.ReadAllBytes(file);
                using (var session = await ProjectSession.OpenAsync(new FileProjectStorage(folder)).ConfigureAwait(false))
                {
                    session.DataPlanner = ContainerCodec.Bridge as IDataSavePlanner;
                    await session.WriteAuthoredAsync("layout", "{\"x\":1}", null).ConfigureAwait(false);
                    if (name is "Harbour" or "Lighthouse")
                    {
                        await session.WriteAuthoredAsync("extra", "{}", null).ConfigureAwait(false);
                        original = File.ReadAllBytes(file);
                        var rows = await session.ReadHistoryAsync().ConfigureAwait(false);
                        await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { rows[0].Name }).ConfigureAwait(false);
                    }
                }

                switch (name)
                {
                    case "Harbour":
                    case "Lighthouse":
                        File.WriteAllBytes(file, original);
                        break;
                    case "Orchard":
                        File.WriteAllText(file, "Incomplete game " + WorkspaceId(original));
                        break;
                    case "Summit":
                        File.Copy(Path.Combine(NativeWorkspaceAdapter.GameFolder(root, names[0]), "game.html"), file, true);
                        break;
                    case "Meadow":
                        File.Delete(file);
                        break;
                }
            }
            settings.SaveOpenGames(root, names[..5], names[0]);
        }

        private static string WorkspaceId(byte[] bytes)
            => ContainerCodec.Read(System.Text.Encoding.UTF8.GetString(bytes)).GameUid;
    }
}
