using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameStudio.Engine;
using SkiaSharp;

namespace GameStudio.App
{
    internal sealed class SnapshotImageView : Border
    {
        private static readonly SemaphoreSlim Loads = new(2, 2);
        private readonly Func<CancellationToken, Task<byte[]>> _read = null!;

        private readonly int _maximumEdge;
        private readonly bool _crop;
        private CancellationTokenSource? _loading;
        private Bitmap? _bitmap;
        public string? Sha256 { get; private set; }
        public event Action<string?>? LoadedEvt;

        public SnapshotImageView(GameSnapshotDto snapshot, ProjectSnapshotStore store, int maximumEdge = 2048, bool crop = false) : this(maximumEdge, crop)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            ArgumentNullException.ThrowIfNull(store);
            _read = cancellation => store.ReadAsync(snapshot, cancellation);
        }

        public SnapshotImageView(string hash, ProjectSnapshotStore store) : this(160, true)
        {
            ArgumentNullException.ThrowIfNull(store);
            ArgumentException.ThrowIfNullOrWhiteSpace(hash);

            _read = async cancellation => await Task.Run(() => store.ReadRetainedAsync(hash, cancellation), cancellation)
                ?? throw new IOException("This snap is missing.");
        }

        private SnapshotImageView(int maximumEdge, bool crop)
        {
            if (maximumEdge < 1 || maximumEdge > 4096)
                throw new ArgumentOutOfRangeException(nameof(maximumEdge));
            _maximumEdge = maximumEdge;
            _crop = crop;
            base.Background = StudioTheme.Brush("#0B1625");
            base.CornerRadius = new CornerRadius(8);
            base.ClipToBounds = true;
            base.Child = StudioIcons.Create(StudioIcons.Camera, StudioTheme.Brush("#7895B4"), 30);

            base.AttachedToVisualTree += async (_, _) =>
            {
                _loading = new CancellationTokenSource();
                await LoadAsync(_loading.Token);
            };

            base.DetachedFromVisualTree += (_, _) =>
            {
                _loading?.Cancel();
                _loading?.Dispose();
                _loading = null;
                Sha256 = null;
                base.Child = null;
                _bitmap?.Dispose();
                _bitmap = null;
            };
        }

        private async Task LoadAsync(CancellationToken cancellation)
        {
            var admitted = false;

            try
            {
                await Loads.WaitAsync(cancellation);
                admitted = true;
                var bytes = await _read(cancellation);
                var hash = await Task.Run(() => ContentIdentity.Hash(bytes), cancellation);

                var bitmap = await Task.Run(() =>
                {
                    using var data = SKData.CreateCopy(bytes);

                    using var codec = SKCodec.Create(data)
                        ?? throw new InvalidDataException("The snapshot image could not be decoded.");

                    using var input = new MemoryStream(bytes);

                    return codec.Info.Width >= codec.Info.Height
                        ? Bitmap.DecodeToWidth(input, Math.Min(_maximumEdge, codec.Info.Width))
                        : Bitmap.DecodeToHeight(input, Math.Min(_maximumEdge, codec.Info.Height));
                }, cancellation);

                if (cancellation.IsCancellationRequested)
                {
                    bitmap.Dispose();

                    return;
                }
                _bitmap = bitmap;
                Sha256 = hash;

                base.Child = new Image { Source = bitmap, Stretch = _crop
                    ? Stretch.UniformToFill
                    : Stretch.Uniform };

                LoadedEvt?.Invoke(null);
            }
            catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException or InvalidOperationException
                or OperationCanceledException or UnauthorizedAccessException or NullReferenceException)
            {
                if (cancellation.IsCancellationRequested == false)
                    LoadedEvt?.Invoke(error.Message);
            }
            finally
            {
                if (admitted)
                    Loads.Release();
            }
        }
    }
}
