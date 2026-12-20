using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class CheckPagesChecks
    {
        private static readonly List<object> Requests = new();
        private static TaskCompletionSource<bool>? _pending;

        public static void Run()
        {
            CheckReadQueue();
            var surface = new StackPanel { Spacing = 12 };

            var window = new Window
            {
                Width = 950, Height = 520, Content = surface, Position = new PixelPoint(-3000, 30), ShowActivated = false,
                FontFamily = new FontFamily("Segoe UI")
            };

            var views = new List<Control>();
            var presentation = Assembly.Load("GameStudio.App").GetType("GameStudio.App.ActivityPresentationEnum")!;

            try
            {
                window.Show();
                foreach (var mode in new[] { "Board", "Vertical" })
                {
                    var view = (Control)Program.Create("ActivitiesView", Enum.Parse(presentation, mode));
                    view.Height = 220;
                    surface.Children.Add(view);
                    views.Add(view);
                    var changed = view.GetType().GetEvent("ActionRequestedEvt")!;
                    var argument = Expression.Parameter(changed.EventHandlerType!.GenericTypeArguments[0]);
                    var callback = Expression.Call(typeof(CheckPagesChecks).GetMethod(nameof(Record), BindingFlags.Static | BindingFlags.NonPublic)!, Expression.Convert(argument, typeof(object)));
                    changed.AddEventHandler(view, Expression.Lambda(changed.EventHandlerType, callback, argument).Compile());

                    foreach (var phase in new[] { "waiting", "rejected", "processing", "ready", "blocked", "succeeded" })
                    {
                        Present(phase, false);
                        var check = ActionButton("Check pages");
                        var cancel = ActionButton("Cancel all");
                        Check(check.IsEnabled == (phase is "waiting" or "rejected"), mode + " · " + phase + " has correct Check pages availability");
                        Check(view.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button) != "ActivityReadCode"), "Individual cards no longer contain the read action");
                        Check(cancel.IsVisible == (phase != "succeeded"), mode + " only shows Cancel all for cancellable activity");
                        if (cancel.IsVisible == false)
                        {
                            Check(check.Bounds.Height == 26 && check.IsVisible, "Check pages remains available after work ends");
                            continue;
                        }

                        Check(check.Bounds.Height == 26 && cancel.Bounds.Height == 26, "Toolbar actions share the compact height");
                        Check(Math.Abs(check.Bounds.Width - cancel.Bounds.Width) < 0.1, "Toolbar actions share the same width");
                        var left = cancel.TranslatePoint(default, window)!.Value;
                        var right = check.TranslatePoint(default, window)!.Value;
                        Check(Math.Abs(left.X - right.X) < 0.1 && Math.Abs(right.Y - left.Y - cancel.Bounds.Height - 8) < 0.1,
                            mode + " stacks Check pages beneath Cancel all like History");
                        Check(ComposedAlignmentChecks.Audit(cancel, "cancel-all-" + mode + "-" + phase, 0.01) == 0,
                            "Cancel all icon and caption painted centres match in " + mode + " · " + phase);
                        Check(ComposedAlignmentChecks.Audit(check, "check-pages-" + mode + "-" + phase) == 0,
                            "Check pages artwork aligns with its caption in " + mode + " · " + phase);
                    }

                    Present("waiting", false);
                    foreach (var state in new[] { "hover", "pressed", "disabled" })
                    {
                        foreach (var name in new[] { "Cancel all", "Check pages" })
                        {
                            var button = ActionButton(name);
                            button.IsEnabled = state != "disabled";
                            ((IPseudoClasses)button.Classes).Set(":pointerover", state is "hover" or "pressed");
                            ((IPseudoClasses)button.Classes).Set(":pressed", state == "pressed");
                        }

                        Program.Pump(Task.Delay(15));
                        Check(ComposedAlignmentChecks.Audit(ActionButton("Cancel all"), "cancel-all-" + mode + "-" + state, 0.01) == 0,
                            "Cancel all retains exact painted alignment in " + mode + " · " + state);
                        Check(ComposedAlignmentChecks.Audit(ActionButton("Check pages"), "check-pages-" + mode + "-" + state) == 0,
                            "Check pages retains painted alignment in " + mode + " · " + state);
                    }

                    foreach (var name in new[] { "Cancel all", "Check pages" })
                    {
                        var button = ActionButton(name);
                        ((IPseudoClasses)button.Classes).Set(":pointerover", false);
                        ((IPseudoClasses)button.Classes).Set(":pressed", false);
                    }

                    Present("waiting", true);
                    Check(ActionButton("Check pages").IsEnabled == false && ActionButton("Cancel all").IsEnabled, "Resource-only work enables Cancel all without enabling patch checks");
                    view.GetType().GetMethod("SetPageAvailable")!.Invoke(view, new object[] { true });
                    Check(ActionButton("Check pages").IsEnabled, "Visible page enables discovery without a patch activity");
                    Requests.Clear();
                    _pending = new TaskCompletionSource<bool>();
                    ActionButton("Check pages").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(ActionButton("Check pages").IsEnabled == false && Requests.Count == 1, "A pending check prevents duplicate toolbar requests");
                    Check(Requests[0].GetType().GetProperty("Action")!.GetValue(Requests[0])!.ToString() == "CheckPages", "Toolbar routes the batch CheckPages action");
                    Check((string)Requests[0].GetType().GetProperty("ActivityId")!.GetValue(Requests[0])! == "", "Check pages is game-scoped rather than bound to one card");
                    Present("waiting", false);
                    Check(ActionButton("Check pages").IsEnabled == false, "Snapshot refresh cannot re-enable a pending check");
                    Check(ActionButton("Check pages").Content?.GetType().Name == "BusyIndicatorView", "Scanning replaces caption with spinner");
                    _pending.SetResult(true);
                    Program.Pump(Task.Delay(350));
                    Check(ActionButton("Check pages").IsEnabled, "The toolbar restores after checking completes");
                    _pending = null;

                    if (mode == "Board")
                    {
                        var page = view.GetType().GetProperty("Page")!.GetValue(view)!;
                        Check(((Grid)Program.Field(page, "_layout")).ColumnDefinitions[0].Width.Value == 112,
                            "Horizontal Activities uses the same 112-DIP command column as History");

                        foreach (var width in new[] { 430, 950 })
                        {
                            window.Width = width;
                            foreach (var vertical in new[] { true, false, true, false })
                            {
                                view.GetType().GetMethod("SetVertical")!.Invoke(view, new object[] { vertical });
                                Program.Pump(Task.Delay(15));
                                var cancel = ActionButton("Cancel all");
                                var check = ActionButton("Check pages");
                                var top = cancel.TranslatePoint(default, window)!.Value;
                                var bottom = check.TranslatePoint(default, window)!.Value;

                                Check(Math.Abs(top.X - bottom.X) < 0.1 && Math.Abs(bottom.Y - top.Y - cancel.Bounds.Height - 8) < 0.1,
                                    "Check pages stays beneath Cancel all after docking=" + vertical + " at " + width + " DIP");
                                Check(Math.Abs(cancel.Bounds.Width - check.Bounds.Width) < 0.1,
                                    "Stacked Activities commands retain matching widths after docking and resizing");
                                Check(ComposedAlignmentChecks.Audit(cancel, "cancel-all-docked-" + vertical + "-" + width, 0.01) == 0,
                                    "Cancel all retains exact painted alignment after docking and resizing");
                            }
                        }
                    }

                    void Present(string phase, bool resource)
                    {
                        var id = resource
                            ? "resource-toolbar"
                            : "diff-toolbar";

                        var activity = Program.Create("DiffActivityDto", id, "Fixture", "Private game", mode + " · " + phase,
                            phase, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), null!, null!, null!);

                        var items = Array.CreateInstance(activity.GetType(), 1);
                        items.SetValue(activity, 0);
                        view.GetType().GetMethod("Present")!.Invoke(view, new object[] { "private-project", "Private game", items });
                        Program.Pump(Task.Delay(15));
                    }

                    Button ActionButton(string name)
                        => view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);
                }

                var defaults = Program.Create("CardPageView", new StackPanel(), new StackPanel());
                Check(((Grid)Program.Field(defaults, "_layout")).ColumnDefinitions[0].Width.Value == 112, "Default History command width remains unchanged");

                using var image = new RenderTargetBitmap(new PixelSize(950, 520));
                image.Render(window);
                image.Save(Path.Combine(AppContext.BaseDirectory, "check-pages-toolbar.png"));
            }
            finally
            {
                _pending?.TrySetResult(true);
                _pending = null;
                window.Close();
                foreach (var view in views)
                    ((IDisposable)view).Dispose();
            }
        }

        private static void CheckReadQueue()
        {
            var browser = Program.Create("BrowserView", "CheckPages-" + Guid.NewGuid().ToString("N"));
            var gate = (SemaphoreSlim)Program.Field(Program.Field(browser, "_responses"), "_watchGate");
            var read = browser.GetType().GetMethod("ReadCodeFromPageAsync")!;
            var packet = Program.Create("ProjectPacketDto", Array.Empty<string>(), "fixture", "", "diff-check", "Fixture");
            packet.GetType().GetProperty("ActivityId")!.SetValue(packet, "task-check");
            var validations = 0;
            Func<bool> current = () => ++validations > 0;

            Task<string> Request(CancellationToken token)
                => (Task<string>)read.Invoke(browser, new object[] { packet, token, current })!;

            try
            {
                gate.Wait();
                var pending = Request(CancellationToken.None);
                Check(!pending.IsCompleted && validations == 0, "Manual check queues behind a background read");
                gate.Release();
                Program.Pump(pending);
                Check(validations == 1 && gate.CurrentCount == 1 && pending.Result.Contains("no longer available", StringComparison.Ordinal),
                    "Queued check revalidates the page after release and returns the gate");

                gate.Wait();
                using var cancelled = new CancellationTokenSource();
                var aborted = Request(cancelled.Token);
                cancelled.Cancel();
                Program.Pump(Task.WhenAny(aborted));
                Check(aborted.IsCanceled && gate.CurrentCount == 0, "Cancelled waiter leaves the background read alone");
                var timeout = Request(CancellationToken.None);
                Program.Pump(timeout);
                Check(timeout.Result.StartsWith("Timed out", StringComparison.Ordinal) && gate.CurrentCount == 0,
                    "Stalled read has a bounded wait without releasing another reader's gate");
                gate.Release();
                Program.Pump(Request(CancellationToken.None));
                Check(validations == 2 && gate.CurrentCount == 1, "Subsequent page checks still run");
            }
            finally
            {
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
            }
        }

        private static Task Record(object request)
        {
            Requests.Add(request);

            return _pending?.Task
                ?? Task.CompletedTask;
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
