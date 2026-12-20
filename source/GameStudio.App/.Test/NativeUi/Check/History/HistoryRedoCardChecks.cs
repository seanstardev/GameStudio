using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class HistoryRedoCardChecks
    {
        internal static void Run()
        {
            var history = (Control)Program.Create("HistoryView");

            var window = new Window
            {
                Content = history, Width = 1100, Height = 300, Position = new PixelPoint(-3000, 20),
                ShowActivated = false, Background = new SolidColorBrush(Color.Parse("#0B121D"))
            };

            var rows = new[]
            {
                Entry("future", "regular", 5, HistoryStateEnum.Undone),
                Entry("middle", "data", 4, HistoryStateEnum.Undone),
                Entry("next", "regular", 3, HistoryStateEnum.Undone),
                Entry("active", "regular", 2, HistoryStateEnum.Applied),
                Entry("data", "data", 1, HistoryStateEnum.Applied)
            };

            window.Show();

            try
            {
                Present(rows);
                Require(Range(HistoryDirectionEnum.Redo).Count == 0 && Redo().IsEnabled == false && Caption() == "Redo",
                    "Available Redo does not select itself or enable its button");
                Require(Card("future").TranslatePoint(default, history)!.Value.X < Card("next").TranslatePoint(default, history)!.Value.X
                    && Card("next").TranslatePoint(default, history)!.Value.X < Card("active").TranslatePoint(default, history)!.Value.X,
                    "Undone cards appear to the left of the applied stack");
                foreach (var name in new[] { "future", "middle", "next" })
                {
                    Require(Card(name).Bounds.Width == 44 && Card(name).Opacity < 1 && Find("HistoryExpand-" + name) != null,
                        "Undone " + name + " starts dimmed, collapsed and expandable");
                    Require(((Control)((Button)Find("HistoryPin-" + name)!).Content!).IsVisible == false,
                        "Unselected Redo has an empty pin control");
                }
                Require(Status("next").GetVisualDescendants().OfType<TextBlock>().Single().Text == "1"
                    && Status("future").GetVisualDescendants().OfType<TextBlock>().Single().Text == "3",
                    "Collapsed Redo numbering describes steps from the current game");
                var dataStatus = Status("data");
                Require(dataStatus.GetVisualDescendants().OfType<TextBlock>().Single().Text == "Data"
                    && Math.Abs(dataStatus.TranslatePoint(default, history)!.Value.Y - Status("next").TranslatePoint(default, history)!.Value.Y) < 0.1,
                    "Data and Redo share icon/caption placement with text retained for Data");
                Save("history-redo-horizontal.png");
                Click("HistoryPin-future");
                Require(Range(HistoryDirectionEnum.Redo).SequenceEqual(new[] { "next", "middle", "future" }) && Caption() == "Redo (3)",
                    "Pinning the furthest Redo includes every earlier prerequisite in execution order");
                foreach (var name in Range(HistoryDirectionEnum.Redo))
                    Require(((Control)((Button)Find("HistoryPin-" + name)!).Content!).IsVisible,
                        "Each selected Redo displays its pin");
                Click("HistoryPin-middle");
                Require(Range(HistoryDirectionEnum.Redo).SequenceEqual(new[] { "next" }) && Caption() == "Redo (1)",
                    "Unpinning a middle Redo removes it and all dependent later Redos");
                Click("HistoryExpand-future");
                Require(Card("future").Bounds.Width == 224 && Find("HistoryRedoIcon") != null
                    && Card("future").GetVisualDescendants().OfType<Control>().Any(item => AutomationProperties.GetAutomationId(item) == "HistoryAgentLogo"),
                    "Expanded agent Redo retains attribution and a separate Redo vector");
                Require(Range(HistoryDirectionEnum.Redo).SequenceEqual(new[] { "next" }),
                    "Expanding Redo does not select it or execute any change");
                Click("HistoryExpand-middle");
                Require(Card("middle").GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Data update"),
                    "Expanded Data Redo preserves its authored-change identity");
                Save("history-redo-expanded.png");
                Present(rows);
                Require(Find("HistoryCollapse-future") != null && Caption() == "Redo (1)",
                    "Unchanged refresh retains expansion and explicit range");
                history.GetType().GetMethod("SetVertical")!.Invoke(history, new object[] { true });
                window.Width = 380;
                window.Height = 900;
                Layout();
                Require(Find("HistoryCollapse-future") != null && Caption() == "Redo (1)"
                    && Card("future").TranslatePoint(default, history)!.Value.Y < Card("active").TranslatePoint(default, history)!.Value.Y,
                    "Vertical reflow keeps Redos above applied history and preserves user choices");
                Save("history-redo-vertical.png");
                Click("HistoryPin-active");
                Require(Range(HistoryDirectionEnum.Undo).SequenceEqual(new[] { "active" }) && Redo().IsEnabled == false,
                    "Selecting Undo clears the Redo range");
                Click("HistoryPin-future");
                Require(Range(HistoryDirectionEnum.Undo).Count == 0 && Caption() == "Redo (3)",
                    "Selecting Redo clears the Undo range");
                history.GetType().GetMethod("SetAdmission")!.Invoke(history, new object[] { true, false });
                Click("HistoryPin-middle");
                Require(Caption() == "Redo (3)" && Redo().IsEnabled == false,
                    "Activity admission blocks both execution and programmatic pin changes");
                Click("HistoryCollapse-future");
                Require(Find("HistoryExpand-future") != null, "Readonly expansion remains available during activity admission");
                history.GetType().GetMethod("SetAdmission")!.Invoke(history, new object[] { false, false });
                Click("HistoryPin-next");
                Require(Caption() == "Redo" && Redo().IsEnabled == false,
                    "Unpinning the first prerequisite clears the entire Redo selection");
                Click("HistoryPin-future");
                Present(new[] { Entry("new-change", "regular", 3, HistoryStateEnum.Applied), rows[3], rows[4] });
                Require(Find("HistoryRedoCard-future") == null && Redo().IsEnabled == false && Caption() == "Redo",
                    "A new committed branch removes abandoned Redo cards and their selected range");
                Present(rows);
                Require(Find("HistoryExpand-future") != null && Redo().IsEnabled == false,
                    "Reintroduced entries start collapsed without resurrecting removed selection");
                Click("HistoryExpand-future");
                Present(new[] { Entry("future", "regular", 5, HistoryStateEnum.Applied), rows[3], rows[4] });
                Present(rows);
                Require(Find("HistoryExpand-future") != null,
                    "A newly undone entry resets its previous expansion choice");
            }
            finally
            {
                window.Close();
            }

            Control? Find(string id)
                => history.GetVisualDescendants().OfType<Control>().FirstOrDefault(item => AutomationProperties.GetAutomationId(item) == id);

            Border Card(string name)
                => (Border)(Find("HistoryRedoCard-" + name)
                    ?? Find("HistorySaveCard-" + name)
                    ?? ((IDictionary<string, Border>)Program.Field(history, "_cards"))[name]);

            Control Status(string name)
                => Find("HistoryCollapsedStatus-" + name)!;

            Button Redo()
                => (Button)Program.Field(history, "_redo");

            string Caption()
                => Redo().GetVisualDescendants().OfType<TextBlock>().Single().Text!;

            IReadOnlyList<string> Range(HistoryDirectionEnum direction)
                => (IReadOnlyList<string>)history.GetType().GetMethod("Range", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(history, new object[] { direction })!;

            void Present(HistoryEntryDto[] entries)
            {
                history.GetType().GetMethod("Present")!.Invoke(history, new[] { Program.Create("ProjectHistoryUpdateDto", entries, false, null!) });
                Layout();
            }

            void Click(string id)
            {
                ((Button)Find(id)!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }

            void Layout()
            {
                window.UpdateLayout();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            void Save(string file)
            {
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                bitmap.Render(history);
                bitmap.Save(Path.Combine(AppContext.BaseDirectory, file));
            }
        }

        private static HistoryEntryDto Entry(string name, string kind, long sequence, HistoryStateEnum state)
        {
            var agent = kind == "regular"
                ? new HistoryAgentDto("Fixture agent", "fixture", "https://fixture.invalid/", "favicon")
                : null;

            return (HistoryEntryDto)typeof(HistoryEntryDto).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object?[] { name, "diff-" + name, "Change " + name, kind, "fingerprint", DateTimeOffset.UtcNow,
                    null, null, null, state, Array.Empty<AppliedEditDto>(), agent, "v4a", null, sequence });
        }

        private static void Require(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
