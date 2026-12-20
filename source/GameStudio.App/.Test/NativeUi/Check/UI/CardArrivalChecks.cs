using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class CardArrivalChecks
    {
        internal static void Run()
        {
            var model = Program.Create("DiffActivityModel");
            var presentation = model.GetType().Assembly.GetType("GameStudio.App.ActivityPresentationEnum")!;
            var activities = (Control)Program.Create("ActivitiesView", Enum.Parse(presentation, "Board"));
            var history = (Control)Program.Create("HistoryView");
            var panels = (Control)Program.Create("ProjectPanelsView", activities, history);

            var window = new Window
            {
                Content = panels, Width = 900, Height = 380,
                Position = new PixelPoint(-3000, 20), ShowActivated = false
            };

            try
            {
                window.Show();
                Call(panels, "SetActive", true);
                var initial = Program.Create("DiffActivityModel");
                Call(initial, "Begin", "existing", "Fixture", "Game", "Existing activity");
                var phase = initial.GetType().GetMethod("SetState")!.GetParameters()[1].ParameterType;
                var rejected = Enum.Parse(phase, "Rejected");
                Call(initial, "SetState", "existing", rejected, "Existing fault");
                Call(activities, "Present", "first", "Game", Call(initial, "Snapshot")!);
                Program.Pump(Task.Delay(40));
                var existing = ((IEnumerable)Program.Field(activities, "_cards")).Cast<Control>().Single();
                Check(Running(Program.Field(existing, "_arrival")) == false && Running(FaultArrival(existing)) == false,
                    "Initial activity and fault cards stay still");
                Call(initial, "SetState", "existing", rejected, "New fault");
                Call(activities, "Present", "first", "Game", Call(initial, "Snapshot")!);
                Program.Pump(Task.Delay(40));
                existing = ((IEnumerable)Program.Field(activities, "_cards")).Cast<Control>().Single();
                var fault = FaultArrival(existing);
                Check(Running(fault) == (bool)Program.Field(fault, "_motionAllowed") && Running(Program.Field(existing, "_arrival")) == false,
                    "Only the new fault animates on an existing activity");
                Call(activities, "Present", "fixture", "Game", Call(model, "Snapshot")!);
                Call(model, "Begin", "arrival", "Fixture", "Game", "New activity");
                Call(activities, "Present", "fixture", "Game", Call(model, "Snapshot")!);
                Call(panels, "ResultAvailable", "arrival");
                Program.Pump(Task.Delay(20));
                var card = ((IEnumerable)Program.Field(activities, "_cards")).Cast<Control>().Single();
                var arrival = Program.Field(card, "_arrival");
                var motion = (bool)Program.Field(arrival, "_motionAllowed");

                Check(Running(arrival) == motion, "New activity uses the shared arrival animation and respects reduced motion");
                Check(TimerStopped("_activityHeader") && TimerStopped("_historyHeader"), "Activities and History headers never start attention flashing");
                Check(activities.IsVisible && history.IsVisible == false, "Result attention still automatically focuses Activities");
                var originalBounds = card.Bounds;
                Program.Pump(Task.Delay(100));
                Check(card.Bounds == originalBounds, "Arrival animation does not move or resize layout slots");
                Save("card-arrival-activity.png");
                Program.Pump(Task.Delay(220));
                Check(Running(arrival) == false && card.Opacity == 1, "Arrival settles and releases its timer");
                Call(activities, "Present", "fixture", "Game", Call(model, "Snapshot")!);
                Call(panels, "SetActive", false);
                Call(panels, "SetActive", true);
                Program.Pump(Task.Delay(20));
                Check(Running(arrival) == false, "Identical snapshots and reactivation do not replay activity arrivals");

                Call(history, "SetVertical", true);
                Call(history, "SetVertical", false);
                var entry = Entry();
                Call(history, "Present", Program.Create("ProjectHistoryUpdateDto", new[] { entry }, false, null!));
                Call(panels, "HistoryUpdated", entry.Name);
                Program.Pump(Task.Delay(40));
                Check(Running(((IDictionary)Program.Field(history, "_arrivals"))[entry.Name]!) == false,
                    "History placeholders and docking before load leave the first populated snapshot quiet");
                Call(panels, "ResultAvailable", "arrival");
                Call(history, "ResetArrivals");
                Call(history, "Present", Program.Create("ProjectHistoryUpdateDto", Array.Empty<HistoryEntryDto>(), false, null!));
                Call(history, "Present", Program.Create("ProjectHistoryUpdateDto", new[] { entry }, false, null!));
                var arrivals = (IDictionary)Program.Field(history, "_arrivals");
                var saveArrival = arrivals[entry.Name]!;
                Check(Running(saveArrival) == false, "Hidden History defers new save-card animation");
                Call(panels, "HistoryUpdated", entry.Name);
                Program.Pump(Task.Delay(90));
                var frame = (Border)((IDictionary)Program.Field(history, "_cards"))[entry.Name]!;
                Check(frame.Bounds.Width == 44 && Running(saveArrival) == motion, "Data save arrives in its actual collapsed rail without expanding");
                Check(TimerStopped("_historyHeader"), "Showing new History does not flash its tab");
                Save("card-arrival-collapsed-save.png");
                Call(history, "SetActive", false);
                Check(Running(saveArrival) == false && ((Control)Program.Field(saveArrival, "_target")).Opacity == 1,
                    "Hiding a card stops its animation and restores its appearance");
                Call(history, "SetActive", true);
                Program.Pump(Task.Delay(20));
                Check(Running(saveArrival) == false, "Returning to History does not replay a consumed arrival");
                Call(history, "Present", Program.Create("ProjectHistoryUpdateDto", new[] { entry }, false, null!));
                Call(history, "SetVertical", true);
                Program.Pump(Task.Delay(20));
                Check(((IDictionary)Program.Field(history, "_arrivals")).Values.Cast<object>().All(item => Running(item) == false),
                    "History refresh and docking changes do not replay existing cards");
                Call(panels, "FaultAvailable", "arrival");
                Program.Pump(Task.Delay(20));
                Check(activities.IsVisible && TimerStopped("_activityHeader"), "Fault attention still focuses Activities without tab flashing");

                var gameHeader = (Control)Program.Create("StudioTabHeaderView", new Grid(), false);
                window.Content = gameHeader;
                Call(gameHeader, "SetAttention", true, true);
                Program.Pump(Task.Delay(20));
                Check(((Avalonia.Threading.DispatcherTimer)Program.Field(gameHeader, "_attention")).IsEnabled,
                    "Shared game-tab attention still flashes while panel headings remain steady");
            }
            finally
            {
                ((IDisposable)activities).Dispose();
                window.Close();
            }

            bool TimerStopped(string header)
                => ((Avalonia.Threading.DispatcherTimer)Program.Field(Program.Field(panels, header), "_attention")).IsEnabled == false;

            void Save(string name)
            {
                using var image = new RenderTargetBitmap(new PixelSize((int)panels.Bounds.Width, (int)panels.Bounds.Height));
                image.Render(panels);
                image.Save(Path.Combine(AppContext.BaseDirectory, name));
            }
        }

        internal static HistoryEntryDto Entry(string summary = "Saved authored change")
        {
            var operation = (AppliedEditDto)typeof(AppliedEditDto).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object?[] { "update", "source/main.js", "Updated source", null });

            return (HistoryEntryDto)typeof(HistoryEntryDto).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object?[] { "arrival-save", "diff-arrival", summary, "data", "fingerprint", DateTimeOffset.UtcNow,
                    null, null, null, HistoryStateEnum.Applied, new[] { operation }, null, "v4a", null, 1L });
        }

        private static object FaultArrival(Control card)
        {
            var failures = (IEnumerable)card.GetType().GetProperty("FailureViews")!.GetValue(card)!;

            return Program.Field(failures.Cast<object>().First(), "_arrival");
        }

        private static bool Running(object arrival)
            => (bool)arrival.GetType().GetProperty("IsRunning")!.GetValue(arrival)!;

        private static object? Call(object owner, string name, params object[] args)
            => owner.GetType().GetMethod(name)!.Invoke(owner, args);

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
