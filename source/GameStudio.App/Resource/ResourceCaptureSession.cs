using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    // One unsaved capture owns its staging until the preview closes, independently of tab selection.
    /// <summary>Coordinates the lifetime of a resource capture.</summary>
    internal sealed class ResourceCaptureSession : IAsyncDisposable
    {
        private readonly ResourceLibraryStore _library;
        private readonly CancellationTokenSource _lifetime = new(TimeSpan.FromMinutes(2));
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _disposed;
        public string Id { get; } = "resource-" + Guid.NewGuid().ToString("N");
        public string ProjectName { get; private set; }
        public string Agent { get; }
        public ResourceBundleDto? Bundle { get; private set; }
        public bool CheckForDiff { get; init; }

        public async Task<IReadOnlyList<DiffClipboardMatchDto>> FindDiffsAsync(IReadOnlyList<DiffClipboardRequestDto> requests)
        {
            if (!CheckForDiff || requests.Count == 0 || Bundle == null || Bundle.Files[0].Bytes > DiffClipboardParser.MaxTextCharacters * 4L)
                return Array.Empty<DiffClipboardMatchDto>();

            var file = Bundle.Files[0];
            return await Task.Run(() =>
            {
                try
                {
                    var text = OriginalText
                        ?? File.ReadAllText(file.Path, new UTF8Encoding(false, true));

                    if (!text.Contains("GAMESTUDIO_DIFF_BEGIN:", StringComparison.Ordinal) || text.Contains('\0'))
                        return Array.Empty<DiffClipboardMatchDto>();

                    return DiffClipboardParser.Read(GameStudio.Core.Response.PatchResponse.Normalize(text), requests, 0);
                }
                catch (DecoderFallbackException)
                {
                    return Array.Empty<DiffClipboardMatchDto>();
                }
            }, Cancellation);
        }

        public string? OriginalText { get; private set; }
        public Task Ready
            => _ready.Task;
        public CancellationToken Cancellation
            => _lifetime.Token;

        public ResourceCaptureSession(ResourceLibraryStore library, string projectName, string agent)
        {
            _library = library
                ?? throw new ArgumentNullException(nameof(library));

            ProjectName = projectName
                ?? throw new ArgumentNullException(nameof(projectName));

            Agent = agent
                ?? throw new ArgumentNullException(nameof(agent));
        }

        public void SetProjectName(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            ProjectName = name;
        }

        public Task<string> CreateStagingAsync()
            => _library.CreateStagingAsync(Id, Cancellation);

        public async Task CompleteAsync(string filename, string name, bool selectedText = false)
        {
            Bundle = await _library.CompleteCaptureAsync(Id, name, Agent, filename, Cancellation);
            if (selectedText || Bundle.Files[0].MediaType is "text/plain" or "text/markdown")
            {
                if (Bundle.Files[0].Bytes <= 1024 * 1024)
                    OriginalText = await File.ReadAllTextAsync(Bundle.Files[0].Path, Encoding.UTF8, Cancellation);
            }
            _lifetime.CancelAfter(Timeout.InfiniteTimeSpan);
            _ready.TrySetResult();
        }

        public void Fail(Exception error)
        {
            ArgumentNullException.ThrowIfNull(error);
            _ready.TrySetException(error);
        }

        public async Task SaveAsync(string name, bool global, string? text)
        {
            var bundle = Bundle
                ?? throw new InvalidOperationException(
                    "The resource has not finished downloading.");

            if (OriginalText != null && text != null)
                bundle = await _library.UpdateCaptureTextAsync(bundle, text, Cancellation);

            Bundle = await _library.SaveAsync(bundle, name, global
                ? null
                : ProjectName, Cancellation);
        }

        public void Cancel()
        {
            if (_disposed == false)
                _lifetime.Cancel();
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
                return;
            _lifetime.Cancel();
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await _library.DiscardAsync(Id);

                    break;
                }
                catch (IOException) when (attempt < 3)
                {
                    await Task.Delay(100 * (attempt + 1));
                }
            }
            _disposed = true;
            _lifetime.Dispose();
        }
    }
}
