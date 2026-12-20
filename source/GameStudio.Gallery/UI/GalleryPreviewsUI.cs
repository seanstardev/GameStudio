using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using GameStudio.App;

namespace GameStudio.Gallery
{
    /// <summary>Owns the preview worker and the images used by the visible Gallery tiles.</summary>
    internal sealed class GalleryPreviewsUI
    {
        private readonly IReadOnlyList<GalleryScene> _all;
        private readonly Dictionary<GalleryScene, Image> _images = new();
        private readonly Dictionary<GalleryScene, Bitmap> _loaded = new();
        private GalleryScene[] _visible = Array.Empty<GalleryScene>();
        private bool _refresh;

        public event Action<string>? StatusEvt;

        public int Count
            => _loaded.Count;

        public GalleryPreviewsUI(IReadOnlyList<GalleryScene> scenes)
        {
            ArgumentNullException.ThrowIfNull(scenes);
            _all = scenes.ToArray();
        }

        public void RequestRefresh()
            => _refresh = true;

        public void BeginLayout(GalleryScene[] visible)
        {
            ArgumentNullException.ThrowIfNull(visible);
            _visible = visible.ToArray();
            _images.Clear();
        }

        public void Attach(GalleryScene scene, Image image)
        {
            ArgumentNullException.ThrowIfNull(scene);
            ArgumentNullException.ThrowIfNull(image);
            _images.Add(scene, image);
            if (_loaded.TryGetValue(scene, out var bitmap))
                image.Source = bitmap;
        }

        public void Clear()
        {
            foreach (var image in _images.Values)
                image.Source = null;
            foreach (var bitmap in _loaded.Values)
                bitmap.Dispose();
            _loaded.Clear();
        }

        internal async Task PopulateAsync(CancellationToken cancellation)
        {
            string? last = null;
            Process? worker = null;
            var signal = "GameStudio.Gallery." + Guid.NewGuid().ToString("N");
            using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, signal);

            try
            {
                while (cancellation.IsCancellationRequested == false)
                {
                    var theme = StudioTheme.Name;
                    var running = worker is { HasExited: false };
                    if (running && (last != theme || _refresh))
                    {
                        stop.Set();
                        last = null;
                    }
                    if (running == false && (last != theme || _refresh))
                    {
                        if (_refresh)
                        {
                            Clear();
                            foreach (var scene in _all)
                                File.Delete(PreviewCache.FileName(scene, theme));
                            _refresh = false;
                        }
                        worker?.Dispose();
                        worker = null;
                        stop.Reset();
                        if (_all.Any(scene => File.Exists(PreviewCache.FileName(scene, theme)) == false))
                            worker = PreviewCache.Start(theme, signal);
                        last = theme;
                    }
                    await LoadAsync(theme, cancellation);
                    if (theme != StudioTheme.Name)
                        continue;

                    var state = worker is { HasExited: false }
                        ? "Rendering previews…"
                        : _loaded.Count == _all.Count
                            ? "Select a preview to inspect"
                            : "Missing previews · refresh to retry or check Coverage";

                    StatusEvt?.Invoke($"{_visible.Length} shown     /     {_loaded.Count} of {_all.Count} cached     ·     {state}");
                    await Task.Delay(300, cancellation);
                }
            }
            finally
            {
                stop.Set();
                worker?.Dispose();
            }
        }

        private async Task LoadAsync(string theme, CancellationToken cancellation)
        {
            if (_loaded.Count == _all.Count)
                return;

            foreach (var scene in _visible.Concat(_all).Distinct())
            {
                if (cancellation.IsCancellationRequested || theme != StudioTheme.Name)
                    return;
                var path = PreviewCache.FileName(scene, theme);
                if (_loaded.ContainsKey(scene) || File.Exists(path) == false)
                    continue;

                Bitmap bitmap;

                try
                {
                    bitmap = await Task.Run(() =>
                    {
                        using var input = File.OpenRead(path);

                        return Bitmap.DecodeToWidth(input, Math.Min(480, scene.Width));
                    });
                }
                catch (Exception problem) when (problem is IOException or ArgumentException or InvalidOperationException)
                {
                    File.WriteAllText(path + ".error", problem.Message);
                    File.Delete(path);
                    continue;
                }

                if (cancellation.IsCancellationRequested || theme != StudioTheme.Name)
                {
                    bitmap.Dispose();

                    return;
                }
                _loaded.Add(scene, bitmap);
                if (_images.TryGetValue(scene, out var image))
                    image.Source = bitmap;
            }
        }
    }
}
