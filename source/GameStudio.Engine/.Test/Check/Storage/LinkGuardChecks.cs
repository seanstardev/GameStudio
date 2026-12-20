using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class LinkGuardChecks
    {
        internal static async Task RunAsync()
        {
            var parent = Path.Combine(AppContext.BaseDirectory, "private-links-" + Guid.NewGuid().ToString("N"));
            var project = Path.Combine(parent, "project");
            var outside = Path.Combine(parent, "outside");
            var link = Path.Combine(project, "user");
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            Directory.CreateDirectory(outside);

            try
            {
                await File.WriteAllTextAsync(Path.Combine(outside, "slot-1.json"), "outside");
                Directory.CreateSymbolicLink(link, outside);
                var store = new FileProjectStorage(project);

                Program.Expect<UnauthorizedAccessException>(() => new FileProjectStorage(link));
                await RejectedAsync(() => store.ReadAsync("user/slot-1.json"));

                await RejectedAsync(() => store.OpenReadAsync("user/slot-1.json"));

                await RejectedAsync(() => store.InspectAsync("user/slot-1.json"));

                await RejectedAsync(() => store.ListAsync("user"));
                var mutation = await store.AcquireMutationAsync();

                try
                {
                    await RejectedAsync(() => mutation.ReplaceAsync("user/slot-1.json", Encoding.UTF8.GetBytes("bad"), null));

                    await RejectedAsync(() => mutation.DeleteAsync("user/slot-1.json", "bad"));
                }
                finally
                {
                    mutation.Dispose();

                    await mutation.Completion;
                }

                Program.Check(await File.ReadAllTextAsync(Path.Combine(outside, "slot-1.json")) == "outside", "Reparse guards preserve the linked destination across every storage operation");
            }
            finally
            {
                if (Directory.Exists(link))
                {
                    if ((File.GetAttributes(link) & FileAttributes.ReparsePoint) == 0)
                        throw new InvalidOperationException(
                            "Expected owned fixture link before unlinking.");

                    Directory.Delete(link);
                }

                if (Path.GetDirectoryName(Path.GetFullPath(parent)) != Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar))
                    throw new InvalidOperationException(
                        "Link fixture cleanup escaped its output directory.");

                Directory.Delete(parent, true);
            }
        }

        private static async Task RejectedAsync(Func<Task> work)
        {
            try
            {
                await work();
            }
            catch (UnauthorizedAccessException)
            {
                Program.Check(true, "Linked storage path rejected");

                return;
            }

            throw new InvalidOperationException(
                "Expected linked path rejection.");
        }
    }
}
