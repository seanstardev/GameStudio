using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Holds filesystem admission across a workspace operation.</summary>
    internal sealed class WorkspaceFileLease : IWorkspaceLease
    {
        private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private FileStream? _handle;

        private WorkspaceFileLease(FileStream handle)
        {
            _handle = handle
                ?? throw new ArgumentNullException(nameof(handle));
        }

        public Task Completion
            => _completion.Task;

        internal static async Task<IWorkspaceLease> AcquireAsync(
            string root, string path, bool shared, bool wait, string name, CancellationToken cancellation)
        {
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();

                try
                {
                    var handle = await Task.Run(() =>
                    {
                        AtomicFileIO.Check(root, path);

                        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, shared
                            ? FileShare.ReadWrite
                            : FileShare.None);
                    }, cancellation).ConfigureAwait(false);

                    if (cancellation.IsCancellationRequested)
                    {
                        handle.Dispose();
                        cancellation.ThrowIfCancellationRequested();
                    }

                    return new WorkspaceFileLease(handle);
                }
                catch (IOException error) when ((error.HResult & 0xffff) == 32 || (error.HResult & 0xffff) == 33 || (error.HResult & 0xffff) == 11)
                {
                    if (wait == false)
                        throw new WorkspaceProjectInUseException(name, error);

                    await Task.Delay(25, cancellation).ConfigureAwait(false);
                }
            }
        }

        public void Dispose()
        {
            var handle = Interlocked.Exchange(ref _handle, null);

            if (handle == null)
                return;

            _ = Task.Run(() =>
            {
                try
                {
                    handle.Dispose();
                    _completion.TrySetResult(true);
                }
                catch (Exception error)
                {
                    _completion.TrySetException(error);
                }
            });
        }
    }
}
