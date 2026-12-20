using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.App;

namespace GameStudio.Gallery
{
    /// <summary>Exercises preview generation, filtering, navigation and theme changes in a private Gallery session.</summary>
    internal static class GallerySmokeChecks
    {
        public static async Task<int> RunAsync()
        {
            var window = new GalleryWindowView();

            try
            {
                window.Show();

                return await VerifyAsync(window);
            }
            finally
            {
                window.Close();
            }
        }

        private static async Task<int> VerifyAsync(GalleryWindowView window)
        {
            var preparing = Stopwatch.StartNew();
            while (window.IsPrepared == false && preparing.Elapsed < TimeSpan.FromSeconds(30))
                await PreviewCache.SettleAsync(2);

            if (window.IsPrepared == false)
                throw new InvalidOperationException(window.Status);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
            var render = window.PopulateAsync();
            bool complete = false;
            while (render.IsCompleted == false && timeout.IsCancellationRequested == false)
            {
                await Task.Delay(150);
                complete = window.CachedCount == window.SceneCount;
                if (complete || window.Status?.Contains("Missing previews", StringComparison.Ordinal) == true)
                    break;
            }
            if (render.IsFaulted)
                await render;
            if (complete == false)
                throw new InvalidOperationException(window.Status);
            window.ShowCacheSummary();
            await PreviewCache.SettleAsync(3);
            PreviewCache.Save(window, Path.Combine(Program.Home, "Gallery.png"));
            window.SelectGroup("All overlays");
            var overlays = window.VisibleScenes;

            if (overlays.Length == 0 || overlays.Any(scene => scene.Open == null))
                throw new InvalidOperationException(
                    "The overlay filter must contain only live dialogs.");

            window.SelectGroup("Card overlays");
            await PreviewCache.SettleAsync(3);
            var cards = window.VisibleScenes;
            if (cards.Length != cards.Select(scene => scene.Key).Distinct().Count()
                || cards.Any(scene => scene.IsCardOverlay == false)
                || cards.Count(scene => scene.Group == "Activity") < 16
                || cards.Count(scene => scene.Group == "History") < 21
                || cards.Count(scene => scene.Group == "Resources") < 25
                || ResourceFrames.Files.Any(file => cards.All(scene => scene.Name != "Saved · " + file)))
                throw new InvalidOperationException("Incomplete card overlay catalogue.");

            PreviewCache.Save(window, Path.Combine(Program.Home, "CardOverlays.png"));
            window.SelectGroup("Checkpoints");
            var checkpoints = window.VisibleScenes;

            if (CheckpointReviewView.Modes.Any(mode => checkpoints.All(scene => scene.Name != mode)))
                throw new InvalidOperationException(
                    "A checkpoint comparison is missing.");

            window.SelectGroup("All views");
            window.Search("Draft");
            await PreviewCache.SettleAsync(3);
            var drafts = window.VisibleScenes;

            if (drafts.Length < 3 || drafts.Any(x => x.Name.Contains("Draft", StringComparison.OrdinalIgnoreCase) == false))
                throw new InvalidOperationException(
                    "Search failed.");
            var inspector = new SceneInspectorView(drafts, drafts[0]);
            inspector.Show(window);
            await PreviewCache.SettleAsync(4);
            PreviewCache.Save(inspector, Path.Combine(Program.Home, "Inspector.png"));
            inspector.CheckModes();
            inspector.Close();
            window.Width = 760;
            window.Height = 480;
            window.Search("");
            window.SelectGroup("Agents");
            await PreviewCache.SettleAsync(4);
            var agents = window.VisibleScenes;

            if (agents.Length == 0 || agents.Any(x => x.Group != "Agents"))
                throw new InvalidOperationException(
                    "Category filter failed.");
            PreviewCache.Save(window, Path.Combine(Program.Home, "Compact.png"));
            window.StopPreviewRendering();

            try
            {
                await render;
            }
            catch (OperationCanceledException) when (render.IsCanceled) { }

            window.SelectTheme("Forest");
            await PreviewCache.SettleAsync(2);
            if (StudioTheme.Name != "Forest" || window.CachedCount != 0)
                throw new InvalidOperationException(
                    "Theme cache did not switch.");

            return 0;
        }
    }
}
