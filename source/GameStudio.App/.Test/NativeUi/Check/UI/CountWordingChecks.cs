using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class CountWordingChecks
    {
        internal static void Run()
        {
            var app = Assembly.Load("GameStudio.App");
            var formatter = app.GetType("GameStudio.App.CountText")!.GetMethod("Format", BindingFlags.Static | BindingFlags.NonPublic)!;
            var history = (Control)Program.Create("HistoryView");
            var icons = app.GetType("GameStudio.App.StudioIcons")!;
            var flag = (Control)icons.GetMethod("Create")!.Invoke(null, new object[] { icons.GetField("Checkpoint")!.GetRawConstantValue()!, Brushes.LightSteelBlue, 96d })!;
            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(flag);
            content.Children.Add(history);
            var window = new Window { Content = content, Width = 700, Height = 440, Position = new PixelPoint(-3000, 20), ShowActivated = false };
            window.Show();

            try
            {
                var changes = new[] { "0 changes", "1 change", "2 changes" };
                var entries = new[] { "0 entries", "1 entry", "2 entries" };

                for (var count = 0; count < changes.Length; count++)
                {
                    var expected = changes[count];
                    Require((string)formatter.Invoke(null, new object[] { (long)count, "change", "changes" })! == expected,
                        "Counted change wording: " + expected);
                    Require((string)formatter.Invoke(null, new object[] { (long)count, "entry", "entries" })! == entries[count],
                        "Irregular noun agrees at " + count);

                    var operation = (AppliedEditDto)typeof(AppliedEditDto).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                        .Invoke(new object?[] { "update", "source/main.js", "Updated source", null });

                    var entry = (HistoryEntryDto)typeof(HistoryEntryDto).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                        .Invoke(new object?[] { "diff-test.xml", "diff-test", "Count wording preview", "agent", "fingerprint", DateTimeOffset.UtcNow,
                            null, null, null, HistoryStateEnum.Applied, Enumerable.Repeat(operation, count).ToArray(), null, "v4a", null, 1L });

                    var update = Program.Create("ProjectHistoryUpdateDto", new[] { entry }, true, null!);
                    history.GetType().GetMethod("Present")!.Invoke(history, new[] { update });
                    window.UpdateLayout();
                    Require(history.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Applied · " + expected),
                        "Real history card renders " + expected);
                    if (count == 1)
                    {
                        using var bitmap = new RenderTargetBitmap(new PixelSize(700, 440));
                        bitmap.Render(content);
                        bitmap.Save(Path.Combine(AppContext.BaseDirectory, "count-wording-and-flag.png"));
                    }
                }
            }
            finally
            {
                window.Close();
            }
        }

        private static void Require(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
