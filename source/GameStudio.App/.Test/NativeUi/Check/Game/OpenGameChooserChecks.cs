using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class OpenGameChooserChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "chooser-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);

            var owner = new Window
            {
                Width = 1280, Height = 850, Position = new PixelPoint(-3000, 40), ShowActivated = false,
                Background = Brushes.Black, Content = new Border()
            };

            owner.Show();
            using var bitmap = new RenderTargetBitmap(new PixelSize(352, 204));

            var scene = new Border
            {
                Width = 352, Height = 204, Background = Brushes.DarkSlateBlue,
                Child = new TextBlock { Text = "GAME PREVIEW", FontSize = 24, Foreground = Brushes.White,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }
            };

            scene.Measure(new Size(352, 204));
            scene.Arrange(new Rect(0, 0, 352, 204));
            bitmap.Render(scene);
            using var stream = new MemoryStream();
            bitmap.Save(stream);
            var png = stream.ToArray();
            var assembly = Assembly.Load("GameStudio.App");
            var type = assembly.GetType("GameStudio.App.ProjectInfoDto")!;
            var projects = Array.CreateInstance(type, 3);
            var stamp = DateTime.UtcNow.AddHours(-2);
            var folder = Directory.CreateDirectory(Path.Combine(root, "Workspace", "games", "Virtual Village")).FullName;
            var game = Path.Combine(folder, "game.html");
            var snap = Path.Combine(folder, "snap.png");
            var describe = assembly.GetType("GameStudio.App.NativeWorkspaceAdapter")!.GetMethod("Describe")!;

            object ReadGame()
                => ((Array)describe.Invoke(null, new object[] { root })!).Cast<object>().Single(item => (string)type.GetProperty("Name")!.GetValue(item)! == "Virtual Village");

            Directory.SetCreationTimeUtc(folder, stamp.AddDays(-3));
            File.WriteAllText(game, "initial");
            File.WriteAllBytes(snap, new byte[] { 1, 2, 3 });
            Check(type.GetMethod("CopyPreview")!.Invoke(ReadGame(), null) == null, "Invalid game artwork leaves the game available");

            File.WriteAllBytes(snap, png);
            File.SetLastWriteTimeUtc(snap, stamp.AddHours(-1));
            File.WriteAllBytes(game, new byte[856000]);
            File.SetLastWriteTimeUtc(game, stamp);

            var updated = ReadGame();

            Check((long)type.GetProperty("Size")!.GetValue(updated)! == 856000L
                && (DateTime)type.GetProperty("ModifiedAt")!.GetValue(updated)! == File.GetLastWriteTimeUtc(game),
                "Reopening a listing rereads the container size and edit time");

            projects.SetValue(updated, 0);
            projects.SetValue(Activator.CreateInstance(type, "Willowmere", stamp.AddDays(-2), stamp.AddHours(-1), 1512000L), 1);
            projects.SetValue(Activator.CreateInstance(type, "A game with a much longer name to check truncation", stamp, stamp, 107000L, new byte[] { 1, 2, 3 }), 2);
            var opened = "";

            Func<string, Task> open = name =>
            {
                opened = name;

                return Task.CompletedTask;
            };

            var task = (Task)assembly.GetType("GameStudio.App.GameWorkspaceDialogs")!.GetMethod("OpenAsync")!
                .Invoke(null, new object[] { owner, projects, open, new[] { "Virtual Village" } })!;

            Window? dialog = null;

            try
            {
                Until(() =>
                {
                    if (task.IsFaulted)
                        Program.Pump(task);

                    return owner.OwnedWindows.Any(window => window.Title == "Open game");
                });
                dialog = owner.OwnedWindows.Single(window => window.Title == "Open game");
                Program.Pump(Task.Delay(150));
                var card = (Border)Program.Field(dialog, "_card");
                var rows = Rows();
                Check(card.Bounds.Width == 900 && rows.Length == 3 && rows.All(row => row.Bounds.Height >= 130),
                    "Open game has a wider surface and taller game cards");
                var saved = Descendants().OfType<Border>().Single(item => AutomationProperties.GetAutomationId(item) == "GamePreviewImage");
                Check(ToolTip.GetTip(saved)?.ToString()?.Contains("game has changed", StringComparison.Ordinal) == true,
                    "Preview date distinguishes an earlier saved image from a newer game");

                Check(Descendants().Count(item => AutomationProperties.GetAutomationId(item) == "GamePreviewImage") == 1
                    && Descendants().Count(item => AutomationProperties.GetAutomationId(item) == "GamePreviewPlaceholder") == 2,
                    "Stored image is shown; missing and corrupt previews use the joystick vector");
                Check(assembly.GetType("GameStudio.App.StudioIcons")!.GetField("Gamepad") == null,
                    "The rejected gamepad asset has been removed");
                var title = Descendants().OfType<TextBlock>().Single(item => item.Text == "Open game");
                // Verify the rendered order rather than relying on the order controls were added.
                Check(title.Parent is Panel heading && heading.Children.OfType<Viewbox>().SingleOrDefault() is { IsVisible: true } icon
                    && icon.Bounds.Width > 0 && icon.Bounds.Right <= title.Bounds.Left,
                    "Open game title has its corresponding folder icon on the left");
                Check(Descendants().OfType<TextBlock>().Count(item => item.Text == "Last modified") == 3
                    && Descendants().OfType<TextBlock>().Count(item => item.Text == "Created") == 3
                    && Descendants().OfType<TextBlock>().Count(item => item.Text == "Game size") == 3,
                    "Dates and game size have separate labelled fields");
                Check(Descendants().OfType<TextBlock>().Count(item => item.Text?.EndsWith(" ago", StringComparison.Ordinal) == true) == 6,
                    "Created and modified dates each show a relative time beneath the timestamp");
                var sizes = Descendants().OfType<TextBlock>().Select(item => item.Text).Where(text => text?.EndsWith(" KB", StringComparison.Ordinal) == true || text?.EndsWith(" MB", StringComparison.Ordinal) == true).ToArray();
                Check(sizes.Length == 3 && sizes.Count(text => text!.EndsWith(" MB", StringComparison.Ordinal)) == 1,
                    "Game sizes choose KB or MB to suit the file");
                Check(Descendants().OfType<TextBlock>().Count(item => item.Text == "Already open") == 1,
                    "Open games retain their clearly separated status badge");
                Save("open-game-wide.png");
                owner.Width = 620;
                owner.Height = 700;
                Program.Pump(Task.Delay(120));
                Check(card.Bounds.Width <= owner.ClientSize.Width - 48 && Rows().All(row => row.Bounds.Width <= card.Bounds.Width),
                    "Chooser and cards fit a compact application window");
                Save("open-game-compact.png");
                var filter = Descendants().OfType<TextBox>().Single(item => AutomationProperties.GetAutomationId(item) == "NativeOpenGameFilter");
                filter.Text = "willow";
                Program.Pump(Task.Delay(60));
                Check(Rows().Length == 1 && AutomationProperties.GetAutomationId(Rows()[0]) == "OpenGameItem-Willowmere",
                    "Filtering preserves preview-backed item selection");
                filter.Text = "no matching game";
                Program.Pump(Task.Delay(40));
                Check(Rows().Length == 0 && Descendants().OfType<TextBlock>().Any(item => item.Text == "No matching games."),
                    "An empty search has a clear message");
                filter.Text = "Virtual";
                Program.Pump(Task.Delay(40));
                Rows().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(task);
                Check(opened == "Virtual Village", "An already-open game remains clickable to activate its existing tab");
            }
            finally
            {
                if (dialog?.IsVisible == true)
                    dialog.GetType().GetMethod("Complete")!.Invoke(dialog, null);
                owner.Close();
            }

            Control[] Descendants()
                => dialog!.GetVisualDescendants().OfType<Control>().ToArray();

            Button[] Rows()
                => Descendants().OfType<Button>().Where(item => item.GetType().Name == "OpenGameItemView").ToArray();

            void Save(string name)
            {
                using var image = new RenderTargetBitmap(new PixelSize((int)dialog!.ClientSize.Width, (int)dialog.ClientSize.Height));
                image.Render(dialog);
                image.Save(Path.Combine(AppContext.BaseDirectory, name));
            }
        }

        private static void Until(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (condition() == false)
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException("Open game chooser did not appear.");

                Program.Pump(Task.Delay(20));
            }
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
