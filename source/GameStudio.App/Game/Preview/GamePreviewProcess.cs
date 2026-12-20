using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App
{
    /// <summary>Tracks the preview browser process and cleanup of its temporary profile.</summary>
    internal sealed class GamePreviewProcess : IDisposable
    {
        private static readonly ConcurrentDictionary<Task, byte> Starting = new();
        private static readonly ConcurrentDictionary<GamePreviewProcess, Task> TemporaryProfiles = new();

        private readonly Process _process;
        private readonly DateTime _started;
        private readonly CoreWebView2Environment _environment;
        private readonly string _profilePath;

        private readonly TaskCompletionSource<bool> _cleanup = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ProfileCleanup
            => _cleanup.Task;

        public event Action<Exception>? CleanupFailedEvt;

        public int Id { get; }

        public GamePreviewProcess(CoreWebView2 core, string profilePath, bool temporary = false)
        {
            ArgumentNullException.ThrowIfNull(core);
            ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
            var profile = new DirectoryInfo(Path.GetFullPath(profilePath));
            if (Guid.TryParseExact(profile.Name, "N", out _) == false || profile.Parent?.Name != "game")
                throw new ArgumentException(
                    "Only a private game-session cache can be owned and reclaimed.", nameof(profilePath));

            _profilePath = profile.FullName;
            _environment = core.Environment;
            Id = checked((int)core.BrowserProcessId);
            _process = Process.GetProcessById(Id);
            _started = _process.StartTime;
            // Retain the actual process handle before any asynchronous termination.
            _ = _process.Handle;
            if (temporary)
                TemporaryProfiles.TryAdd(this, ProfileCleanup);

            _environment.BrowserProcessExited += OnBrowserExited;
        }

        public static async Task TrackStartupAsync(Task startup)
        {
            ArgumentNullException.ThrowIfNull(startup);
            Starting.TryAdd(startup, 0);

            try { await startup; }
            finally { Starting.TryRemove(startup, out _); }
        }

        public static async Task DrainTemporaryAsync()
        {
            await Task.WhenAll(Starting.Keys);

            await Task.WhenAll(TemporaryProfiles.Values);
        }

        public static string Profile(string sessionId)
        {
            if (Guid.TryParseExact(sessionId, "N", out _) == false)
                throw new ArgumentException(
                    "A game browser profile requires its native project session identity.", nameof(sessionId));

            return Path.Combine("game", sessionId);
        }

        public static void PrepareProfile(string profilePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
            CheckLinks();
            Directory.CreateDirectory(profilePath);
            CheckLinks();

            void CheckLinks()
            {
                for (var directory = new DirectoryInfo(profilePath); directory != null; directory = directory.Parent)
                {
                    if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException(
                            "A private game browser profile must not traverse a filesystem link.");
                }
            }
        }

        public Task StopAsync()
        {
            return Task.Run(() =>
            {
                if (_process.HasExited)
                    return;
                if (_process.StartTime != _started)
                    throw new InvalidOperationException(
                        "The game preview process identity changed; no process was stopped.");

                _process.Kill(entireProcessTree: true);
                _process.WaitForExit();
            });
        }

        public void Dispose()
        {
            _process.Dispose();
            // Keep the one exit subscription until WebView2 releases this private collection.
            // It owns cache reclamation after normal close as well as explicit Stop.
        }

        private void OnBrowserExited(object? sender, CoreWebView2BrowserProcessExitedEventArgs args)
        {
            if (args.BrowserProcessId != Id)
                return;

            _environment.BrowserProcessExited -= OnBrowserExited;
            _ = CleanupProfileAsync();
        }

        public static async Task RemoveCacheAsync(string profilePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
            var profile = new DirectoryInfo(profilePath);
            if (Guid.TryParseExact(profile.Name, "N", out _) == false || profile.Parent?.Name != "game")
                throw new ArgumentException("Expected a private game-session cache.", nameof(profilePath));

            // The host can close after environment creation but before WebView2 returns a controller.
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await Task.Run(Remove);

                    return;
                }
                catch (Exception error) when (attempt < 30 && error is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(100);
                }
            }

            void Remove()
            {
                if (Directory.Exists(profilePath) == false)
                    return;

                var pending = new Stack<DirectoryInfo>();
                pending.Push(new DirectoryInfo(profilePath));
                while (pending.TryPop(out var directory))
                {
                    if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException(
                            "A private browser cache contains a filesystem link; cleanup was refused.");
                    foreach (var child in directory.EnumerateFileSystemInfos())
                    {
                        if ((child.Attributes & FileAttributes.ReparsePoint) != 0)
                            throw new IOException(
                                "A private browser cache contains a filesystem link; cleanup was refused.");
                        if (child is DirectoryInfo childDirectory)
                            pending.Push(childDirectory);
                    }
                }
                Directory.Delete(profilePath, true);
            }
        }

        private async Task CleanupProfileAsync()
        {
            try
            {
                await RemoveCacheAsync(_profilePath);
            }
            catch (Exception error)
            {
                CleanupFailedEvt?.Invoke(error);
            }
            finally
            {
                _cleanup.TrySetResult(true);
                TemporaryProfiles.TryRemove(this, out _);
            }
        }
    }
}
