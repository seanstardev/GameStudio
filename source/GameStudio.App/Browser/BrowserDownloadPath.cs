using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    // Chromium may append .crdownload. Only the browser-facing name needs to be short.
    /// <summary>Owns the local path used while a browser download is in progress.</summary>
    internal sealed class BrowserDownloadPath : IDisposable
    {
        private readonly string _destination;
        private readonly DirectoryInfo? _temporary;

        public string FilePath { get; }

        public BrowserDownloadPath(string destination)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(destination);
            if (Path.IsPathFullyQualified(destination) == false)
                throw new ArgumentException("A download requires an absolute staging path.", nameof(destination));

            _destination = destination;
            FilePath = destination;
            if (OperatingSystem.IsWindows() && destination.Length + ".crdownload".Length >= 260)
            {
                _temporary = Directory.CreateTempSubdirectory("GS-");
                FilePath = Path.Combine(_temporary.FullName, "download.tmp");
            }
        }

        public Task FinishAsync(CancellationToken cancellation)
        {
            if (_temporary == null)
                return Task.CompletedTask;

            return Task.Run(() => File.Move(FilePath, _destination), cancellation);
        }

        public void Dispose()
        {
            if (_temporary == null)
                return;

            try { _temporary.Delete(true); }
            catch (IOException) { /* A cancelled browser download may still hold the temporary file. */ }
            catch (UnauthorizedAccessException) { /* Do not replace the original error during teardown. */ }
        }
    }
}
