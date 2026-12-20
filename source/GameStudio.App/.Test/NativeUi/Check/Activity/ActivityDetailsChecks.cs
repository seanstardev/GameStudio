using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class ActivityDetailsChecks
    {
        public static void Run()
        {
            var request = string.Join(" ", Enumerable.Repeat("Preserve the village, move the rocks and improve the animation.", 80)) + " FINAL REQUIREMENT.";
            var error = "Source check failed in source/engine.js block 2.\n" + string.Join("\n", Enumerable.Repeat("Exact context does not match the supplied source. Keep the complete corrected patch.", 45)) + " FINAL ERROR.";
            var model = Program.Create("DiffActivityModel");

            var agent = Program.Create("AgentDefinitionDto", "details-agent", "Fixture agent", "favicon",
                "https://details-agent.invalid/", "Private fixture", false, "", Array.Empty<string>());

            using (var icon = new RenderTargetBitmap(new PixelSize(16, 16)))
            {
                var artwork = new Border { Width = 16, Height = 16, Background = Brushes.MediumPurple };
                artwork.Measure(new Size(16, 16));
                artwork.Arrange(new Rect(0, 0, 16, 16));
                icon.Render(artwork);
                agent.GetType().Assembly.GetType("GameStudio.App.ProviderFaviconCache")!.GetMethod("Store")!
                    .Invoke(null, new object?[] { new Uri("https://details-agent.invalid/"), null, icon });
            }
            model.GetType().GetMethod("BeginForAgent")!.Invoke(model, new object[] { "details-fixture", "Fixture agent", "Game", request, agent });
            var state = model.GetType().GetMethod("SetState")!;
            state.Invoke(model, new object[] { "details-fixture", Enum.Parse(state.GetParameters()[1].ParameterType, "Rejected"), error + " · logs/log-private-fixture.txt" });
            var activity = ((IEnumerable)model.GetType().GetMethod("Snapshot")!.Invoke(model, null)!).Cast<object>().Single();
            var presentation = model.GetType().Assembly.GetType("GameStudio.App.ActivityPresentationEnum")!;

            var empty = Program.Create("ActivityFailureDto", "failure", 1, 0L, "Patch rejected: V4A response makes no change.");
            var rejected = Program.Create("ActivityFailureDto", "failure", 2, 0L, "Patch rejected: wrong source.");
            Check(empty.GetType().GetProperty("Summary")!.GetValue(empty)!.ToString()!.StartsWith("No changes supplied", StringComparison.Ordinal)
                && rejected.GetType().GetProperty("Summary")!.GetValue(rejected)!.ToString()!.Contains("No changes were made")
                && (string)rejected.GetType().GetProperty("Message")!.GetValue(rejected)! == "Patch rejected: wrong source.",
                "Empty and rejected updates have distinct summaries and retain correction evidence");
            VerifyStablePreviewLayout();
            VerifyPreviewSizes();
            VerifyCompactDialogs();

            foreach (var mode in new[] { "Board", "Vertical" })
            {
                var board = (Control)Program.Create("ActivitiesView", Enum.Parse(presentation, mode));
                var snapshot = model.GetType().GetMethod("Snapshot")!.Invoke(model, null)!;
                board.GetType().GetMethod("Present")!.Invoke(board, new[] { "project", "Game", snapshot });

                var owner = new Window
                {
                    Width = 1020, Height = 560, Position = new PixelPoint(-3000, 30),
                    ShowActivated = false, Content = board, Background = Brushes.DarkSlateBlue
                };

                owner.Show();

                try
                {
                    Program.Pump(Task.Delay(100));
                    var card = board.GetVisualDescendants().OfType<Border>().Single(item => item.GetType().Name == "ActivityCardView");
                    Check(card.GetVisualDescendants().OfType<ScrollViewer>().Any() == false, mode + " card and fault previews have no scroll viewers");
                    Check(card.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text?.Contains("logs/", StringComparison.Ordinal) == true) == false, mode + " cards expose no log paths");
                    var previews = card.GetVisualDescendants().OfType<TextBlock>().Where(item => item.GetType().Name == "ActivityMessageView").ToArray();
                    Check(previews.Length == 2 && previews.All(item => item.TextTrimming == TextTrimming.CharacterEllipsis && item.MaxLines > 0), mode + " request/fault previews use ellipsis without changing their full text");
                    Check(previews.Any(item => item.Text == request) && previews.Any(item => item.Text == error), "Complete request and failure stay available for details");
                    Check(previews.All(item => item.GetType().GetProperty("PreviewText")!.GetValue(item) is string preview && preview.EndsWith("…", StringComparison.Ordinal)), "Long request/fault layouts actually draw an ellipsis");
                    var largeLines = previews[0].MaxLines;

                    if (mode == "Board")
                    {
                        owner.Height = 290;
                        Program.Pump(Task.Delay(100));
                        Check(previews[0].MaxLines < largeLines, "Shrinking the board reduces visible preview lines");
                        Check(previews.All(item => item.TextLayout.Height <= item.Bounds.Height + 1), "Preview height respects its visible-line allowance");
                        Save(owner, "activity-preview-small.png");
                        owner.Height = 560;
                        Program.Pump(Task.Delay(100));
                        Check(previews[0].MaxLines >= largeLines, "Growing the board restores available preview lines");
                        Check(previews.All(item => item.GetType().GetProperty("PreviewText")!.GetValue(item) is string preview && preview.EndsWith("…", StringComparison.Ordinal)), "Expanded previews retain an ellipsis while text remains hidden");
                    }
                    Save(owner, "activity-preview-" + mode.ToLowerInvariant() + ".png");
                    var buttons = card.GetVisualDescendants().OfType<Button>().Where(item => AutomationProperties.GetAutomationId(item) is "ActivityDetailsBody" or "ActivityFailureDetailsBody").ToArray();
                    Check(buttons.Length == 2 && buttons.All(item => item.Content is TextBlock), mode + " activity and fault message bodies open details");
                    Check(card.GetVisualDescendants().OfType<Button>().All(item => AutomationProperties.GetAutomationId(item) is not ("ActivityInfo" or "ActivityFailureInfo")),
                        "Expanded cards have no information icons");
                    Check(buttons.All(item => item.Resources["ButtonBackgroundPointerOver"] is ISolidColorBrush colour && colour.Color.A > 0),
                        "Activity and fault bodies share a visible hover highlight");

                    if (mode == "Board")
                        Check(buttons.All(item => item.Bounds.Height > card.Bounds.Height / 2),
                            "Activity and fault body targets fill the space between their dividers");

                    foreach (var button in buttons)
                    {
                        var classes = (IPseudoClasses)button.Classes;
                        classes.Set(":pointerover", true);
                        Program.Pump(Task.Delay(40));
                        var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().First(item => item.Name == "PART_ContentPresenter");
                        Check(presenter.Background is ISolidColorBrush hover && hover.Color == ThemeChecks.Brush("#1426B7DB").Color,
                            "Message body paints the same subtle hover highlight on activity and fault cards");
                        classes.Set(":pointerover", false);
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Program.Pump(Task.Delay(100));
                        var dialog = owner.OwnedWindows.Single(window => AutomationProperties.GetAutomationId(window) == "ActivityDetailsDialog");
                        OverlayLoadingChecks.WaitReady(dialog);
                        var surface = dialog.GetVisualDescendants().OfType<Border>().Single(item => AutomationProperties.GetAutomationId(item) == "ActivityDetailsSurface");

                        if (AutomationProperties.GetAutomationId(button) == "ActivityFailureDetailsBody")
                            Check(dialog.Title == "Activity fault #1", "Fault detail headings identify the activity fault and its number");
                        Check(surface.CornerRadius.TopLeft == 18, "Details surface has rounded corners");
                        Check(dialog.ActualTransparencyLevel == WindowTransparencyLevel.Transparent, "The dimmed native backdrop retains transparency");
                        Check(dialog.Position == owner.PointToScreen(default) && Math.Abs(dialog.Width - owner.ClientSize.Width) < 2 && Math.Abs(dialog.Height - owner.ClientSize.Height) < 2, "Native dimmed modal covers the owner client area");
                        Check(dialog.GetVisualDescendants().OfType<Button>().Count(item => AutomationProperties.GetAutomationId(item) == "ActivityDetailsClose") == 1
                            && dialog.GetVisualDescendants().OfType<Button>().All(item => AutomationProperties.GetAutomationId(item) != "ActivityDetailsBack"
                                && (item.Content is not string caption || caption != "Close")),
                            "Details retain the top-right close button without a redundant Back action");
                        var faultScroll = dialog.GetVisualDescendants().OfType<ScrollViewer>().Single(view => AutomationProperties.GetAutomationId(view)?.StartsWith("ActivityFaultScroll-", StringComparison.Ordinal) == true);
                        Check(faultScroll.Extent.Height > faultScroll.Viewport.Height && faultScroll.Bounds.Height <= 221 && faultScroll.IsScrollChainingEnabled == false,
                            "Long faults have an independently bounded scrolling area");
                        var outer = faultScroll.GetVisualAncestors().OfType<ScrollViewer>().First();
                        var outerOffset = outer.Offset;
                        faultScroll.Offset = new Vector(0, faultScroll.Extent.Height);
                        Program.Pump(Task.Delay(35));
                        Check(faultScroll.Offset.Y > 0 && outer.Offset == outerOffset, "Scrolling a fault does not move the outer details view");
                        Check(dialog.GetVisualDescendants().OfType<Button>().Any(item => AutomationProperties.GetAutomationId(item)?.StartsWith("ActivityCopyFault-", StringComparison.Ordinal) == true),
                            "Every full fault has a Copy fault action below its panel");
                        var retainedFailure = ((IEnumerable)activity.GetType().GetProperty("Failures")!.GetValue(activity)!).Cast<object>().Single();

                        var report = (string)activity.GetType().Assembly.GetType("GameStudio.App.ActivityFaultReport")!.GetMethod("Create")!.Invoke(null,
                            new[] { activity, retainedFailure, (object)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() })!;

                        Check(report.Contains(error, StringComparison.Ordinal) && report.Contains(request, StringComparison.Ordinal)
                            && report.Contains("Activity ID: details-fixture", StringComparison.Ordinal)
                            && report.Contains("Fault ID: " + retainedFailure.GetType().GetProperty("Id")!.GetValue(retainedFailure), StringComparison.Ordinal)
                            && report.Contains("Details captured:", StringComparison.Ordinal)
                            && report.Contains("Fault occurred:", StringComparison.Ordinal), "Copy fault includes complete text and technical metadata even while collapsed");
                        Check(report.Contains("logs/", StringComparison.Ordinal) == false, "Copy fault excludes incidental log links");
                        var expander = dialog.GetVisualDescendants().OfType<Expander>().Single();
                        Check(expander.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Stretch
                            && Math.Abs(expander.Bounds.Width - ((Control)expander.Parent!).Bounds.Width) < 1,
                            "Technical information spans the content width");
                        var table = dialog.GetVisualDescendants().OfType<Grid>().Single(item => AutomationProperties.GetAutomationId(item) == "ActivityMetadata");
                        Check(table.ColumnDefinitions.Count == 4 && table.Children.OfType<Border>().Count() == 4
                            && table.GetVisualDescendants().OfType<TextBlock>().Where(item => item is not SelectableTextBlock)
                                .Select(item => item.Text).SequenceEqual(new[] { "Game", "Status", "Started", "Elapsed" }),
                            "Activity summary has exactly four ordered horizontal fields");
                        Check(table.GetVisualAncestors().Any(item => ReferenceEquals(item, surface)), "Summary occupies the shared caption area");
                        Check(dialog.GetVisualDescendants().OfType<TextBlock>().All(item => item.Text?.StartsWith("Details captured ", StringComparison.Ordinal) != true),
                            "Activity details omit the captured-details subtitle");
                        Check(dialog.GetVisualDescendants().OfType<Border>().Any(item => AutomationProperties.GetAutomationId(item) == "ActivityAgentIdentity"),
                            "Activity heading reuses the agent logo pill");
                        var agentPill = dialog.GetVisualDescendants().OfType<Border>().Single(item => AutomationProperties.GetAutomationId(item) == "ActivityAgentIdentity");
                        Check(agentPill.GetVisualDescendants().OfType<Image>().Any(image => image.Source != null),
                            "Activity heading uses the cached agent artwork instead of a generic fallback");
                        dialog.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item)?.StartsWith("ActivityCopyFault-", StringComparison.Ordinal) == true).BringIntoView();
                        Program.Pump(Task.Delay(35));
                        Save(dialog, "activity-fault-scroll-" + mode.ToLowerInvariant() + ".png");
                        expander.IsExpanded = true;
                        Program.Pump(Task.Delay(150));
                        var technicalBottom = expander.TranslatePoint(new Point(0, expander.Bounds.Height), outer)!.Value.Y;
                        Check(technicalBottom <= outer.Viewport.Height + 2, "Expanding technical information brings its content into view automatically");
                        var texts = dialog.GetVisualDescendants().OfType<SelectableTextBlock>().Select(item => item.Text).ToArray();
                        Check(texts.Contains(request) && texts.Contains(error), "Details retain the full request and full failure including final lines");
                        Check(table.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text == "Started") && texts.Contains("details-fixture"), "Details include timestamps, state and activity identity");
                        Check(texts.Any(item => item?.Contains("logs/", StringComparison.Ordinal) == true) == false, "Details contain no user-facing log path");
                        Save(dialog, "activity-details-" + mode.ToLowerInvariant() + "-" + AutomationProperties.GetAutomationId(button) + ".png");

                        if (AutomationProperties.GetAutomationId(button) == "ActivityDetailsBody")
                            dialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                        else
                            dialog.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "ActivityDetailsClose").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Program.Pump(Task.Delay(30));
                        Check(owner.OwnedWindows.All(window => AutomationProperties.GetAutomationId(window) != "ActivityDetailsDialog"), "Escape/close removes the modal and returns to the card");
                    }
                    var failureView = card.GetVisualDescendants().OfType<Border>().Single(item => item.GetType().Name == "ActivityFailureView");
                    failureView.GetType().GetMethod("SetExpanded")!.Invoke(failureView, new object[] { false });
                    Program.Pump(Task.Delay(30));
                    var compactBody = failureView.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "ActivityFailureCollapsedBody");
                    Check(compactBody.Bounds.Height >= 40 && compactBody.Resources["ButtonBackgroundPointerOver"] is ISolidColorBrush,
                        "Collapsed fault has a substantial independent hoverable details body");
                    if (mode == "Board")
                        Check(compactBody.Bounds.Height > failureView.Bounds.Height / 2,
                            "Collapsed fault details target extends from its icon through the lower rail");
                    var lowerPoint = compactBody.TranslatePoint(new Point(compactBody.Bounds.Width / 2, compactBody.Bounds.Height - 5), owner)!.Value;
                    var lowerHit = owner.InputHitTest(lowerPoint) as Visual;
                    Check(lowerHit != null && (ReferenceEquals(lowerHit, compactBody) || compactBody.IsVisualAncestorOf(lowerHit)),
                        "The lower collapsed fault rail participates in pointer hit testing");
                    var compactClasses = (IPseudoClasses)compactBody.Classes;
                    compactClasses.Set(":pointerover", true);
                    Program.Pump(Task.Delay(40));
                    Save(owner, "collapsed-fault-hover-" + mode.ToLowerInvariant() + ".png");
                    compactClasses.Set(":pressed", true);
                    Program.Pump(Task.Delay(30));
                    var compactPresenter = compactBody.GetVisualDescendants().OfType<ContentPresenter>().First(item => item.Name == "PART_ContentPresenter");
                    Check(compactPresenter.Background is ISolidColorBrush pressed && pressed.Color == ThemeChecks.Brush("#244B9FB8").Color,
                        "Collapsed fault body paints the shared pressed state");
                    compactClasses.Set(":pressed", false);
                    compactBody.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Pump(Task.Delay(100));
                    var compactDialog = owner.OwnedWindows.Single();
                    OverlayLoadingChecks.WaitReady(compactDialog);
                    Check(compactDialog.Title == "Activity fault #1", "Collapsed fault body opens that fault's details");
                    compactDialog.Close();
                    Program.Pump(Task.Delay(30));
                    Check((bool)failureView.GetType().GetProperty("IsExpanded")!.GetValue(failureView)! == false,
                        "Inspecting a collapsed fault does not expand it");
                    var expand = failureView.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetName(item)?.StartsWith("Expand #", StringComparison.Ordinal) == true);
                    expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(failureView.GetVisualDescendants().OfType<Button>().Any(item => AutomationProperties.GetAutomationId(item) == "ActivityFailureDetailsBody"),
                        "Expanding a fault restores its clickable message body");
                }
                finally
                {
                    foreach (var child in owner.OwnedWindows.ToArray())
                        child.Close();
                    ((IDisposable)board).Dispose();
                    owner.Close();
                }
            }
        }

        private static void VerifyCompactDialogs()
        {
            foreach (var fault in new[] { false, true })
            foreach (var width in new[] { 820, 430 })
            {
                var model = Program.Create("DiffActivityModel");
                model.GetType().GetMethod("Begin")!.Invoke(model, new object[] { "short-details", "Dola", "Virtual Village", "Manually started activity" });
                if (fault)
                {
                    var state = model.GetType().GetMethod("SetState")!;
                    state.Invoke(model, new object[] { "short-details", Enum.Parse(state.GetParameters()[1].ParameterType, "Rejected"), "Patch rejected: source/engine.js block 2. Exact context does not match current source." });
                }
                var activity = ((IEnumerable)model.GetType().GetMethod("Snapshot")!.Invoke(model, null)!).Cast<object>().Single();
                var failure = ((IEnumerable)activity.GetType().GetProperty("Failures")!.GetValue(activity)!).Cast<object>().FirstOrDefault();
                var source = new Border();
                var owner = new Window { Width = width, Height = 740, Position = new PixelPoint(-3000, 30), ShowActivated = false, Content = source };
                owner.Show();

                try
                {
                    var task = (Task)activity.GetType().Assembly.GetType("GameStudio.App.ActivityDetailsView")!.GetMethod("ShowAsync")!
                        .Invoke(null, new[] { source, activity, failure })!;

                    Program.Pump(Task.Delay(80));
                    var dialog = owner.OwnedWindows.Single();
                    OverlayLoadingChecks.WaitReady(dialog);
                    var expander = dialog.GetVisualDescendants().OfType<Expander>().Single();
                    dialog.UpdateLayout();
                    Check(Math.Abs(expander.Bounds.Width - ((Control)expander.Parent!).Bounds.Width) < 1,
                        "Short activity/fault technical header fills the dialog body at width " + width);
                    Save(dialog, "details-compact-" + fault + "-" + width + ".png");
                    expander.IsExpanded = true;
                    dialog.UpdateLayout();
                    var scroll = dialog.GetVisualDescendants().OfType<ScrollViewer>().First(item => item.Content is StackPanel);
                    scroll.ScrollToEnd();
                    dialog.UpdateLayout();
                    Save(dialog, "details-technical-" + fault + "-" + width + ".png");
                    var technical = dialog.GetVisualDescendants().OfType<Grid>().Single(item => AutomationProperties.GetAutomationId(item) == "ActivityTechnicalMetadata");
                    Check(technical.ColumnDefinitions.Count == 2 && technical.RowDefinitions.Count == (fault
                        ? 2
                        : 1), "Technical activity/fault identifiers use the same aligned grid");
                    dialog.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "ActivityDetailsClose")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Pump(task);
                }
                finally
                {
                    foreach (var child in owner.OwnedWindows.ToArray())
                        child.Close();
                    owner.Close();
                }
            }
        }

        private static void VerifyStablePreviewLayout()
        {
            var message = string.Concat(Enumerable.Repeat("Long activity message with Unicode 👩🏽‍💻 café and repeated detail. ", 100));
            var preview = (TextBlock)Program.Create("ActivityMessageView", message, Brushes.White);
            var size = new Size(204, 48);
            preview.MaxLines = 3;
            preview.Measure(size);
            preview.Arrange(new Rect(size));
            var invalidated = 0;
            var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();

            for (var index = 0; index < 100; index++)
            {
                preview.Measure(size);
                preview.Arrange(new Rect(size));
                if (preview.IsMeasureValid == false)
                    invalidated++;
            }

            clock.Stop();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            Console.WriteLine("LAYOUT-BENCHMARK passes=100 milliseconds=" + clock.Elapsed.TotalMilliseconds.ToString("F3")
                + " managedBytes=" + allocated + " invalidated=" + invalidated);
            Check(invalidated == 0, "Unchanged activity preview layout stays measure-valid instead of scheduling another layout pass");
            Check(preview.Text == message && preview.TextLayout.TextLines.Count <= preview.MaxLines,
                "Stable layout retains full message ownership and bounded preview lines");
        }

        private static void VerifyPreviewSizes()
        {
            var preview = (TextBlock)Program.Create("ActivityMessageView", "A short message.", Brushes.White);
            _ = preview.TextLayout;
            var owner = new Window { Width = 320, Height = 200, Content = preview, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            owner.Show();

            try
            {
                Program.Pump(Task.Delay(40));
                Check((string)preview.GetType().GetProperty("PreviewText")!.GetValue(preview)! == "A short message.", "Short messages show completely without an ellipsis");
                preview = (TextBlock)Program.Create("ActivityMessageView", string.Concat(Enumerable.Repeat("👩🏽‍💻 café e\u0301 LongUnbrokenMessage", 100)), Brushes.White);
                owner.Content = preview;
                Program.Pump(Task.Delay(40));
                _ = preview.TextLayout;
                var narrow = (string)preview.GetType().GetProperty("PreviewText")!.GetValue(preview)!;
                Check(narrow.EndsWith("…", StringComparison.Ordinal) && preview.TextLayout.TextLines.Count <= preview.MaxLines, "Unicode and unbroken messages truncate within their allotted lines: chars=" + narrow.Length + ", max=" + preview.MaxLines + ", actual=" + preview.TextLayout.TextLines.Count + ", end=" + narrow[^Math.Min(20, narrow.Length)..]);
                owner.Width = 640;
                Program.Pump(Task.Delay(40));
                _ = preview.TextLayout;
                var wide = (string)preview.GetType().GetProperty("PreviewText")!.GetValue(preview)!;
                Check(wide.Length > narrow.Length, "Wider layouts reveal more text without losing the ellipsis");
                preview = (TextBlock)Program.Create("ActivityMessageView", "First line.\nSecond line.", Brushes.White);
                owner.Content = preview;
                Program.Pump(Task.Delay(40));
                _ = preview.TextLayout;
                Check((string)preview.GetType().GetProperty("PreviewText")!.GetValue(preview)! == preview.Text, "Fitting multiline messages remain intact");
            }
            finally
            {
                owner.Close();
            }
        }

        private static void Save(Window window, string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
            image.Render(window);
            image.Save(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}

