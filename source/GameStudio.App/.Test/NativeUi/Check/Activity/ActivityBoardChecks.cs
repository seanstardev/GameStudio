using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Diagnostics;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class ActivityBoardChecks
    {
        public static void Run(bool includePosting = true)
        {
            VerifyRetainedCards();
            VerifySharedCards();
            VerifyCloseStates();
            VerifyRequestTextLayout();
            if (includePosting)
                VerifyErrorPosting();
        }

        private static void VerifyRetainedCards()
        {
            var model = Program.Create("DiffActivityModel");
            var view = (Control)Program.Create("ActivitiesView", Enum.Parse(model.GetType().Assembly.GetType("GameStudio.App.ActivityPresentationEnum")!, "Board"));
            var window = new Window { Content = view, Width = 700, Height = 400, Position = new PixelPoint(-3000, 40), ShowActivated = false };
            var state = model.GetType().GetMethod("SetState")!;
            var canceled = Enum.Parse(state.GetParameters()[1].ParameterType, "Canceled");
            var rejected = Enum.Parse(state.GetParameters()[1].ParameterType, "Rejected");

            try
            {
                window.Show();
                Call("Begin", "first", "Fixture", "Game", "Keep this card");
                state.Invoke(model, new[] { "first", rejected, "Fault to preserve" });
                Call("Begin", "remove", "Fixture", "Game", "Cancel this card");
                Present();
                var retained = Card(view);
                var failure = Failures(retained).Single();
                var snapshot = retained.GetType().GetProperty("Snapshot")!.GetValue(retained);
                var changes = 0;
                var evt = model.GetType().GetEvent("ChangedEvt")!;
                var parameters = evt.EventHandlerType!.GetMethod("Invoke")!.GetParameters().Select(item => Expression.Parameter(item.ParameterType)).ToArray();
                Action changed = () => { changes++; Present(); };
                evt.AddEventHandler(model, Expression.Lambda(evt.EventHandlerType, Expression.Invoke(Expression.Constant(changed)), parameters).Compile());
                using ((IDisposable)Call("DeferNotifications")!)
                {
                    state.Invoke(model, new[] { "remove", canceled, "Canceled" });
                    Check((bool)Call("Dismiss", "remove")!, "Cancelled row is immediately removable inside notification scope");
                    Check(changes == 0, "Cancellation state and removal defer transient board updates");
                }

                Check(changes == 1, "Cancel and removal publish exactly one final board snapshot");
                Check(ReferenceEquals(Card(view), retained) && ReferenceEquals(Failures(Card(view)).Single(), failure),
                    "Cancelling another activity retains the exact surviving card and fault controls");
                Check(ReferenceEquals(retained.GetType().GetProperty("Snapshot")!.GetValue(retained), snapshot),
                    "Unrelated activity state is untouched");
                window.UpdateLayout();
            }
            finally
            {
                ((IDisposable)view).Dispose();
                window.Close();
            }

            object? Call(string name, params object[] args)
                => model.GetType().GetMethod(name)!.Invoke(model, args);

            void Present()
                => view.GetType().GetMethod("Present")!.Invoke(view, new[] { "fixture", "Game", Call("Snapshot") });
        }

        private static void VerifyCloseStates()
        {
            var model = Program.Create("DiffActivityModel");
            var state = model.GetType().GetMethod("SetState")!;
            var layouts = model.GetType().Assembly.GetType("GameStudio.App.ActivityPresentationEnum")!;
            var window = new Window { Width = 500, Height = 280, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            window.Show();

            try
            {
                foreach (var layout in new[] { "Board", "Vertical" })
                foreach (var phase in new[] { "Waiting", "Processing", "Rejected", "Canceled", "Failed", "Succeeded", "Applying" })
                {
                    Call("Begin", "close", "Fixture", "Game", "Close state test");
                    state.Invoke(model, new object[] { "close", Enum.Parse(state.GetParameters()[1].ParameterType, phase), "Fixture state" });
                    var activity = ((IEnumerable)Call("Snapshot")!).Cast<object>().Single();
                    var card = (Border)Program.Create("ActivityCardView", "project", activity, Enum.Parse(layouts, layout));
                    var actions = new List<object>();
                    Subscribe(card, actions);
                    window.Content = card;
                    Program.Pump(Task.Delay(30));
                    var close = card.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ActivityClose");
                    Check(close.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any()
                        && close.GetVisualDescendants().OfType<TextBlock>().Any() == false && close.Margin.Right == 0,
                        layout + " " + phase + " uses one icon-only X without extra right margin");
                    Check(close.IsEnabled == (phase != "Applying"), "The shared X protects an applying activity");
                    if (phase != "Applying")
                    {
                        close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                        var expected = phase is "Waiting" or "Processing" or "Rejected"
                            ? "Cancel"
                            : "Dismiss";

                        Check(actions.Count == 1 && Value(actions[0], "Action") == expected,
                            layout + " " + phase + " routes its X to the correct lifecycle action");
                    }
                    ((IDisposable)card).Dispose();
                    Call("Reset");
                }
            }
            finally
            {
                window.Close();
            }

            object? Call(string name, params object[] args)
                => model.GetType().GetMethod(name)!.Invoke(model, args);
        }

        private static void VerifyRequestTextLayout()
            => ActivityDetailsChecks.Run();

        private static void VerifySharedCards()
        {
            var model = Program.Create("DiffActivityModel");
            Begin("first");
            Begin("second");
            Reject("First failed edit · logs/log-first.txt");
            Reject("Second failed edit · logs/log-second.txt");
            var presentation = model.GetType().Assembly.GetType("GameStudio.App.ActivityPresentationEnum")!;
            var vertical = (Control)Program.Create("ActivitiesView", Enum.Parse(presentation, "Vertical"));
            var board = (Control)Program.Create("ActivitiesView", Enum.Parse(presentation, "Board"));
            var actions = new List<object>();
            Subscribe(vertical, actions);
            Subscribe(board, actions);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*"), ColumnSpacing = 16 };
            grid.Children.Add(vertical);
            Grid.SetColumn(board, 1);
            grid.Children.Add(board);
            var window = new Window { Width = 1300, Height = 620, Content = grid, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            window.Show();

            try
            {
                Present();
                SettlePops();
                Check(((StackPanel)Program.Field(vertical, "_items")).Orientation == Orientation.Vertical
                    && ((StackPanel)Program.Field(board, "_items")).Orientation == Orientation.Horizontal,
                    "Shared activity list supports vertical stacking and horizontal board stacking");
                var verticalCard = Card(vertical);
                var boardCard = Card(board);
                Check(verticalCard.GetType() == boardCard.GetType() && ReferenceEquals(Program.Field(verticalCard, "_activity"), Program.Field(boardCard, "_activity")),
                    "Both surfaces use the same card class and exact immutable activity data");
                foreach (var card in new[] { verticalCard, boardCard })
                {
                    var logo = card.GetVisualDescendants().OfType<Control>().Single(control => AutomationProperties.GetAutomationId(control) == "ActivityAgentLogo");
                    Check(ReferenceEquals(((Panel)logo.Parent!).Children.Last(), logo), "Agent logo follows the shared activity status icons");
                    Check(card.GetVisualDescendants().OfType<Control>().Count(control => AutomationProperties.GetAutomationId(control) is "ActivityHeadingDivider" or "ActivityActionDivider") == 1,
                        "Both activity presentations separate the heading from the body without an empty footer");
                }
                foreach (var view in new[] { verticalCard, boardCard })
                {
                    var close = view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "ActivityClose");
                    var heading = (Control)close.Parent!;
                    Check(close.Bounds.Y <= 11 && close.Bounds.Right >= heading.Bounds.Width - 1, "Activity X sits in the top-right heading");
                }
                var boardMain = ((Panel)((Border)boardCard).Child!).Children.Last();
                var statusTime = boardCard.GetVisualDescendants().OfType<TextBlock>().Single(item => AutomationProperties.GetAutomationId(item) == "ActivityStatusTime");
                Check(statusTime.FontSize == 11 && Math.Abs(statusTime.TranslatePoint(default, boardMain)!.Value.X) < 1
                    && statusTime.TranslatePoint(default, boardCard)!.Value.Y >= 34,
                    $"Activity status and elapsed time sit beneath the title at the same left inset as History: {statusTime.TranslatePoint(default, boardCard)}, font {statusTime.FontSize}, bounds {boardCard.Bounds}");
                Check(double.IsNaN(boardCard.Width) && double.IsNaN(boardCard.Height), "Board activity cards have no fixed width or height");
                CheckErrors(verticalCard, false);
                CheckErrors(boardCard, true);
                var boardScroll = board.GetVisualDescendants().OfType<ScrollViewer>().Single(viewer => ReferenceEquals(viewer.Content, Program.Field(board, "_items")));
                Check(Math.Abs(boardCard.Bounds.Height - boardScroll.Viewport.Height) <= 2,
                    "Board cards fill the available pane height");
                var verticalHeading = ((Panel)((Border)verticalCard).Child!).Children[1];
                Check(Failures(verticalCard).All(error => error.TranslatePoint(default, verticalCard)!.Value.Y + error.Bounds.Height
                    <= verticalHeading.TranslatePoint(default, verticalCard)!.Value.Y), "Vertical faults precede the activity heading");
                var boardFailures = Failures(boardCard);
                var mainOrigin = boardMain.TranslatePoint(default, boardCard)!.Value;
                Check(boardFailures.All(error => error.TranslatePoint(default, boardCard)!.Value.X + error.Bounds.Width <= mainOrigin.X
                    && error.TranslatePoint(default, boardCard)!.Value.Y <= mainOrigin.Y + 1),
                    "Horizontal faults precede the activity body on the left");
                Check(boardFailures.All(error => error.Bounds.Height >= boardCard.Bounds.Height - 20),
                    "Board error sub-items also fill the activity height");
                window.Height = 420;
                Program.Pump(Task.Delay(80));
                Check(Math.Abs(boardCard.Bounds.Height - boardScroll.Viewport.Height) <= 2,
                    "Board card height follows a smaller pane");
                window.Height = 620;
                Program.Pump(Task.Delay(80));
                var newest = ((IEnumerable)Program.Field(board, "_snapshot")).Cast<object>().Single(item => (string)item.GetType().GetProperty("DiffId")!.GetValue(item)! == "first");
                var errors = ((IEnumerable)newest.GetType().GetProperty("Failures")!.GetValue(newest)!).Cast<object>().ToArray();
                var oldId = (string)errors[1].GetType().GetProperty("Id")!.GetValue(errors[1])!;
                var oldView = boardCard.GetVisualDescendants().OfType<Border>().Single(view => AutomationProperties.GetAutomationId(view) == "ActivityFailure-" + oldId);
                Check((bool)oldView.GetType().GetProperty("IsExpanded")!.GetValue(oldView)! == false && oldView.Bounds.Width == 44,
                    "Older board failures default to a narrow expandable rail");
                var railStatus = oldView.GetVisualDescendants().OfType<StackPanel>().Single(panel => panel.Children.OfType<TextBlock>().Any());
                var railTop = railStatus.TranslatePoint(default, oldView)!.Value.Y;
                Check(railStatus.VerticalAlignment == VerticalAlignment.Top && railTop < 90,
                    "Collapsed failure warning and number stay near the top below the top X and expand button");
                oldView.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button)?.StartsWith("Expand #", StringComparison.Ordinal) == true).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(30));
                var parentBorder = (Border)boardCard;

                var normalWidth = boardMain.Bounds.Width + parentBorder.Padding.Left + parentBorder.Padding.Right
                    + parentBorder.BorderThickness.Left + parentBorder.BorderThickness.Right;

                Check(Math.Abs(oldView.Bounds.Width - (normalWidth - parentBorder.Padding.Right)) < 1,
                    "Expanded fault width matches a normal activity card minus its containing card's right padding");

                foreach (var fault in new[] { oldView, (Border)Failures(boardCard)[0] })
                {
                    var number = fault.GetVisualDescendants().OfType<TextBlock>()
                        .Single(item => AutomationProperties.GetAutomationId(item) == "ActivityFailureNumber");

                    var timestamp = fault.GetVisualDescendants().OfType<TextBlock>()
                        .Single(item => AutomationProperties.GetAutomationId(item) == "ActivityFailureTimestamp");

                    var numberOrigin = number.TranslatePoint(default, fault)!.Value;
                    var timestampOrigin = timestamp.TranslatePoint(default, fault)!.Value;

                    Check(timestampOrigin.Y >= numberOrigin.Y + number.Bounds.Height
                        && Math.Abs(timestampOrigin.X - numberOrigin.X) < 1
                        && timestampOrigin.X + timestamp.Bounds.Width <= fault.Bounds.Width - fault.Padding.Right,
                        "Fault date/time has its own complete row beneath the number, with the same left inset");
                }

                var post = oldView.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button)?.StartsWith("Post correction:", StringComparison.Ordinal) == true);
                var actionRow = (Panel)post.Parent!;
                Check(Math.Abs(post.Bounds.Width - actionRow.Bounds.Width) < 1
                    && post.Bounds.Height == 30 && post.Background is DrawingBrush
                    && post.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Count() == 2
                    && oldView.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetName(button)?.StartsWith("Copy error", StringComparison.Ordinal) != true),
                    "Post correction fills the fault footer with two icons and the compact Ask agent treatment");
                post.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(((Button)Program.Field(board, "_cancelAll")).IsEnabled, "The board provides Cancel all for rejected/terminal activities");
                Check(actions.Count == 1 && Value(actions[0], "ActivityId") == "first" && Value(actions[0], "FailureId") == oldId
                    && Value(actions[0], "ProjectId") == "project" && Value(actions[0], "Action") == "PostError",
                    "Posting an older failure routes its exact project, activity and failure identity");
                ((Button)Program.Field(board, "_cancelAll")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(Value(actions[^1], "Action") == "CancelAll" && Value(actions[^1], "ActivityId") == "",
                    "The board Cancel all button uses the same scoped controller command");
                Reject("Third failed edit");
                Present();
                SettlePops();
                Check(Failures(Card(vertical)).Length == 3 && Failures(Card(board)).Length == 3,
                    "A later failure updates both views without losing earlier attempts");
                Check((bool)Failures(Card(board))[0].GetType().GetProperty("IsExpanded")!.GetValue(Failures(Card(board))[0])!
                    && (bool)Failures(Card(board))[2].GetType().GetProperty("IsExpanded")!.GetValue(Failures(Card(board))[2])!,
                    "The newest error expands while a manually expanded older error stays expanded");
                using var image = new RenderTargetBitmap(new PixelSize(1300, 620));
                image.Render(grid);
                image.Save(Path.Combine(AppContext.BaseDirectory, "activity-board-shared.png"));
                var newestView = Failures(Card(board))[0];
                newestView.GetType().GetMethod("PopIn")!.Invoke(newestView, null);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Check(IsPopping(newestView), "A new failure begins its short pop animation");
                board.GetType().GetMethod("SetActive")!.Invoke(board, new object[] { false });
                Check(IsPopping(newestView) == false && newestView.Opacity == 1,
                    "Hiding the activity pane stops its pop and restores full visibility");
                board.GetType().GetMethod("SetActive")!.Invoke(board, new object[] { true });
                Check(IsPopping(newestView) == false, "Restoring a pane does not replay an already observed failure pop");
                var remove = newestView.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Remove #3");
                Check(remove.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any()
                    && remove.GetVisualDescendants().OfType<TextBlock>().Any() == false && remove.HorizontalAlignment == HorizontalAlignment.Right
                    && remove.VerticalAlignment == VerticalAlignment.Top, "Failure removal is an X-only vector button anchored top right");
                remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var removal = actions[^1];
                Check(Value(removal, "Action") == "RemoveFailure" && Value(removal, "FailureId") == (string)newestView.GetType().GetProperty("FailureId")!.GetValue(newestView)!,
                    "Failure removal routes the exact sub-item identity");
                vertical.GetType().GetMethod("SetFailureExpanded")!.Invoke(vertical, new object[] { "first", oldId, false });
                Program.Pump(Task.Delay(40));
                var compactVertical = Failures(Card(vertical)).Single(view => Value(view, "FailureId") == oldId);
                Check(Value(compactVertical, "IsExpanded") == "False" && compactVertical.Bounds.Height < 85,
                    "A collapsed vertical fault uses a compact expandable row");
                compactVertical.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button)?.StartsWith("Expand #", StringComparison.Ordinal) == true)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(Value(compactVertical, "IsExpanded") == "True", "Vertical faults can be expanded again after automatic collapse");
                vertical.GetType().GetMethod("SetFailureExpanded")!.Invoke(vertical, new object[] { "first", oldId, false });
                Program.Pump(Task.Delay(30));
                using (var preview = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height)))
                {
                    preview.Render(window);
                    preview.Save(Path.Combine(AppContext.BaseDirectory, "activity-fault-collapsed-vertical.png"));
                }
                model.GetType().GetMethod("RemoveFailure")!.Invoke(model, new object[] { "first", Value(removal, "FailureId") });
                Present();
                Check(Failures(Card(vertical)).Length == 2 && Failures(Card(board)).Length == 2,
                    "Removing one failure updates both shared activity views");
                model.GetType().GetMethod("Reset")!.Invoke(model, null);
                Present();
                Check(((Button)Program.Field(board, "_cancelAll")).IsEnabled == false, "Cancel all disables when the board has no eligible entries");
                Console.WriteLine("PASS Shared activity cards, immutable data, independent layout, failure ordering and exact sub-item actions.");
            }
            finally
            {
                ((IDisposable)vertical).Dispose();
                ((IDisposable)board).Dispose();
                window.Close();
            }

            void SettlePops()
            {
                Program.Pump(Task.Delay(20));
                var deadline = DateTime.UtcNow.AddSeconds(3);
                while (new[] { vertical, board }.SelectMany(view => view.GetVisualDescendants()).OfType<Control>()
                    .Where(view => view.GetType().Name is "ActivityFailureView" or "ActivityCardView")
                    .Any(IsPopping)
                    && DateTime.UtcNow < deadline)
                    Program.Pump(Task.Delay(30));
                Check(new[] { vertical, board }.SelectMany(view => view.GetVisualDescendants()).OfType<Control>()
                    .Where(view => view.GetType().Name is "ActivityFailureView" or "ActivityCardView")
                    .All(view => view.Opacity == 1 && IsPopping(view) == false),
                    "New failure pop-in settles fully and releases its animation timer");
            }

            void Begin(string id)
                => model.GetType().GetMethod("Begin")!.Invoke(model, new object[] { id, "Fixture agent", "Game", "Move objects and save their positions." });

            void Reject(string message)
            {
                var method = model.GetType().GetMethod("SetState")!;
                method.Invoke(model, new object[] { "first", Enum.Parse(method.GetParameters()[1].ParameterType, "Rejected"), message });
            }

            void Present()
            {
                var snapshot = model.GetType().GetMethod("Snapshot")!.Invoke(model, null)!;
                foreach (var view in new[] { vertical, board })
                {
                    view.GetType().GetMethod("Present")!.Invoke(view, new[] { "project", "Game", snapshot });
                    view.GetType().GetMethod("SetActive")!.Invoke(view, new object[] { true });
                }
            }
        }

        private static void VerifyErrorPosting()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "activity-post-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "game.html"), "<!doctype html><title>Private game</title>");
            var files = Program.Create("ProjectFilesProxy", folder, false);
            var project = Program.Create("ProjectSessionView", files);
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Fixture", "https://activity-post.invalid/icon.png", "https://activity-post.invalid/chat", "Private fixture", false, "", Array.Empty<string>());
            var other = Program.Create("AgentDefinitionDto", "other", "Other", "https://activity-post.invalid/icon.png", "https://activity-post.invalid/other", "Private fixture", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 2);
            agents.SetValue(agent, 0);
            agents.SetValue(other, 1);
            var catalog = Program.Create("AgentCatalogDto", agents, Array.Empty<string>());
            var store = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));
            store.GetType().GetMethod("Save")!.Invoke(store, new[] { catalog });
            var providers = (Control)Program.Create("AiBrowserTabsView", new Border(), store, Program.Create("AppSettings", Path.Combine(folder, "Workspace")));
            var browser = (Control)providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers)!;
            var window = new Window { Width = 900, Height = 650, Content = providers, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            var main = (Window)Program.Create("MainWindowView");
            Program.Set(main, "_log", Program.Create("AppLog", folder));
            Program.Set(main, "_providers", providers);
            Program.Set(main, "_activeProject", project);
            Program.Set(main, "_projectFiles", files);
            Program.Set(main, "_studio", project.GetType().GetProperty("Browser")!.GetValue(project)!);
            Program.Set(main, "_ai", browser);
            ((IList)Program.Field(main, "_projects")).Add(project);
            var selection = main.GetType().GetMethod("OnAgentSelectionChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            providers.GetType().GetEvent("SelectionChangedEvt")!.AddEventHandler(providers, Delegate.CreateDelegate(typeof(Action), main, selection));
            window.Show();

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 30);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                core.AddWebResourceRequestedFilter("https://activity-post.invalid/*", CoreWebView2WebResourceContext.All);

                core.WebResourceRequested += (_, args) =>
                {
                    const string html = "<!doctype html><textarea id='editor' style='width:500px;height:150px'>Old partial chat</textarea><script>window.sent=0;window.drops=0;document.addEventListener('drop',event=>{event.preventDefault();window.drops++;});</script><button onclick='sent++'>Send</button>";
                    args.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html; charset=utf-8");
                };

                browser.GetType().GetMethod("Navigate")!.Invoke(browser, new object[] { new Uri("https://activity-post.invalid/chat") });
                for (var attempt = 0; attempt < 200 && Read("!!document.querySelector('#editor')") != "true"; attempt++)
                    Program.Pump(Task.Delay(25));

                var model = project.GetType().GetProperty("Activities")!.GetValue(project)!;
                model.GetType().GetMethod("Begin")!.Invoke(model, new object[] { "activity", "Fixture", "Game", "Edit scene" });
                var state = model.GetType().GetMethod("SetState")!;
                state.Invoke(model, new object[] { "activity", Enum.Parse(state.GetParameters()[1].ParameterType, "Rejected"), "First exact error · logs/log-first.txt" });
                state.Invoke(model, new object[] { "activity", Enum.Parse(state.GetParameters()[1].ParameterType, "Rejected"), "Second error" });
                var activity = ((IEnumerable)model.GetType().GetMethod("Snapshot")!.Invoke(model, null)!).Cast<object>().Single();
                var errors = ((IEnumerable)activity.GetType().GetProperty("Failures")!.GetValue(activity)!).Cast<object>().ToArray();
                var oldId = Value(errors[1], "Id");
                var packet = Program.Create("ProjectPacketDto", Array.Empty<string>(), "prompt", "instructions", "activity", "Fixture");
                var request = Program.Create("ProjectRequestModel", browser, packet, "Fixture");
                ((IDictionary)project.GetType().GetProperty("Requests")!.GetValue(project)!).Add("activity", request);
                providers.GetType().GetMethod("RestoreSelection")!.Invoke(providers, new object[] { "other" });

                var command = Program.Create("ActivityActionRequestDto", project.GetType().GetProperty("Id")!.GetValue(project)!, "activity",
                    Enum.Parse(main.GetType().Assembly.GetType("GameStudio.App.ActivityActionEnum")!, "PostError"), oldId);

                var pane = (Control)project.GetType().GetProperty("ActivityPane")!.GetValue(project)!;
                pane.GetType().GetMethod("SetFailureExpanded")!.Invoke(pane, new object[] { "activity", oldId, true });
                Check(Value(FailureView(oldId), "IsExpanded") == "True", "Selected older fault is expanded before posting");
                Program.Pump(Post(command), 30);
                Check(Value(FailureView(oldId), "IsExpanded") == "False"
                    && Value(FailureView(Value(errors[0], "Id")), "IsExpanded") == "True",
                    "Successful correction posting collapses only the selected fault and keeps the newer fault expanded");
                pane.GetType().GetMethod("SetVertical")!.Invoke(pane, new object[] { true });
                Check(Value(FailureView(oldId), "IsExpanded") == "False", "Posted-fault collapse survives vertical reflow");
                pane.GetType().GetMethod("SetVertical")!.Invoke(pane, new object[] { false });
                Check(Value(FailureView(oldId), "IsExpanded") == "False", "Posted-fault collapse survives returning to the horizontal board");
                Check(ReferenceEquals(browser, providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers)),
                    "Post correction restores the exact retained activity browser");

                var expectedCorrection = "Game Studio activity error for Game (Fixture).\n\nFirst exact error"
                    + "\n\nCorrect the reported errors and return one complete patch in the selected format with the same routing markers."
                    + " Follow the supplied inline/download instructions. Use the sources already supplied; ask for more only if essential to correct the patch."
                    + "\n\nThe original requested patch format was not recorded for this activity. Follow the format instructions supplied with the original request;"
                    + " do not infer a new format from current settings.";

                Check(Read("document.querySelector('#editor').value") == JsonSerializer.Serialize(expectedCorrection),
                    "The chosen older error and shared correction request replace the chat draft, without a log path or another failure");
                Check(Read("window.sent") == "0" && Read("window.drops") == "0" && ((IEnumerable)model.GetType().GetMethod("Snapshot")!.Invoke(model, null)!).Cast<object>().Count() == 1,
                    "Error posting does not press Send, upload attachments or create another activity");
                Check((bool)Program.Field(main, "_handoffBusy") == false, "Text-only posting releases normal handoff admission");

                var missing = Program.Create("ActivityActionRequestDto", project.GetType().GetProperty("Id")!.GetValue(project)!, "activity",
                    Enum.Parse(main.GetType().Assembly.GetType("GameStudio.App.ActivityActionEnum")!, "PostError"), "missing");

                ExpectFailure(Post(missing));
                Check(Read("document.querySelector('#editor').value") == JsonSerializer.Serialize(expectedCorrection), "A stale failure ID cannot post a different error");
                pane.GetType().GetMethod("SetFailureExpanded")!.Invoke(pane, new object[] { "activity", oldId, true });
                var remove = core.ExecuteScriptAsync("document.querySelector('#editor').remove()");
                Program.Pump(remove);
                var refused = Post(command);
                Program.Pump(refused);
                Check(refused.IsCompletedSuccessfully && ((Popup)Program.Field(providers, "_noticePopup")).IsOpen,
                    "Undetectable inputs display the existing native click-in-input notice");
                Check(Value(FailureView(oldId), "IsExpanded") == "True", "A refused correction post leaves its fault expanded");
                Check((bool)Program.Field(main, "_handoffBusy") == false, "Undetectable inputs show the focus fallback and release posting admission");
                VerifyNotice();
                var appLog = Program.Field(main, "_log");
                Program.Pump((Task)appLog.GetType().GetProperty("ErrorCompletion")!.GetValue(appLog)!);
                var postingLogs = Directory.GetFiles(Path.Combine(folder, "logs"), "log-*.txt").Select(File.ReadAllText).ToArray();
                Check(postingLogs.Any(text => text.Contains("Category: posting-refused", StringComparison.Ordinal))
                    && postingLogs.All(text => text.Contains("PromptFocusRequiredException", StringComparison.Ordinal) == false),
                    "Expected input refusal is logged as an outcome without a native exception fault");
                Check(postingLogs.Any(text => text.Contains("maximumUiHeartbeatGapMilliseconds", StringComparison.Ordinal)
                    && text.Contains("warning-hook-installed", StringComparison.Ordinal) && text.Contains("cleanup-finished", StringComparison.Ordinal)),
                    "Posting timings cover browser dispatch, warning hook and cleanup with UI heartbeat gaps");
                Console.WriteLine("Posting refusal timing: " + postingLogs.First(text => text.Contains("warning-hook-installed", StringComparison.Ordinal)));
                Check(((Control)Program.Field(pane, "_notice")).IsVisible == false, "Expected refusal does not repeat the native warning above activity cards");
                var workspace = project.GetType().GetProperty("Workspace")!.GetValue(project)!;
                var history = project.GetType().GetProperty("History")!.GetValue(project)!;
                Program.Pump((Task)history.GetType().GetMethod("InitializeAsync")!.Invoke(history, null)!);
                var modes = main.GetType().Assembly.GetType("GameStudio.App.PromptRequestModeEnum")!;
                workspace.GetType().GetMethod("SelectMode")!.Invoke(workspace, new[] { Enum.Parse(modes, "PromptOnly") });
                var plain = (TextBox)workspace.GetType().GetProperty("ActiveInput")!.GetValue(workspace)!;
                var projectDraft = (TextBox)project.GetType().GetProperty("Prompt")!.GetValue(project)!;
                Check(ReferenceEquals(projectDraft, plain), "Project and Prompt-only use the same draft input");
                plain.Text = "Just this literal message\nwith a second line and `backticks`.";
                var expected = plain.Text;
                Program.Pump(core.ExecuteScriptAsync("document.body.insertAdjacentHTML('afterbegin','<textarea id=editor>Old partial input</textarea>')"));
                using var transfer = (IDisposable)Program.Create("ProjectTransfer", Path.Combine(folder, "handoff"), folder);
                Program.Set(main, "_transfer", transfer);
                var plainPost = main.GetType().GetMethod("PostPlainPromptAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
                Program.Pump((Task)plainPost.Invoke(main, null)!, 30);
                Check(JsonSerializer.Deserialize<string>(Read("document.querySelector('#editor').value")) == expected,
                    "Ask agent replaces old web input with exactly the selected draft, without a template wrapper");
                Check(Read("window.sent") == "0" && Read("window.drops") == "0" && ((IDictionary)Program.Field(main, "_imports")).Count == 0
                    && ((IEnumerable)model.GetType().GetMethod("Snapshot")!.Invoke(model, null)!).Cast<object>().Count() == 1,
                    "Ask agent attaches nothing, never presses Send and does not create or cancel an activity");
                Check(plain.Text == "" && projectDraft.Text == "", "Successful plain posting clears the unchanged shared input");
                Program.Pump((Task)history.GetType().GetProperty("Completion")!.GetValue(history)!);
                var storeSnaps = new ProjectSnapshotStore(new FileProjectStorage(folder));
                var draft = history.GetType().GetProperty("Draft")!.GetValue(history)!;
                draft.GetType().GetProperty("Snapshots")!.SetValue(draft, new Func<ProjectSnapshotStore>(() => storeSnaps));
                var gameBrowser = (Control)project.GetType().GetProperty("Browser")!.GetValue(project)!;
                var gameLayout = (Control)project.GetType().GetProperty("Layout")!.GetValue(project)!;
                var gameWindow = new Window { Width = 400, Height = 300, Content = gameLayout, Position = new PixelPoint(-3500, 30), ShowActivated = false };
                gameBrowser.GetType().GetMethod("SetProjectActive")!.Invoke(gameBrowser, new object[] { true });
                gameWindow.Show();

                try
                {
                    Program.Pump((Task)gameBrowser.GetType().GetProperty("WhenInitialized")!.GetValue(gameBrowser)!, 30);
                    var gameCore = ((CoreWebView2Controller)Program.Field(gameBrowser, "_controller")).CoreWebView2;
                    gameCore.NavigateToString("<!doctype html><body style='background:seagreen'><h1>Private game screenshot</h1></body>");
                    Program.Pump(Task.Delay(250));
                    var capture = (Task<byte[]>)gameBrowser.GetType().GetMethod("CaptureScreenshotAsync")!.Invoke(gameBrowser, null)!;
                    Program.Pump(capture);
                    var snap = storeSnaps.CaptureAsync(capture.Result);
                    Program.Pump(snap);
                    Program.Pump((Task)draft.GetType().GetMethod("AddSnapAsync")!.Invoke(draft, new object[] { snap.Result })!);
                    plain.Text = expected;
                    Program.Pump((Task)plainPost.Invoke(main, null)!, 30);
                    Check(Read("window.drops") == "1" && Read("window.sent") == "0"
                        && ((IDictionary)Program.Field(main, "_imports")).Count == 0,
                        "Prompt can attach its selected screenshot without Send or a new activity");
                    var image = Directory.GetFiles(Path.Combine(folder, "handoff"), "screenshot-*.png", SearchOption.AllDirectories).Single();
                    Check(File.ReadAllBytes(image).Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                        && JsonSerializer.Deserialize<string>(Read("document.querySelector('#editor').value")) == expected,
                        "The optional screenshot is a real PNG and the prompt still replaces the exact input text");
                }
                finally
                {

                    gameBrowser.GetType().GetMethod("CloseBrowser")!.Invoke(gameBrowser, null);
                    gameWindow.Content = null;
                    gameWindow.Close();
                }

                foreach (var mode in new[] { "Resource", "Plan" })
                {
                    workspace.GetType().GetMethod("SelectMode")!.Invoke(workspace, new[] { Enum.Parse(modes, mode) });
                    Check(workspace.GetType().GetProperty("SelectedMode")!.GetValue(workspace)!.ToString() == "PromptOnly",
                        "Retired modes cannot take over the active draft");
                }

                plain.Text = "Retain this on input detection failure";
                Program.Pump(core.ExecuteScriptAsync("document.querySelector('#editor').remove()"));
                Program.Pump((Task)plainPost.Invoke(main, null)!, 30);
                Check(plain.Text == "Retain this on input detection failure" && ((Popup)Program.Field(providers, "_noticePopup")).IsOpen
                    && (bool)Program.Field(main, "_handoffBusy") == false, "Plain posting preserves the draft and uses the normal focus fallback on failure");
                Console.WriteLine("PASS Guarded text-only error posting, exact agent/failure selection, no Send/new activity, stale IDs and focus fallback.");
                Console.WriteLine("PASS Plain prompt transport, exact replacement, shared request draft, prototype guards and no attachments/listener/Send side effects.");

                object FailureView(string failureId)
                    => ((IEnumerable)Program.Field(pane, "_cards")).Cast<object>()
                        .SelectMany(card => ((IEnumerable)card.GetType().GetProperty("FailureViews")!.GetValue(card)!).Cast<object>())
                        .Single(view => Value(view, "FailureId") == failureId);

                void VerifyNotice()
                {
                    var popup = (Popup)Program.Field(providers, "_noticePopup");
                    var notice = (Control)Program.Field(providers, "_postingNotice");
                    var monitor = Program.Field(providers, "_postingClicks");
                    var observing = monitor.GetType().GetProperty("IsListening")!;
                    Program.Pump(Task.Delay(250));
                    Check(popup.IsHitTestVisible == false && notice.IsHitTestVisible == false
                        && ((IPopupHostProvider)popup).PopupHost?.IsHitTestVisible == false,
                        "The posting notice and its actual native popup host are click-through");
                    Check(notice.Bounds.Height >= 96 && notice.GetVisualDescendants().OfType<TextBlock>().Any(text => text.FontSize >= 15)
                        && notice.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Click anywhere to close"),
                        "Posting guidance is taller and prominent while retaining click-to-close text");
                    Check((bool)observing.GetValue(monitor)!, "Application-wide click observation exists only while the notice is visible");
                    var observe = monitor.GetType().GetMethod("ObserveWindowClick", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    observe.Invoke(monitor, new object[] { IntPtr.Zero });
                    Program.Pump(Task.Delay(20));
                    Check(popup.IsOpen, "Unrelated or missing windows do not dismiss an application notice");
                    observe.Invoke(monitor, new object[] { Program.Field(browser, "_window") });
                    Program.Pump(Task.Delay(30));
                    Check(popup.IsOpen == false && notice.IsVisible == false && (bool)observing.GetValue(monitor)! == false,
                        "A native browser-window left click clears the notice immediately and releases the hook");
                    providers.GetType().GetMethod("ShowPostingError")!.Invoke(providers, new object[] { "Nothing has been posted. Click in the browser input first." });
                    observe.Invoke(monitor, new object[] { window.TryGetPlatformHandle()!.Handle });
                    Program.Pump(Task.Delay(30));
                    Check(popup.IsOpen == false && (bool)observing.GetValue(monitor)! == false,
                        "A click elsewhere in the native application also clears the notice without waiting for an exit animation");
                    providers.GetType().GetMethod("ShowPostingError")!.Invoke(providers, new object[] { "Nothing has been posted. Click in the browser input first." });
                    Program.Pump(Task.Delay(250));
                    notice.GetType().GetMethod("Dismiss")!.Invoke(notice, null);
                    Program.Pump(Task.Delay(250));
                    Check(popup.IsOpen == false && (bool)observing.GetValue(monitor)! == false,
                        "Timed dismissal pops the notice out and releases click observation");
                }

                string Read(string expression)
                {
                    var task = core.ExecuteScriptAsync(expression);
                    Program.Pump(task);

                    return task.Result;
                }

                Task Post(object message)
                    => (Task)main.GetType().GetMethod("HandleActivityActionAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, new[] { message })!;
            }
            finally
            {
                ((IDisposable)Program.Field(main, "_clipboard")).Dispose();
                ((IDisposable)Program.Field(main, "_applicationCover")).Dispose();
                providers.GetType().GetMethod("CloseBrowsers")!.Invoke(providers, null);
                ((IDisposable)project.GetType().GetProperty("ActivityPane")!.GetValue(project)!).Dispose();
                ((IDisposable)project.GetType().GetProperty("Inventory")!.GetValue(project)!).Dispose();
                ((IDisposable)files).Dispose();
                window.Close();
            }
        }

        private static Control Card(Control view)
            => ((StackPanel)Program.Field(view, "_items")).Children.Single(card => Equals(AutomationProperties.GetAutomationId(card), "first"));

        private static Control[] Failures(Control card)
            => card.GetVisualDescendants().OfType<Control>().Where(control => control.GetType().Name == "ActivityFailureView").ToArray();

        private static void CheckErrors(Control card, bool horizontal)
        {
            var errors = Failures(card);
            Check(errors.Length == 2 && ((StackPanel)errors[0].Parent!).Orientation == (horizontal
                ? Orientation.Horizontal
                : Orientation.Vertical), "Failure containers use the requested presentation direction");
            var numbers = errors.Select(error => (int)Program.Field(error, "_failure").GetType().GetProperty("Number")!.GetValue(Program.Field(error, "_failure"))!).ToArray();
            Check(numbers[0] == 2 && numbers[1] == 1,
                "Most recent failure comes first, at the top or furthest left");

            foreach (var error in errors)
            {
                var receivedAt = (long)Program.Field(error, "_failure").GetType().GetProperty("OccurredAt")!.GetValue(Program.Field(error, "_failure"))!;
                var expected = DateTimeOffset.FromUnixTimeMilliseconds(receivedAt).ToLocalTime().ToString("dd MMM yyyy, HH:mm:ss");
                var full = (Control)Program.Field(error, "_full");

                Check(full.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == expected
                    && AutomationProperties.GetAutomationId(text) == "ActivityFailureTimestamp")
                    && full.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "#" + numbers[Array.IndexOf(errors, error)]
                        && AutomationProperties.GetAutomationId(text) == "ActivityFailureNumber"),
                    "Fault sub-card displays its fixed received date and time without a relative age");
                Check(((string)ToolTip.GetTip((Control)Program.Field(error, "_rail"))!).Contains(expected, StringComparison.Ordinal),
                    "Collapsed fault tooltip preserves the same received date and time");
            }
        }

        private static bool IsPopping(Control view)
            => (bool)Program.Field(view, "_arrival").GetType().GetProperty("IsRunning")!.GetValue(Program.Field(view, "_arrival"))!;

        private static string Value(object target, string name)
            => target.GetType().GetProperty(name)!.GetValue(target)?.ToString()
                ?? "";

        private static void Subscribe(Control view, List<object> requests)
        {
            var info = view.GetType().GetEvent("ActionRequestedEvt")!;
            var parameter = Expression.Parameter(info.EventHandlerType!.GetMethod("Invoke")!.GetParameters()[0].ParameterType);

            var callback = (Func<object, Task>)(request =>
            {
                requests.Add(request);

                return Task.CompletedTask;
            });

            info.AddEventHandler(view, Expression.Lambda(info.EventHandlerType, Expression.Invoke(Expression.Constant(callback), Expression.Convert(parameter, typeof(object))), parameter).Compile());
        }

        private static Exception ExpectFailure(Task task)
        {
            try
            {
                Program.Pump(task, 30);
            }
            catch (Exception) when (task.IsFaulted)
            {
                return task.Exception!.GetBaseException();
            }

            throw new InvalidOperationException(
                "A stale or undetectable error post was admitted.");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
