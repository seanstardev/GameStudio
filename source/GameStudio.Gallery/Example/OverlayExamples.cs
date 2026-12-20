using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using GameStudio.App;
using GameStudio.Engine;
using static GameStudio.Gallery.ControlExamples;

namespace GameStudio.Gallery
{
    /// <summary>Creates example overlays and dialogs in the Gallery session.</summary>
    internal static class OverlayExamples
    {
        private static string GameFolder
            => Path.Combine(Program.Root, "Workspace", "games", Games[0]);

        internal static async Task AgentsAsync(Window owner)
        {
            using var manager = (AgentManagerView)AgentSettings(false);
            var dialog = manager.CreateDialog();
            manager.CloseRequestedEvt += dialog.Complete;
            manager.SaveRequestedEvt += _ => dialog.Complete();
            await dialog.ShowOwnedAsync(owner);
        }

        internal static async Task BusyAsync(Window owner)
        {
            using var busy = new ApplicationBusyView(owner);
            await busy.SetBusyAsync("game", Games[0], true);

            if (Program.Headless)
                await busy.Completion;
            else
                await Task.Delay(2400);
        }

        internal static async Task CaptureAsync(Window owner)
        {
            await using var capture = new ResourceCaptureSession(Library, Games[0], Agents[0].Name);
            var folder = await capture.CreateStagingAsync();
            await File.WriteAllTextAsync(Path.Combine(folder, "selection.txt"), Story);

            await capture.CompleteAsync("selection.txt", "A story at dusk", true);

            await ResourcePreviewView.ShowCaptureAsync(owner, capture, Agents[0]);
        }

        private static RenderTargetBitmap SampleImage()
        {
            var frame = new RenderTargetBitmap(new PixelSize(480, 270));
            using var drawing = frame.CreateDrawingContext();
            drawing.FillRectangle(StudioTheme.Brush("#16283B"), new Rect(0, 0, 480, 270));
            drawing.DrawEllipse(StudioTheme.Brush("#B7D1DF"), null, new Point(340, 85), 38, 38);
            drawing.FillRectangle(StudioTheme.Brush("#0B121D"), new Rect(0, 165, 480, 105));
            for (int i = 0; i < 24; i++)
            {
                var width = 11 + Math.Sin(i * 1.35) * 9;
                drawing.FillRectangle(StudioTheme.Brush("#67DBF2"), new Rect(339 - width + i % 4, 168 + i * 4, width * 2, 1));
            }
            for (int i = 0; i < 11; i++)
            {
                int height = 10 + i * 23 % 62;
                drawing.FillRectangle(StudioTheme.Brush("#07111E"), new Rect(i * 24, 166 - height, 24, height));
                drawing.FillRectangle(StudioTheme.Brush("#FFD68C"), new Rect(i * 24 + 8, 172 - height, 5, 4));
            }

            return frame;
        }

        internal static Control Transition()
        {
            var image = SampleImage();
            var view = new CheckpointTransitionView(image);

            view.Loaded += async (_, _) =>
            {
                if (!Program.Headless)
                    await view.FadeAsync(true, System.Threading.CancellationToken.None);
            };

            view.DetachedFromVisualTree += (_, _) =>
            {
                view.Dispose();
                image.Dispose();
            };

            return view;
        }

        internal static async Task SnapAsync(Window owner)
        {
            var store = new ProjectSnapshotStore(new FileProjectStorage(GameFolder));
            using var frame = SampleImage();
            using var stream = new MemoryStream();
            frame.Save(stream);
            var snap = await store.CaptureAsync(stream.ToArray());
            await SnapshotPreviewView.ShowAsync(owner, snap, store);
        }

        internal static async Task CheckpointsAsync(Window owner)
        {
            using var files = new ProjectFilesProxy(GameFolder);
            var session = new ProjectSessionView(files);

            try
            {
                await CheckpointsView.ShowAsync(owner, session, new StudioContent(Program.Root), () => true);
            }
            finally
            {
                session.ResourcePane.Dispose();
                session.ActivityPane.Dispose();
                session.Browser.CloseBrowser();
            }
        }
    }
}
