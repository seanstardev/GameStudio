using System;
using System.Collections;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace GameStudio.App.NativeUiTests
{
    /// <summary>Exercises real History controls before and after the dispatcher fills distant slots.</summary>
    internal static class HistoryLoadingChecks
    {
        internal static void Run()
        {
            CheckLayout(false);
            CheckLayout(true);
        }

        private static void CheckLayout(bool vertical)
        {
            var history = (Control)Program.Create("HistoryView");
            var items = (StackPanel)Program.Field(history, "_items");
            var cards = (IDictionary)Program.Field(history, "_cards");
            var pins = (IDictionary)Program.Field(history, "_pins");
            var board = history.GetType().GetProperty("Page")!.GetValue(history)!;

            var window = new Window
            {
                Content = history, Width = 760, Height = 540, Position = new PixelPoint(-3000, 20), ShowActivated = false
            };

            void Invoke(string method, params object[] parameters)
                => history.GetType().GetMethod(method)!.Invoke(history, parameters);

            void Present(string prefix, int count)
            {
                var rows = Enumerable.Range(0, count)
                    .Select(index => HistorySaveCardChecks.Entry(prefix + index, index % 3 == 2
                        ? "data"
                        : "regular", count - index))
                    .ToArray();

                Invoke("Present", Program.Create("ProjectHistoryUpdateDto", rows, false, null!));
                window.UpdateLayout();
            }

            try
            {
                window.Show();
                Invoke("SetVertical", vertical);
                Present("first", 120);
                var viewer = (ScrollViewer)board.GetType().GetProperty("CurrentViewer")!.GetValue(board)!;
                Require(cards.Count > 0 && cards.Count < 120 && items.Children.Count == 120, "Initial cards and reserved slots");

                ((Button)pins["first1"]!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var undo = (Button)Program.Field(history, "_undo");
                Require(undo.IsEnabled, "Undo selection during loading");

                viewer.Offset = vertical
                    ? new Vector(0, viewer.Extent.Height)
                    : new Vector(viewer.Extent.Width, 0);

                window.UpdateLayout();
                Wait(() => cards.Contains("first119"));
                Require(cards.Count < 120, "A jump to the end takes priority over sequential filling");
                Invoke("SetActive", false);
                var paused = cards.Count;
                Program.Pump(Task.Delay(120));
                Require(cards.Count == paused, "Inactive pane pauses");
                Invoke("SetActive", true);
                Wait(() => cards.Count == 120);
                window.UpdateLayout();
                Require(undo.IsEnabled && pins.Count == 120, "Selection survives automatic completion");

                var last = items.Children[119].TranslatePoint(default, viewer);
                Require(last.HasValue && (vertical
                    ? last.Value.Y < viewer.Bounds.Height && last.Value.Y + items.Children[119].Bounds.Height > 0
                    : last.Value.X < viewer.Bounds.Width && last.Value.X + items.Children[119].Bounds.Width > 0),
                    "The last card stays in view while earlier cards fill");

                Present("next", 100);
                viewer.Offset = default;
                window.UpdateLayout();
                Invoke("Reveal", "next79");
                Require(cards.Contains("next79"), "Explicit reveal builds a distant card immediately");
                window.UpdateLayout();
                Require(viewer.Offset != default, "Revealing the new card moves the scroll position");
                Invoke("SetVertical", !vertical);
                window.UpdateLayout();
                Require(cards.Count < 100, "Docking during loading keeps the new layout progressive");
                Present("final", 32);
                Wait(() => cards.Count == 32);
                Require(cards.Keys.Cast<string>().All(key => key.StartsWith("final", StringComparison.Ordinal)),
                    "Replacing a pending list cancels stale cards");
                Console.WriteLine("PASS progressive History " + items.Orientation);
            }
            finally
            {
                window.Close();
            }
        }

        private static void Wait(Func<bool> complete)
        {
            var clock = Stopwatch.StartNew();
            while (!complete() && clock.Elapsed < TimeSpan.FromSeconds(20))
                Program.Pump(Task.Delay(20));

            Require(complete(), "History cards did not finish loading");
        }

        private static void Require(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
        }
    }
}
