using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.App;

namespace GameStudio.Gallery
{
    /// <summary>Renders scene previews and stores the resulting images by theme.</summary>
    internal static class PreviewCache
    {
        private static readonly string Version = typeof(Program).Module.ModuleVersionId.ToString("N") + "-" + typeof(StudioTheme).Module.ModuleVersionId.ToString("N");
        public static string Folder(string theme)
            => Path.Combine(Program.Home, "Cache", Version, theme);
        public static string FileName(GalleryScene scene, string theme)
            => Path.Combine(Folder(theme), scene.Group + " - " + scene.Name + ".png");

        public static Process Start(string theme, string signal)
            => StartWorker("--render", theme, signal);

        internal static Process StartWorker(params string[] arguments)
        {
            var executable = Environment.ProcessPath!;
            var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                info.ArgumentList.Add(typeof(Program).Assembly.Location);
            foreach (var argument in arguments)
                info.ArgumentList.Add(argument);

            return Process.Start(info)
                ?? throw new InvalidOperationException("Could not start the renderer.");
        }

        public static async Task<int> RenderAsync(string theme, EventWaitHandle? stop)
        {
            await ControlExamples.PrepareAsync();
            Directory.CreateDirectory(Folder(theme));
            await ResourceFrames.PrepareAsync();
            int failed = 0;
            foreach (var scene in SceneCatalogue.Build().OrderByDescending(item => item.IsCardOverlay))
            {
                if (stop?.WaitOne(0) == true)
                    break;
                var path = FileName(scene, theme);
                if (File.Exists(path))
                    continue;

                try
                {
                    File.Delete(path + ".error");
                    await CaptureAsync(scene, path);
                }
                catch (Exception error)
                {
                    File.WriteAllText(path + ".error", error.ToString());
                    failed++;
                }
                await Task.Delay(45);
            }

            return failed == 0
                ? 0
                : 2;
        }

        public static Window CreateWindow(GalleryScene scene)
        {
            var window = new Window
            {
                Title = scene.Key, Width = scene.Width, Height = scene.Height,
                Background = StudioTheme.Brush("#0B121D"), Foreground = Brushes.White,
                Content = new Border { Padding = new Thickness(10), Child = scene.Create() }
            };

            return window;
        }

        private static async Task CaptureAsync(GalleryScene scene, string path)
        {
            var owner = CreateWindow(scene);
            owner.ShowActivated = false;
            owner.Show();

            try
            {
                var dialog = scene.Open?.Invoke(owner);
                await SettleAsync(dialog == null
                    ? 2
                    : 12);

                if (scene.Group == "Resources" && dialog != null)
                    await ResourceExamples.WaitForFrameAsync(owner, dialog);

                if (dialog?.IsCompleted == true)
                    await dialog;

                var target = dialog == null
                     ? owner
                     : owner.OwnedWindows.LastOrDefault()
                    ?? throw new InvalidOperationException("Dialog did not open.");

                var controls = target.GetVisualDescendants().Prepend(target).Select(x => x.GetType())
                    .Where(type => type.Assembly == typeof(StudioTheme).Assembly).Select(type => type.Name).Distinct();

                File.WriteAllLines(path + ".types", controls);
                CheckDialogLayout(target, Path.GetFileNameWithoutExtension(path));
                Save(target, path);
            }
            finally
            {
                owner.Close();
            }
        }

        private static void CheckDialogLayout(Window target, string scene)
        {
            var decision = false;
            foreach (var row in target.GetVisualDescendants().OfType<Grid>().Where(grid => grid.IsEffectivelyVisible))
            {
                var id = AutomationProperties.GetAutomationId(row);
                if (id == "StudioManagementRow")
                {
                    var primary = row.Children[0].Bounds;
                    var action = row.Children[1].Bounds;
                    if (row.Children[1].IsVisible && (primary.Width <= 0 || action.Width <= 0 ||
                        primary.Right > action.Left || action.Right > row.Bounds.Width + 1))
                        throw new InvalidOperationException("Management row actions overlap or overflow in " + scene);

                    continue;
                }

                if (id is not ("DialogActions-Decision" or "DialogActions-Editor" or "DialogActions-Selection" or "DialogActions-Management"))
                    continue;
                if (id == "DialogActions-Management")
                {
                    var actions = row.Children.OfType<StackPanel>().Last();
                    if (actions.Bounds.Right > row.Bounds.Width + 1 || actions.Bounds.Left < -1)
                        throw new InvalidOperationException("Management actions overflow the dialog.");
                    continue;
                }
                var pair = row.Children.OfType<Button>().Where(b => b.IsVisible).ToArray();
                if (pair.Length != 2)
                    throw new InvalidOperationException(id + " requires two visible buttons.");
                var left = pair[0].Bounds;
                var right = pair[1].Bounds;
                if (left.Width <= 0 || Math.Abs(left.Width - right.Width) > 1 ||
                    Math.Abs(left.Height - right.Height) > 1 || Math.Abs(left.Y - right.Y) > 1 ||
                    Math.Abs(right.X - left.Right - DialogLayout.Gap) > 1 ||
                    Math.Abs(left.X) > 1 || Math.Abs(row.Bounds.Width - right.Right) > 1)
                    throw new InvalidOperationException($"{id} misaligned in {row.Bounds}: {left}, {right}.");
                if (id == "DialogActions-Decision")
                {
                    decision = true;
                    if (!pair[0].IsDefault || pair[1].IsDefault)
                        throw new InvalidOperationException("A decision must default to its safe action.");
                }
            }

            if (!decision && scene is "Checkpoints - Delete checkpoint" or "Overlays - Close game"
                or "Overlays - Close Studio" or "Overlays - Delete game" or "Activity - Discard pending update"
                or "Overlays - Remove agent" or "Resources - Delete resource" or "History - Undo changes"
                or "History - Redo changes" or "Checkpoints - Permanent deletion" or "Overlays - Active requests")
                throw new InvalidOperationException("Missing shared decision footer for " + scene);
        }

        public static async Task SettleAsync(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                await Task.Delay(35);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }
        }

        public static void Save(Window window, string path)
        {
            using var bitmap = window.CaptureRenderedFrame()
                ?? throw new InvalidOperationException("No rendered frame.");

            var temporary = path + "." + Environment.ProcessId + ".tmp";
            using (var stream = File.Create(temporary))
                bitmap.Save(stream);
            File.Move(temporary, path, true);
        }
    }
}
