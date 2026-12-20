using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Applies retention limits to workspace logs and drains outstanding cleanup at shutdown.</summary>
    internal sealed class LogRetention
    {
        public const int MaximumFiles = 5000;
        public const long MaximumBytes = 100L * 1024 * 1024;
        private readonly string _root;
        private readonly string _directory;
        private readonly int _maximumFiles;
        private readonly long _maximumBytes;
        private readonly TimeSpan _interval;
        private readonly CancellationTokenSource _stop = new();
        private readonly object _gate = new();
        private readonly Task _worker;

        private readonly TaskCompletionSource<LogRetentionResultDto> _startup =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private Task? _completion;

        public Task<LogRetentionResultDto> StartupCompletion
            => _startup.Task;

        public LogRetention(string root, int maximumFiles = MaximumFiles, long maximumBytes = MaximumBytes,
            TimeSpan? interval = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            if (maximumFiles < 2)
                throw new ArgumentOutOfRangeException(nameof(maximumFiles));
            if (maximumBytes < 16384)
                throw new ArgumentOutOfRangeException(nameof(maximumBytes));

            _root = Path.GetFullPath(root);
            _directory = Path.Combine(_root, "logs");
            _maximumFiles = maximumFiles;
            _maximumBytes = maximumBytes;

            _interval = interval
                ?? TimeSpan.FromMinutes(5);

            if (_interval <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(interval));

            _worker = Task.Run(RunAsync);
        }

        public Task StopAsync()
        {
            lock (_gate)
                return _completion ??= Task.Run(StopCoreAsync);
        }

        private async Task RunAsync()
        {
            try
            {
                while (true)
                {
                    var result = await SweepAsync(_stop.Token);
                    _startup.TrySetResult(result);

                    if (result.DeletedFiles > 0 || result.Error != null)
                    {
                        var log = new AppLog(_root);
                        log.TryWrite("log-retention", JsonSerializer.Serialize(result));
                    }

                    await Task.Delay(_interval, _stop.Token);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                _startup.TrySetCanceled(_stop.Token);
            }
        }

        private async Task StopCoreAsync()
        {
            try
            {
                await _stop.CancelAsync();

                await _worker;
            }
            catch (Exception error)
            {
                var log = new AppLog(_root);
                log.TryWrite("log-retention-failure", error.GetType().Name);
            }
            finally
            {
                _stop.Dispose();
            }
        }

        private bool SafeDirectory()
        {
            foreach (var path in new[] { _root, _directory })
                if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    return false;

            return true;
        }

        private async Task<LogRetentionResultDto> SweepAsync(CancellationToken cancellation)
        {
            var files = new List<FileInfo>();
            var skipped = 0;

            try
            {
                if (SafeDirectory() == false)
                    return new LogRetentionResultDto(0, 0, 0, 0, 0, 0, 0, "linked-directory");
                if (File.Exists(_directory))
                    return new LogRetentionResultDto(0, 0, 0, 0, 0, 0, 0, "not-directory");
                if (Directory.Exists(_directory) == false)
                    return new LogRetentionResultDto(0, 0, 0, 0, 0, 0, 0, null);

                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = false,
                    IgnoreInaccessible = false,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Directory
                };

                foreach (var file in new DirectoryInfo(_directory).EnumerateFiles("log-*.txt", options))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (Regex.IsMatch(file.Name, "\\Alog-[A-Za-z0-9-]+\\.txt\\z", RegexOptions.CultureInvariant))
                        files.Add(file);
                }

                var bytes = files.Sum(file => file.Length);
                var remaining = files.Count;
                var remainingBytes = bytes;
                var deleted = 0;
                var deletedBytes = 0L;

                if (remaining <= _maximumFiles && remainingBytes <= _maximumBytes)
                    return new LogRetentionResultDto(files.Count, bytes, remaining, remainingBytes, 0, 0, 0, null);

                // Leave room for the one cleanup report this pass may create.
                foreach (var file in files.OrderBy(file => file.LastWriteTimeUtc).ThenBy(file => file.Name, StringComparer.Ordinal))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (remaining <= _maximumFiles - 1 && remainingBytes <= _maximumBytes - 8192)
                        break;

                    try
                    {
                        if (SafeDirectory() == false
                            || string.Equals(Path.GetDirectoryName(file.FullName), _directory, StringComparison.OrdinalIgnoreCase) == false)
                            return new LogRetentionResultDto(files.Count, bytes, remaining, remainingBytes, deleted, deletedBytes, skipped, "scope-changed");

                        var current = new FileInfo(file.FullName);
                        if ((current.Attributes & FileAttributes.ReparsePoint) != 0
                            || current.LastWriteTimeUtc != file.LastWriteTimeUtc || current.Length != file.Length)
                        {
                            skipped++;

                            continue;
                        }

                        File.Delete(file.FullName);
                        remaining--;
                        remainingBytes -= file.Length;
                        deletedBytes += file.Length;
                        deleted++;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        skipped++;
                    }

                    if ((deleted + skipped) % 100 == 0)
                        await Task.Delay(20, cancellation);
                }

                return new LogRetentionResultDto(files.Count, bytes, remaining, remainingBytes, deleted, deletedBytes, skipped, null);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return new LogRetentionResultDto(files.Count, 0, files.Count, 0, 0, 0, skipped, error.GetType().Name);
            }
        }
    }
}
