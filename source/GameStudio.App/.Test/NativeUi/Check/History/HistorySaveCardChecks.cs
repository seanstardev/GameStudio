using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class HistorySaveCardChecks
    {
        internal static void Run()
        {
            var history = (Control)Program.Create("HistoryView");

            var window = new Window
            {
                Content = history, Width = 1040, Height = 300, Position = new PixelPoint(-3000, 20),
                ShowActivated = false, Background = new SolidColorBrush(Color.Parse("#0B121D"))
            };

            window.Show();
            var rows = new[] { Entry("agent", "regular", 3), Entry("editor", "data", 2), Entry("data", "data", 1) };

            Func<string, Task<HistoryPreviewDto?>> preview = name => Task.FromResult((HistoryPreviewDto?)typeof(HistoryPreviewDto)
                .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object[] { rows.Single(entry => entry.Name == name), "" }));

            history.GetType().GetEvent("DetailsRequestedEvt")!.AddEventHandler(history, preview);

            try
            {
                Present(rows);
                Require(Card("editor").Bounds.Width == 44 && Card("data").Bounds.Width == 44,
                    "Data History cards start as compact standalone rails");
                Require(Find("HistoryDetails-agent") != null && Find("HistoryDetails-editor") == null,
                    "Agent cards remain expanded while save summaries are collapsed");
                var agentPin = Centre("HistoryPin-agent");
                foreach (var name in new[] { "editor", "data" })
                {
                    var pin = Centre("HistoryPin-" + name);
                    var expand = Centre("HistoryExpand-" + name);
                    Require(Math.Abs(agentPin.Y - pin.Y) < 0.1 && Math.Abs(pin.X - expand.X) < 0.1,
                        "Horizontal card pins share a row and their chevrons align below them: " + name);
                }
                var compactBody = (Button)Find("HistoryCollapsedDetails-editor")!;
                Require(compactBody.Bounds.Height > Card("editor").Bounds.Height / 2,
                    "Collapsed save body fills the lower rail independently of pin and expand");
                Require(compactBody.Resources["ButtonBackgroundPointerOver"] is ISolidColorBrush
                    && compactBody.Resources["ButtonBackgroundPressed"] is ISolidColorBrush,
                    "Collapsed save body shares the main card hover and pressed states");
                Program.Pump(Task.Delay(80));
                var lowerPoint = compactBody.TranslatePoint(new Point(compactBody.Bounds.Width / 2, compactBody.Bounds.Height - 5), window)!.Value;
                var lowerHit = window.InputHitTest(lowerPoint) as Visual;
                Require(lowerHit != null && (ReferenceEquals(lowerHit, compactBody) || compactBody.IsVisualAncestorOf(lowerHit)),
                    "The lower save rail is part of the details pointer hit area");
                var selectedBefore = Program.Field(history, "_selected");
                var activityBefore = Program.Field(history, "_expandedCards");
                Inspect("editor");
                Require(Equals(selectedBefore, Program.Field(history, "_selected")) && ReferenceEquals(activityBefore, Program.Field(history, "_expandedCards"))
                    && Card("editor").Bounds.Width == 44, "Inspecting a save body does not pin or expand it");
                Save("history-save-cards-horizontal.png");
                Click("HistoryExpand-editor");
                Require(Card("editor").Bounds.Width == 224 && Find("HistoryDetails-editor") != null,
                    "Expanding a save restores its complete standalone card and details action");
                Present(rows);
                foreach (var height in new[] { 196, 240, 196 })
                {
                    window.Height = height;
                    Program.Pump(Task.Delay(100));
                    Layout();
                    var longBody = (Button)Find("HistoryDetails-agent")!;
                    var shortBody = (Button)Find("HistoryDetails-editor")!;
                    var message = (TextBlock)longBody.Content!;
                    var previewText = (string)message.GetType().GetProperty("PreviewText")!.GetValue(message)!;

                    Require(previewText.EndsWith("\u2026", StringComparison.Ordinal) && message.Text == rows[0].Summary,
                        "A long summary displays an ellipsis and preserves the complete text");
                    Require(Math.Abs(longBody.TranslatePoint(new Point(0, longBody.Bounds.Height), window)!.Value.Y
                        - shortBody.TranslatePoint(new Point(0, shortBody.Bounds.Height), window)!.Value.Y) < 0.1,
                        "Short and long summaries leave the same room for the footer after resizing");
                    Require(Find("HistoryCheckpoints") != null && Find("HistoryUserSaves") == null,
                        "History retains Checkpoints and leaves User saves in game settings");
                    Save("history-footer-" + height + ".png");
                }

                Require(Find("HistoryCollapse-editor") != null, "A history refresh retains the user's expansion choice");
                history.GetType().GetMethod("SetVertical")!.Invoke(history, new object[] { true });
                window.Width = 360;
                window.Height = 760;
                Layout();
                Require(Card("editor").Bounds.Height >= 160 && Card("data").Bounds.Height < 80,
                    "Vertical History uses compact save rows while preserving expanded cards");
                Require(Math.Abs(Centre("HistoryPin-data").Y - Centre("HistoryExpand-data").Y) < 0.1,
                    "Vertical compact-card actions share the same centre line");
                Inspect("data");
                Save("history-save-cards-vertical.png");
                Click("HistoryExpand-data");
                Click("HistoryCollapse-editor");
                Click("HistoryPin-data");
                var selected = Program.Field(history, "_selected");
                var undo = (Button)Program.Field(history, "_undo");
                Require(undo.IsEnabled && Equals(selected, "data"), "Collapsed save pins still select the complete Undo range");
                Click("HistoryExpand-editor");
                Require(Equals(Program.Field(history, "_selected"), selected), "Expanding a card does not change range selection");
                history.GetType().GetMethod("SetAdmission")!.Invoke(history, new object[] { true, false });
                Require(Find("HistoryPin-editor")!.IsEnabled == false, "Save pins retain active-activity admission protection");
                Click("HistoryCollapse-editor");
                Require(Find("HistoryExpand-editor") != null, "Presentation can collapse independently of mutation admission");
                history.GetType().GetMethod("SetAdmission")!.Invoke(history, new object[] { false, false });
                Present(new[] { rows[0], Entry("editor", "data", 4, HistoryStateEnum.Undone), Entry("data", "data", 5, HistoryStateEnum.Undone) });
                Require(((Button)Program.Field(history, "_redo")).IsEnabled == false, "Redo waits for an explicit collapsed-card pin");
                Click("HistoryPin-editor");
                Require(((Button)Program.Field(history, "_redo")).IsEnabled, "Redo selection works through a collapsed save's pin");
                Click("HistoryExpand-editor");
                Present(new[] { rows[0] });
                Present(rows);
                Require(Find("HistoryExpand-editor") != null, "Removed history entries release their transient expansion choice");
                history.GetType().GetMethod("SetVertical")!.Invoke(history, new object[] { false });
                window.Width = 1040;
                window.Height = 300;
                Layout();
                Require(Card("editor").Bounds.Width == 44 && Card("data").Bounds.Width == 44,
                    "Orientation changes retain the current compact state");
                Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { "Plum" });
                Present(rows);
                Save("history-save-cards-plum.png");
                Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
            }
            finally
            {
                window.Close();
            }

            HistoryRedoCardChecks.Run();
            HistoryLoadingChecks.Run();

            Control? Find(string id)
                => history.GetVisualDescendants().OfType<Control>().FirstOrDefault(item => AutomationProperties.GetAutomationId(item) == id);

            Border Card(string name)
                => (Border)(Find("HistorySaveCard-" + name)
                    ?? Find("HistoryRedoCard-" + name))!;

            Point Centre(string id)
            {
                var control = Find(id)!;

                return control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), history)!.Value;
            }

            void Inspect(string name)
            {
                Click("HistoryCollapsedDetails-" + name);
                var dialog = window.OwnedWindows.Single(item => AutomationProperties.GetAutomationId(item) == "HistoryDetailsDialog");
                OverlayLoadingChecks.WaitReady(dialog);
                using var capture = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height));
                capture.Render(dialog);
                capture.Save(Path.Combine(AppContext.BaseDirectory, "history-format-" + name + ".png"));
                var metadata = dialog.GetVisualDescendants().OfType<Grid>().Single(item => AutomationProperties.GetAutomationId(item) == "HistoryMetadata");
                Require(metadata.ColumnDefinitions.Count == 2 && metadata.RowDefinitions.Count > 4,
                    "Collapsed save opens the unchanged History details presentation");
                Require(dialog.GetVisualDescendants().OfType<Grid>().All(item => AutomationProperties.GetAutomationId(item) != "ActivityMetadata"),
                    "Activity summary changes do not alter History details");
                dialog.Close();
                Program.Pump(Task.Delay(30));
            }

            void Click(string id)
            {
                ((Button)Find(id)!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }

            void Present(HistoryEntryDto[] entries)
            {
                history.GetType().GetMethod("Present")!.Invoke(history, new[] { Program.Create("ProjectHistoryUpdateDto", entries, false, null!) });
                Layout();
                Program.Pump(Task.Delay(300));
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

        internal static HistoryEntryDto Entry(string name, string kind, long sequence, HistoryStateEnum state = HistoryStateEnum.Applied)
        {
            var operation = (AppliedEditDto)typeof(AppliedEditDto).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object?[] { "update", "source/main.js", "Updated source", null });

            return (HistoryEntryDto)typeof(HistoryEntryDto).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object?[] { name, "diff-" + name, kind == "regular"
                    ? string.Concat(Enumerable.Repeat("An agent made a prominent game update. ", 8))
                    : "Saved a small authored change.",
                    kind, "fingerprint", DateTimeOffset.UtcNow, null, null, null, state, new[] { operation }, null, "v4a", null, sequence });
        }

        private static void Require(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
