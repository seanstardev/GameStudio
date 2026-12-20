using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class UserSaveProfile
    {
        internal static async Task RunAsync()
        {
            var fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Games");

            // The archived Willowmere fixture predates the current Data key contract.
            foreach (var name in new[] { "template.html", "virtual-village.html" })
            {
                var root = Directory.CreateTempSubdirectory();

                try
                {
                    File.Copy(Path.Combine(fixtures, name), Path.Combine(root.FullName, "game.html"));

                    var store = TestUserPlanner.Create(new FileProjectStorage(root.FullName));

                    await store.ReadInitialAsync();

                    string? revision = null;
                    var times = new double[60];
                    var allocated = 0L;

                    for (var i = -5; i < times.Length; i++)
                    {
                        var before = GC.GetTotalAllocatedBytes(true);
                        var start = Stopwatch.GetTimestamp();

                        var saved = await store.WriteAsync("user", "slot-1", i.ToString(System.Globalization.CultureInfo.InvariantCulture), revision);

                        revision = saved.Record!.Revision;

                        if (i >= 0)
                        {
                            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                            allocated += GC.GetTotalAllocatedBytes(true) - before;
                        }
                    }

                    Array.Sort(times);

                    Console.WriteLine($"{name} n={times.Length} median={times[29]:F2}ms p95={times[56]:F2}ms allocated={allocated / times.Length} B/save");
                }
                finally
                {
                    root.Delete(true);
                }
            }
        }
    }
}
