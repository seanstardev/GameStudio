using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ScopedStreamChecks
    {
        internal static async Task RunAsync()
        {
            var memory = new MemoryProjectStorage();
            memory.Seed("game.html", "streamed game");
            var storage = new StreamStorage(memory);
            var scope = new ProjectStorageScope(storage);
            var stream = await scope.OpenReadAsync("game.html");

            Program.Check(stream != null && storage.StreamReads == 1 && storage.BufferedReads == 0,
                "Workspace scope must retain streaming without materialising the resource");
            scope.Dispose();

            Program.Check(scope.Completion.IsCompleted == false && stream!.ReadByte() == 's',
                "An owned stream must keep closed workspace storage alive until disposal");
            Program.Expect<ObjectDisposedException>(() => scope.OpenReadAsync("game.html"));
            Program.Expect<NotSupportedException>(() => stream!.WriteByte(0));
            stream!.Dispose();
            stream.Dispose();

            await scope.Completion.WaitAsync(TimeSpan.FromSeconds(5));

            using var admitted = new ProjectStorageScope(storage);
            var mutation = await admitted.AcquireMutationAsync();
            admitted.Dispose();
            using var verification = await admitted.OpenReadAsync("game.html");

            Program.Check(verification!.ReadByte() == 's', "An admitted mutation retains verification reads during close");
            mutation.Dispose();
            await mutation.Completion;

            Program.Check(admitted.Completion.IsCompleted == false, "Closing must also drain verification stream handles");
            verification.Dispose();
            await admitted.Completion.WaitAsync(TimeSpan.FromSeconds(5));

            using var fallback = new ProjectStorageScope(new BlockingStorage(memory));
            using var copied = await fallback.OpenReadAsync("game.html");

            Program.Check(copied!.ReadByte() == 's' && copied.CanWrite == false,
                "Storage without streaming retains the bounded read-only fallback");

            using var missing = new ProjectStorageScope(storage);
            Program.Check(await missing.OpenReadAsync("user/missing.json") == null, "Missing streams return no resource");
            missing.Dispose();
            await missing.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        }

        private sealed class StreamStorage : IProjectStorage, IProjectStreamStorage
        {
            private readonly MemoryProjectStorage _inner;
            internal int StreamReads { get; private set; }
            internal int BufferedReads { get; private set; }

            internal StreamStorage(MemoryProjectStorage inner)
            {
                _inner = inner
                    ?? throw new ArgumentNullException(nameof(inner));
            }

            public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellation = default)
            {
                StreamReads++;

                return _inner.OpenReadAsync(path, cancellation);
            }

            public Task<byte[]?> ReadAsync(string path, CancellationToken cancellation = default)
            {
                BufferedReads++;

                return _inner.ReadAsync(path, cancellation);
            }

            public Task<ProjectResourceInfoDto?> InspectAsync(string path, CancellationToken cancellation = default)
                => _inner.InspectAsync(path, cancellation);

            public Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken cancellation = default)
                => _inner.ListAsync(directory, cancellation);

            public Task<IProjectMutation> AcquireMutationAsync(CancellationToken cancellation = default)
                => _inner.AcquireMutationAsync(cancellation);
        }
    }
}
