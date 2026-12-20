using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    // Test executables without Avalonia use the same JS planner over a private pipe.
    internal sealed class TestUserPlanner : IRecordPlanner, IGameDocumentBridge
    {
        private static readonly Lazy<Process> Worker = new(Start);
        private static readonly SemaphoreSlim Gate = new(1, 1);

        internal static TestUserPlanner Instance { get; } = new();

        internal static PrivateRecordStore Create(IProjectStorage storage)
            => new PrivateRecordStore(storage) { UserPlanner = Instance };

        private static string Script([CallerFilePath] string file = "")
            => Path.Combine(Path.GetDirectoryName(file)!, "Browser", "user-plan-worker.mjs");

        private static Process Start()
        {
            var settings = new ProcessStartInfo("node")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                StandardInputEncoding = new UTF8Encoding(false),
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            settings.ArgumentList.Add(Script());

            return Process.Start(settings)
                ?? throw new IOException(
                    "Unable to start the test planner.");
        }

        public string ProcessDocument(string kind, string input, CancellationToken cancellation)
        {
            var reply = PlanAsync(new { kind, input }, cancellation).GetAwaiter().GetResult();

            if (kind is "read" or "catalog")
                return reply;

            return JsonSerializer.Deserialize<string>(reply)
                ?? throw new IOException(
                    "The test library returned an empty response.");
        }

        public Task<string> PlanDataAsync(DataSaveRequestDto request, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(request);

            return PlanAsync(request.ToInput(), cancellation);
        }

        public Task<string> PlanUserAsync(UserSaveRequestDto request, CancellationToken cancellation)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            return PlanAsync(request.ToInput(), cancellation);
        }

        private static async Task<string> PlanAsync(object input, CancellationToken cancellation)
        {
            await Gate.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                var worker = Worker.Value;
                await worker.StandardInput.WriteLineAsync(JsonSerializer.Serialize(input)).ConfigureAwait(false);

                return await worker.StandardOutput.ReadLineAsync().ConfigureAwait(false)
                    ?? throw new IOException(
                        "Test planner exited.");
            }
            finally
            {
                Gate.Release();
            }
        }
    }
}
