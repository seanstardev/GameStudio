using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class AgentOrderChecks
    {
        public static void Run()
        {
            ProviderFaviconChecks.Run();

            var folder = Path.Combine(AppContext.BaseDirectory, "order-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            var agents = new[] { Agent("alpha"), Agent("bravo"), Agent("charlie"), Agent("delta") };
            var array = Array.CreateInstance(agents[0].GetType(), agents.Length);
            for (var index = 0; index < agents.Length; index++)
                array.SetValue(agents[index], index);

            var catalog = Program.Create("AgentCatalogDto", array, new[] { "Coder", "Artist" });
            var manager = (Control)Program.Create("AgentManagerView", catalog, null!);

            var window = new Window
            {
                Content = manager, Width = 410, Height = 740,
                Position = new PixelPoint(-2700, 30), ShowActivated = false
            };

            window.Show();

            try
            {
                Program.Pump(Task.Delay(150));
                CheckHeader();
                var order = (Control)Program.Field(manager, "_order");
                var panel = (Panel)Program.Field(order, "_buttons");
                var marker = (Border)Program.Field(order, "_marker");
                var name = (TextBox)Program.Field(manager, "_name");
                var columns = (Grid)Program.Field(manager, "_detailColumns");

                var enabledToggle = (Avalonia.Controls.Primitives.ToggleButton)Program.Field(manager, "_enabled");

                void CheckSwitch(bool enabled)
                {
                    Program.Pump(Task.Delay(60));
                    var content = (Grid)enabledToggle.Content!;
                    var track = (Border)content.Children[0];
                    var caption = (TextBlock)content.Children[1];
                    var left = track.TranslatePoint(default, enabledToggle)!.Value.X;
                    var right = enabledToggle.Bounds.Width - caption.TranslatePoint(new Point(caption.Bounds.Width, 0), enabledToggle)!.Value.X;

                    var label = enabled
                        ? "Enabled"
                        : "Disabled";

                    var side = enabled
                        ? Avalonia.Layout.HorizontalAlignment.Right
                        : Avalonia.Layout.HorizontalAlignment.Left;

                    Require(enabledToggle.IsChecked == enabled && caption.Text == label && track.Child!.HorizontalAlignment == side
                        && AutomationProperties.GetName(enabledToggle) == "Agent enabled", "Switch shows the current state " + label);
                    Require(Math.Abs(left - right) <= 0.5 && left >= 12 && caption.Bounds.Width >= caption.DesiredSize.Width - 0.5,
                        $"Balanced {label} switch padding {left} and {right}");
                    Require(enabledToggle.Bounds.Width == ((Control)Program.Field(manager, "_remove")).Bounds.Width && enabledToggle.Bounds.Height == 32
                        && enabledToggle.CornerRadius == new CornerRadius(8), "Switch matches Remove agent dimensions");
                    using var sample = new RenderTargetBitmap(new PixelSize(410, 740));
                    sample.Render(manager);
                    sample.Save(Path.Combine(AppContext.BaseDirectory, "switch-" + label + ".png"));
                }

                CheckSwitch(true);
                enabledToggle.IsChecked = false;
                enabledToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckSwitch(false);
                var reason = (TextBox)Program.Field(manager, "_reason");
                Require(reason.IsEffectivelyVisible, "Disabled agents expose their reason");
                reason.Text = "Away";
                foreach (var interaction in new[] { "", "PointerOver", "Pressed" })
                    Require(!ReferenceEquals(enabledToggle.Resources["ToggleButtonBackgroundChecked" + interaction], enabledToggle.Resources["ToggleButtonBackground" + interaction]),
                        "Switch keeps distinct state fills during " + interaction);
                Require(panel.Children[0].Opacity < 0.5 && panel.Children[0].IsEnabled,
                    "Disabled agents are gray in settings but remain editable and draggable");
                enabledToggle.IsChecked = true;
                enabledToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckSwitch(true);
                Require(panel.Children[0].Opacity == 1, "Enabling an agent restores its settings preview");
                Require(((TextBlock)Program.Field(order, "_hint")).TextAlignment == TextAlignment.Center,
                    "The dynamic drag hint is centered");
                Require(manager.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text != "Configure agents and drag to arrange their buttons"),
                    "Agent settings omit the redundant configure-and-drag subtitle");
                Require(manager.GetVisualDescendants().OfType<Border>().All(border => AutomationProperties.GetAutomationId(border) != "AgentSettingsDivider"),
                    "The order controls lead straight into the agent card");
                Require(!reason.IsEffectivelyVisible && reason.Text == "Away", "Enabling hides the reason without clearing it");
                void WindowSnap(string tab, string file)
                {
                    OpenTab(tab);
                    using var shot = new RenderTargetBitmap(new PixelSize((int)manager.Bounds.Width, (int)manager.Bounds.Height));
                    shot.Render(manager);
                    shot.Save(Path.Combine(AppContext.BaseDirectory, "agents-" + file + ".png"));
                }

                void OpenTab(string field)
                {
                    ((Button)Program.Field(manager, field)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Pump(Task.Delay(60));
                }

                window.Height = 555;
                Program.Pump(Task.Delay(100));
                var details = (Border)Program.Field(manager, "_details");
                var tags = (Border)Program.Field(manager, "_tagsCard");
                Require(details.CornerRadius.BottomLeft > 0 && tags.IsVisible == false,
                    "Global tags remain hidden behind the compile-time switch");

                var identityHeader = manager.GetVisualDescendants().OfType<Border>().Single(border => AutomationProperties.GetAutomationId(border) == "AgentSettingsIdentityHeader");
                var detailScroll = manager.GetVisualDescendants().OfType<ScrollViewer>().Single(scroll => scroll.Content is Panel body && body.Children.Contains(columns));
                var detailHost = (Control)detailScroll.Parent!;
                Require(detailHost.GetType().Name == "ThinScrollView", "Agent details reuse the shared low-profile scrollbar");
                var detailRail = (Avalonia.Controls.Primitives.ScrollBar)detailHost.GetType().GetProperty("Rail")!.GetValue(detailHost)!;

                Require(detailRail.Orientation == Avalonia.Layout.Orientation.Vertical && detailRail.IsVisible
                    && detailRail.Bounds.Width == 6 && detailRail.Margin.Left == 4
                    && detailScroll.VerticalScrollBarVisibility == Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden
                    && detailScroll.HorizontalScrollBarVisibility == Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                    "Details use the shared six-DIP vertical rail with no native or horizontal scrollbar");

                Require(detailHost.GetVisualAncestors().Contains(details)
                    && detailRail.TranslatePoint(new Point(detailRail.Bounds.Width, detailRail.Bounds.Height), details)!.Value.X < details.Bounds.Width - 8
                    && detailRail.TranslatePoint(default, details)!.Value.Y
                        >= identityHeader.TranslatePoint(new Point(0, identityHeader.Bounds.Height), details)!.Value.Y,
                    "The entire slim rail sits inside the agent card below its fixed heading");

                detailRail.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.End });
                Program.Pump(Task.Delay(60));
                Require(detailScroll.Offset.Y > 0 && Math.Abs(detailScroll.Offset.Y - detailRail.Maximum) < 1,
                    "The agent details rail supports keyboard scrolling to the bottom");
                detailScroll.Offset = default;
                Program.Pump(Task.Delay(30));
                var headerPosition = identityHeader.TranslatePoint(default, manager)!.Value;
                var fieldsPosition = name.TranslatePoint(default, manager)!.Value;
                detailScroll.Offset = new Vector(0, 200);
                Program.Pump(Task.Delay(80));
                Require(detailScroll.Offset.Y > 0 && identityHeader.TranslatePoint(default, manager)!.Value == headerPosition
                    && name.TranslatePoint(default, manager)!.Value.Y < fieldsPosition.Y,
                    "Agent identity and actions stay fixed while details scroll beneath them");
                Require(Math.Abs(identityHeader.Bounds.Width - details.Bounds.Width + details.BorderThickness.Left + details.BorderThickness.Right) < 1
                    && details.CornerRadius.TopLeft == 10 && identityHeader.Padding.Left == 14,
                    "A single rounded outer card contains the full-width pinned heading and scrolling body");
                detailScroll.Offset = default;
                Program.Pump(Task.Delay(60));

                var removeAgent = (Button)Program.Field(manager, "_remove");
                Require(removeAgent.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Left,
                    "Remove agent occupies the secondary management slot");
                window.Height = 740;
                OpenTab("_integrationTab");
                OpenTab("_ratingsTab");
                var settingsFooter = manager.GetVisualDescendants().OfType<Border>().Single(border => AutomationProperties.GetAutomationId(border) == "AgentSettingsFooter");
                Require(settingsFooter.BorderThickness.Top == 0 && settingsFooter.Padding.Top == 16,
                    "The footer keeps the standard section gap above its actions without a divider");

                var detailInputs = new[] { "_name", "_url", "_description", "_reason", "_usage", "_notes" }
                    .Select(field => (TextBox)Program.Field(manager, field)).ToArray();

                Require(detailInputs.Take(3).All(input => input.AcceptsReturn == false && input.TextWrapping == TextWrapping.NoWrap)
                    && detailInputs.Skip(3).All(input => input.AcceptsReturn && input.TextWrapping == TextWrapping.Wrap && input.Height >= 64),
                    "Identity inputs stay single-line while usage, notes and reason show two editable lines");
                ((TextBox)Program.Field(manager, "_usage")).Text = "Enable Think\nSelect Model X";
                Program.Pump(Task.Delay(60));
                Require(((TextBox)Program.Field(manager, "_usage")).Text == "Enable Think\nSelect Model X",
                    "Multiline pasted guidance preserves its line breaks");
                foreach (var optionalInput in detailInputs.Skip(2))
                {
                    if (optionalInput == reason)
                    {
                        OpenTab("_generalTab");
                        enabledToggle.IsChecked = false;
                        enabledToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Program.Pump(Task.Delay(60));
                    }
                    if (optionalInput == detailInputs[4])
                    {
                        enabledToggle.IsChecked = true;
                        enabledToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        OpenTab("_integrationTab");
                    }
                    if (optionalInput == detailInputs[5])
                        OpenTab("_ratingsTab");
                    var field = (Panel)optionalInput.Parent!;
                    var hint = field.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "optional");
                    var hintRight = hint.TranslatePoint(new Point(hint.Bounds.Width, 0), field)!.Value.X;
                    Require(Math.Abs(hintRight - optionalInput.Bounds.Right) < 1,
                        "Optional hints align with their input's right edge");
                }
                Require(manager.GetVisualDescendants().OfType<TextBlock>().Where(text => text.Text == "optional").All(text => text.FontStyle == FontStyle.Italic),
                    "All optional field hints are italic");
                Require(manager.GetVisualDescendants().OfType<TextBlock>().Count(text => text.Text == "optional") == 4,
                    "The tabs retain all four optional hints");
                Require(manager.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text is not ("Fresh-chat URL" or "Icon source · favicon or HTTPS image URL")),
                    "Fresh-chat and icon-source fields are absent");
                var ratingView = (Control)Program.Field(manager, "_ratingsView");
                var ratings = Program.Field(ratingView, "_model");
                Require(ratingView.GetVisualDescendants().OfType<Button>().Count() == 24, "Each of the four rating categories has six squares including untested");
                Rate("intelligence", 3);
                Require(Rating("alpha", "Intelligence") == 3, "Clicking the third rank updates only the selected agent's session rating");

                var intelligence = ratingView.GetVisualDescendants().OfType<Button>().Where(button => AutomationProperties.GetAutomationId(button)?.StartsWith("AgentRating-intelligence-") == true)
                    .OrderBy(button => (int)button.Tag!).ToArray();

                Require(intelligence.Skip(1).All(button => Equals(button.Content, "")),
                    "Numbered rating cells have no visible number text");
                var gray = ((SolidColorBrush)intelligence[5].Background!).Color;
                Require(intelligence.Skip(1).All(button => button.CornerRadius == new CornerRadius(3)) && intelligence[0].CornerRadius == new CornerRadius(16) && ((Grid)intelligence[0].Parent!).ColumnSpacing == 0,
                    "Rating cells have softly rounded corners and Unknown is circular");
                Require(intelligence.Skip(1).Take(3).All(button => button.Background is LinearGradientBrush)
                    && intelligence.Skip(4).All(button => ((SolidColorBrush)button.Background!).Color == gray), "A rank fills its first three squares and leaves higher ranks gray");
                Rate("intelligence", 0);
                Require(Rating("alpha", "Intelligence") == 0 && intelligence.Skip(1).All(button => ((SolidColorBrush)button.Background!).Color == gray),
                    "Question mark restores the untested rating and all five gray squares");
                Require(ratingView.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text != "Unknown" && text.Text?.Contains("/5") != true),
                    "Ratings omit printed scores and Unknown labels");
                Require(gray.R == gray.G && gray.G == gray.B && intelligence.All(button => button.FontSize == 14),
                    "Unknown rating cells are neutral gray with larger characters");
                var questionGray = ((SolidColorBrush)intelligence[0].Background!).Color;
                Require(questionGray.R > gray.R && questionGray.G > gray.G && questionGray.B > gray.B,
                    "The Unknown question-mark cell uses a distinct lighter gray");
                Require(!columns.IsVisible && ratingView.IsEffectivelyVisible && Grid.GetRow(((TextBox)Program.Field(manager, "_notes")).Parent as Control
                    ?? throw new InvalidOperationException("Missing notes field")) == 1,
                    "Narrow ratings stack notes below the rating controls");
                var scaleGrid = (Grid)intelligence[0].Parent!;
                Require(scaleGrid.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Center && Grid.GetColumn(intelligence[0]) == 10 && Grid.GetColumn(intelligence[5]) == 8,
                    "Rating scales fill the card and place the circular question mark after the five ranks");
                Rate("intelligence", 5);
                Require(((LinearGradientBrush)intelligence[1].Background!).GradientStops[1].Color.R > 200
                    && ((LinearGradientBrush)intelligence[5].Background!).GradientStops[1].Color.G > 140,
                    "Rank colours run from red to green");
                Require(((TextBlock)Program.Field(manager, "_editorTitle")).Text == "Fixture alpha", "Editable card identifies its active agent in the centred heading");
                Require(manager.GetVisualDescendants().OfType<ListBox>().Any() == false, "Agent manager has only one ordering and selection surface");
                Require(panel.Children.All(button => button.GetVisualDescendants().Any(child => child.GetType().Name == "ProviderFaviconView")), "Every draggable agent preview has its provider icon");
                Require(panel.Children.All(button => button.GetVisualDescendants().All(child => child.GetType().Name != "BusyIndicatorView"
                    && (child.GetType().Name != "SleepIndicatorView" || child is Control { IsVisible: false }))), "Idle order previews have no visible activity or sleep indicators");
                var icons = ((IDictionary)Program.Field(order, "_icons")).Values.Cast<object>().ToArray();
                name.Text = "Edited alpha";
                var before = Ids();
                var idleHandle = panel.Children[1].GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "DragAgent-bravo");
                var idlePointer = new Avalonia.Input.Pointer(7, PointerType.Mouse, true);
                var idlePoint = idleHandle.TranslatePoint(new Point(10, 10), window)!.Value;
                idleHandle.RaiseEvent(new PointerPressedEventArgs(idleHandle, idlePointer, window, idlePoint, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 1));
                idleHandle.RaiseEvent(new PointerReleasedEventArgs(idleHandle, idlePointer, window, idlePoint, 1,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
                idleHandle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(name.Text == "Edited alpha" && Ids() == before && idlePointer.Captured == null,
                    "A handle click without dragging neither selects another agent nor changes order and releases capture");
                var sameButton = panel.Children[0];
                var diffView = (Control)Program.Field(manager, "_diffFormat");
                var diffChoices = diffView.GetVisualDescendants().OfType<Button>().ToArray();
                Require(diffChoices.Length == 4 && diffChoices[0].Content?.ToString() == "Default (Aider)"
                    && diffChoices[1].Content?.ToString() == "Aider" && diffChoices[2].Content?.ToString() == "V4A" && diffChoices[3].Content?.ToString() == "Aider Explicit",
                    "Diff format offers the actual inherited default and explicit V4A/Aider choices");
                Require(Program.Field(manager, "_diffFormat").GetType().GetProperty("Selected")!.GetValue(diffView)!.ToString() == "Default"
                    && AutomationProperties.GetName(diffChoices[0]) == "Default (Aider), selected",
                    "The leftmost Default choice starts selected for an agent without an override");
                var integrationCard = (Control)Program.Field(manager, "_integrationCard");
                OpenTab("_integrationTab");
                Require(integrationCard.IsEffectivelyVisible && !columns.IsVisible && !tags.IsVisible,
                    "Integration displays only its own controls");
                Require(diffChoices.All(button => Math.Abs(button.Bounds.Width - diffChoices[0].Bounds.Width) < 1),
                    "Diff format choices share equal widths in the narrow settings view");
                diffChoices[3].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(diffView.GetType().GetProperty("Selected")!.GetValue(diffView)!.ToString() == "AiderExplicit",
                    "Explicit is selected only by its own user action");
                Require(diffChoices.All(button => button.Bounds.Width >= 100 && button.Bounds.Height >= 28),
                    "Two-row format selector keeps full captions usable at narrow width");
                diffView.BringIntoView();
                Program.Pump(Task.Delay(100));
                using (var formatsImage = new RenderTargetBitmap(new PixelSize(410, 740)))
                {
                    formatsImage.Render(manager);
                    formatsImage.Save(Path.Combine(AppContext.BaseDirectory, "agent-formats-narrow.png"));
                }

                diffChoices[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                var sameDrop = sameButton.TranslatePoint(new Point(sameButton.Bounds.Width / 2 + 8, sameButton.Bounds.Height / 2), window)
                    ?? throw new InvalidOperationException(
                        "Same-position target is not attached.");

                Drag(sameButton, sameDrop, false);
                Require(Ids() == before, "Dropping in the original position preserves the order");
                Drag(panel.Children[0], new Point(-20, -20), false);
                Require(Ids() == before, "Dropping outside the reorder area leaves order unchanged");
                var first = panel.Children[0];
                var last = panel.Children[^1];

                var end = last.TranslatePoint(new Point(last.Bounds.Width - 2, last.Bounds.Height / 2), window)
                    ?? throw new InvalidOperationException("Drop target is not attached.");

                Drag(first, end, true, true);
                Require(Ids() == before && marker.IsVisible == false, "Losing pointer capture cancels the preview without changing order");
                Drag(first, end, true);
                Console.WriteLine("Observed order: " + Ids());
                Require(Ids() == "bravo,charlie,delta,alpha", "A wrapped-row drag inserts at the indicated slot");
                Require(name.Text == "Edited alpha", "Reordering commits the draft and preserves selected agent identity");
                Require(marker.IsVisible == false, "Drop removes its insertion indicator");
                Require(((IDictionary)Program.Field(order, "_icons")).Values.Cast<object>().All(icons.Contains), "Reordering reuses loaded icons rather than refetching them");
                var body = (Button)panel.Children.Single(button => Equals(button.Tag, "bravo"));
                var bodyPointer = new Avalonia.Input.Pointer(8, PointerType.Mouse, true);

                var bodyPoint = body.TranslatePoint(new Point(12, 12), window)
                    ?? throw new InvalidOperationException(
                        "Agent body is not attached.");

                var bodyPressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
                body.RaiseEvent(new PointerPressedEventArgs(body, bodyPointer, window, bodyPoint, 0, bodyPressed, KeyModifiers.None, 1));
                body.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, body, bodyPointer, window, end, 1, bodyPressed, KeyModifiers.None));
                Require(Program.Field(order, "_dragButton") == null && ((Image)Program.Field(order, "_dragImage")).IsVisible == false
                    && marker.IsVisible == false && Ids() == "bravo,charlie,delta,alpha",
                    "Dragging the button body never begins a reorder or shows drag artwork");
                bodyPointer.Capture(null);
                body.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(name.Text == "Fixture bravo", "Clicking an agent body selects its editable form");
                Require(panel.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button)?.StartsWith("EditAgent-") != true),
                    "The former edit cogs are removed from ordering previews");

                var editedAlpha = ((IEnumerable)Program.Field(manager, "_agents")).Cast<object>().Single(agent => Equals(agent.GetType().GetProperty("Id")!.GetValue(agent), "alpha"));
                Require(editedAlpha.GetType().GetProperty("DiffFormat")!.GetValue(editedAlpha)!.ToString() == "Aider",
                    "Switching the edited agent commits its isolated diff-format draft");
                Require(((IEnumerable)editedAlpha.GetType().GetProperty("Tags")!.GetValue(editedAlpha)!).Cast<string>().Any() == false
                    && (string)editedAlpha.GetType().GetProperty("UsageInstruction")!.GetValue(editedAlpha)! == "Enable Think\nSelect Model X",
                    "Switching editors preserves multiline guidance without retaining hidden tag assignments");
                Program.Pump(Task.Delay(100));
                var selectedButton = (Button)panel.Children.Single(button => Equals(button.Tag, "bravo"));
                var selectedBrush = ThemeChecks.Brush("#183E60");
                Require(((SolidColorBrush)selectedButton.Background!).Color == selectedBrush.Color, "The actively edited agent uses the main AI selected colour");
                Require(Rating("alpha", "Intelligence") == 5 && Rating("bravo", "Intelligence") == 0, "Ratings remain independent when changing the active editor");
                Require(panel.Children.All(button => button.Bounds.Width > 0 && button.IsVisible), "Agent previews remain laid out after changing the editable selection");


                var sleep = (Control)Program.Field(manager, "_sleep");
                var sleepTimer = (Avalonia.Threading.DispatcherTimer)Program.Field(sleep, "_timer");
                manager.GetType().GetMethod("SetSleepingAgents")!.Invoke(manager, new object[] { new[] { "bravo" }, true });
                Program.Pump(Task.Delay(60));
                Require(sleep.IsVisible && sleepTimer.IsEnabled, "Selected enabled sleeping agent shows the existing animated ZZ");
                var tabStrip = (Control)Program.Field(manager, "_tabs");
                var actions = (Control)sleep.Parent!;
                Require(Grid.GetColumn(actions) + 1 == Grid.GetColumn(tabStrip) && Grid.GetRow(actions) == Grid.GetRow(tabStrip)
                    && sleep.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Left
                    && sleep.VerticalAlignment == Avalonia.Layout.VerticalAlignment.Center,
                    "ZZ stays beside the switch in the identity row");
                Require(ReferenceEquals(sleep.Parent, enabledToggle.Parent)
                    && Math.Abs(sleep.Bounds.Center.Y - enabledToggle.Bounds.Center.Y) < 1,
                    "ZZ and Disable share the header's vertical centre");
                enabledToggle.IsChecked = false;
                enabledToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(sleep.IsVisible == false && sleepTimer.IsEnabled == false, "Disabling the selected agent immediately hides and stops ZZ");
                enabledToggle.IsChecked = true;
                enabledToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(sleep.IsVisible && sleepTimer.IsEnabled, "Re-enabling a sleeping agent restores ZZ");
                var sleepDraft = new[] { "bravo" };
                manager.GetType().GetMethod("SetSleepingAgents")!.Invoke(manager, new object[] { sleepDraft, true });
                sleepDraft[0] = "alpha";
                OpenTab("_ratingsTab");
                Invoke(manager, "SelectAgent", "alpha");
                Require(ratingView.IsEffectivelyVisible && !columns.IsVisible, "Changing agents retains Ratings and notes");
                Require(sleep.IsVisible == false && sleepTimer.IsEnabled == false, "Selecting an awake agent stops ZZ and sleep input is copied");
                Invoke(manager, "SelectAgent", "bravo");
                Require(sleep.IsVisible && sleepTimer.IsEnabled, "Returning to the sleeping agent restores ZZ without changing availability");
                manager.GetType().GetMethod("SetSleepingAgents")!.Invoke(manager, new object[] { new[] { "bravo" }, false });
                Require(sleep.IsVisible == false && sleepTimer.IsEnabled == false, "Occluding settings stops ZZ animation");
                manager.GetType().GetMethod("SetSleepingAgents")!.Invoke(manager, new object[] { new[] { "bravo" }, true });

                Program.Pump(Task.Delay(100));
                Require(panel.Children.All(button => button.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Bounds.Width > 0)),
                    "Wrapped ordering previews remain rendered after changing selection");
                using (var image = new RenderTargetBitmap(new PixelSize(410, 740)))
                {
                    image.Render(manager);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "agent-order.png"));
                }
                window.Width = 950;
                window.Height = 1000;
                Rate("availability", 3);
                Rate("intelligence", 5);
                Rate("speed", 4);
                Rate("integration", 2);
                Program.Pump(Task.Delay(100));
                OpenTab("_ratingsTab");
                var notes = (Control)Program.Field(manager, "_notes");
                Require(Math.Abs(((Control)notes.Parent!).Bounds.Width - ratingView.Bounds.Width) < 2,
                    "Wide ratings and notes share the page equally");
                Require(ratingView.GetVisualDescendants().OfType<Button>().Where(button => Equals(button.Tag, 0)).All(button => Math.Abs(button.Bounds.Width - button.Bounds.Height) < 1),
                    "Unknown buttons remain circular while the rank strip fills its card");
                CheckHeader();
                using (var image = new RenderTargetBitmap(new PixelSize(950, 1000)))
                {
                    image.Render(manager);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "agent-settings-wide.png"));
                }

                foreach (var width in new[] { 1492, 1840 })
                {
                    window.Width = width;
                    manager.UpdateLayout();
                    Program.Pump(Task.Delay(100));
                    CheckHeader();
                    using var wideHeader = new RenderTargetBitmap(new PixelSize(width, 1000));
                    wideHeader.Render(manager);
                    wideHeader.Save(Path.Combine(AppContext.BaseDirectory, "agent-settings-" + width + ".png"));
                }

                window.Width = 1120;
                window.Height = 722;
                Program.Pump(Task.Delay(150));
                WindowSnap("_ratingsTab", "ratings");
                Require(!detailRail.IsVisible && Math.Abs(ratingView.TranslatePoint(default, manager)!.Value.Y
                    - ((Control)notes.Parent!).TranslatePoint(default, manager)!.Value.Y) < 1,
                    "Wide ratings fit without scrolling and align with Notes");
                WindowSnap("_integrationTab", "integration");
                WindowSnap("_generalTab", "resources-off");
                var resourceSwitch = (Avalonia.Controls.Primitives.ToggleButton)Program.Field(manager, "_resourceRole");
                resourceSwitch.IsChecked = true;
                WindowSnap("_generalTab", "general");
                manager.UpdateLayout();
                Program.Pump(Task.Delay(100));

                enabledToggle.IsChecked = false;
                enabledToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var filter = (CheckBox)Program.Field(order, "_showDisabled");
                filter.IsChecked = true;
                WindowSnap("_generalTab", "disabled");
                filter.IsChecked = false;
                Program.Pump(Task.Delay(100));
                using (var image = new RenderTargetBitmap(new PixelSize(950, 1000)))
                {
                    image.Render(manager);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "agent-settings-enable.png"));
                }
                enabledToggle.IsChecked = true;
                enabledToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                OpenTab("_integrationTab");
                Invoke(manager, "SelectAgent", "alpha");
                Require(integrationCard.IsEffectivelyVisible, "Changing agents retains Integration");
                OpenTab("_generalTab");
                var addButton = manager.GetVisualDescendants().OfType<Button>().Single(control => AutomationProperties.GetAutomationId(control) == "AgentSettingsAdd");
                addButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(80));
                var entry = manager.GetVisualDescendants().OfType<StackPanel>().Single(control => AutomationProperties.GetAutomationId(control) == "AgentSettingsNew");
                var fields = entry.GetVisualDescendants().OfType<TextBox>().ToArray();
                Require(fields.Length == 2 && !details.IsEffectivelyVisible, "Add agent only collects name and website");
                fields[0].Text = "Example";
                fields[1].Text = "https://example.invalid/";
                var confirm = entry.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "AgentSettingsConfirmAdd");
                WindowSnap("_generalTab", "add");
                confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(name.Text == "Example" && columns.IsEffectivelyVisible, "New agent opens in General in the draft");
                var store = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));
                var settings = Program.Create("AppSettings", Path.Combine(folder, "Workspace"));
                store.GetType().GetMethod("Save")!.Invoke(store, new[] { catalog });
                Require(File.ReadAllText(Path.Combine(folder, "Workspace", "agents.xml")).Contains("<tags", StringComparison.Ordinal) == false,
                    "Saving the agent catalog omits global and per-agent tags");
                var catalogPath = Path.Combine(folder, "Workspace", "agents.xml");
                var legacy = XDocument.Load(catalogPath);
                legacy.Root!.Add(new XElement("tags", new XElement("tag", "Legacy")));
                legacy.Root.Element("agents")!.Element("agent")!.Add(new XElement("tags", new XElement("tag", "Legacy")));
                legacy.Root.Add(new XElement("futureMetadata", "preserved"));
                legacy.Save(catalogPath);
                var loaded = store.GetType().GetMethod("LoadOrCreate")!.Invoke(store, null)!;
                Require(((IEnumerable)loaded.GetType().GetProperty("Tags")!.GetValue(loaded)!).Cast<object>().Any() == false,
                    "Legacy tag configuration is ignored while the feature is disabled");
                store.GetType().GetMethod("Save")!.Invoke(store, new[] { loaded });
                var rewritten = XDocument.Load(catalogPath);
                Require(rewritten.Descendants("tags").Any() == false && rewritten.Root!.Element("futureMetadata")?.Value == "preserved",
                    "Saving removes legacy tags while preserving unrelated XML metadata");
                settings.GetType().GetMethod("SaveAgentAvailability")!.Invoke(settings, new object[] { "alpha", DateTimeOffset.UtcNow.AddHours(1) });
                var providers = (Control)Program.Create("AiBrowserTabsView", new Border(), store, settings);
                var providerOwner = new Window { Content = providers, Width = 1100, Height = 900, ShowActivated = false, Position = new PixelPoint(-3000, 30) };
                providerOwner.Show();

                try
                {
                    providers.GetType().GetMethod("SetConfigurationBusy")!.Invoke(providers, new object[] { true });
                    var cog = (Button)Program.Field(providers, "_settings");
                    Require(cog.IsEnabled, "Settings cog remains enabled during active work");
                    cog.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var activeManager = Program.Field(providers, "_manager");
                    Require(activeManager != null, "Active listeners do not prevent opening settings");
                    var selectedSleep = (Control)Program.Field(activeManager!, "_sleep");
                    Require(selectedSleep.IsVisible, "Opening settings receives persisted current sleep state");
                    var wakeTimes = (System.Collections.Generic.IDictionary<string, DateTimeOffset>)Program.Field(providers, "_wakeTimes");
                    wakeTimes["alpha"] = DateTimeOffset.UtcNow.AddSeconds(-1);
                    Invoke(providers, "UpdateAgentStatus");
                    Require(selectedSleep.IsVisible == false, "The existing wake-status update clears expired settings ZZ");
                    wakeTimes["alpha"] = DateTimeOffset.UtcNow.AddHours(1);
                    Invoke(providers, "UpdateAgentStatus");
                    providers.GetType().GetMethod("SetOccluded")!.Invoke(providers, new object[] { true });
                    Require(selectedSleep.IsVisible == false, "Browser-owner occlusion hides settings ZZ");
                    providers.GetType().GetMethod("SetOccluded")!.Invoke(providers, new object[] { false });
                    Require(selectedSleep.IsVisible, "Browser-owner reveal restores settings ZZ");
                    var sessionRatings = Program.Field(activeManager!, "_ratings");
                    Require(ReferenceEquals(sessionRatings, Program.Field(Program.Field(activeManager!, "_ratingsView"), "_model")), "Manager owns its isolated rating draft");
                    var sessionBoxes = (IDictionary)Program.Field(Program.Field(activeManager!, "_ratingsView"), "_boxes");
                    var speedKey = sessionBoxes.Keys.Cast<object>().Single(key => key.ToString() == "Speed");
                    var speed = ((Button[])sessionBoxes[speedKey]!)[4];
                    speed.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var preference = (Avalonia.Controls.Primitives.ToggleButton)Program.Field(activeManager!, "_resourceRole");
                    Require(preference.IsChecked == false, "Existing agents default to unrestricted project requests");
                    preference.IsChecked = true;

                    Require(((Control)activeManager!).GetVisualDescendants().Any(control =>
                        AutomationProperties.GetAutomationId(control) == "AgentResourceMarker-alpha" && control.IsVisible),
                        "The settings marker updates while drafting the preference");

                    var browsers = (IDictionary)Program.Field(providers, "_browsers");
                    var browser = browsers["alpha"];
                    Invoke(activeManager!, "Reorder", "alpha", 4);
                    Invoke(activeManager!, "Save");
                    Program.Pump((Task)providers.GetType().GetMethod("WaitForSettingsAsync")!.Invoke(providers, null)!);
                    Require(ReferenceEquals(browsers["alpha"], browser), "Order and resource preferences retain the original browser instance");
                    var marked = (Button)((IDictionary)Program.Field(providers, "_buttons"))["alpha"]!;

                    Require(((StackPanel)marked.Content!).Children.Any(control =>
                        AutomationProperties.GetAutomationId(control) == "AgentResourceMarker-alpha" && control.IsVisible),
                        "Saving updates the existing agent button marker");
                    var restored = store.GetType().GetMethod("LoadOrCreate")!.Invoke(store, null)!;
                    var rows = (IEnumerable)restored.GetType().GetProperty("Agents")!.GetValue(restored)!;
                    var preferred = rows.Cast<object>().Single(item => (bool)item.GetType().GetProperty("PreferForResources")!.GetValue(item)!);
                    Require(Equals(preferred.GetType().GetProperty("Id")!.GetValue(preferred), "alpha"), "Only the chosen resource preference survives XML reload");
                    Require(string.Join(",", rows.Cast<object>().Select(item => item.GetType().GetProperty("Id")!.GetValue(item))) == "bravo,charlie,delta,alpha", "Saved order survives a catalog reload");
                    cog.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    activeManager = Program.Field(providers, "_manager");
                    sessionRatings = Program.Field(activeManager!, "_ratings");
                    var getSessionRating = sessionRatings.GetType().GetMethod("Get")!;
                    var speedCategory = Enum.Parse(getSessionRating.GetParameters()[1].ParameterType, "Speed");
                    Require((int)getSessionRating.Invoke(sessionRatings, new object[] { "alpha", speedCategory })! == 4, "Ratings survive closing and reopening the manager during this app session");
                    Require(File.ReadAllText(Path.Combine(folder, "Workspace", "agents.xml")).Contains("<speed>4</speed>", StringComparison.Ordinal),
                        "Ratings are written to agents.xml and restored by a new manager");
                    var draftBoxes = (IDictionary)Program.Field(Program.Field(activeManager!, "_ratingsView"), "_boxes");
                    var draftKey = draftBoxes.Keys.Cast<object>().Single(key => key.ToString() == "Speed");
                    ((Button[])draftBoxes[draftKey]!)[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    ((TextBox)Program.Field(activeManager!, "_notes")).Text = "Unsaved note";

                    var closeManager = ((Control)activeManager!).GetVisualDescendants().OfType<Button>()
                        .Single(button => AutomationProperties.GetAutomationId(button) == "AgentSettingsClose");

                    closeManager.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(Program.Field(providers, "_manager") == null, "Header X closes the agent manager through the Cancel path");
                    cog.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    activeManager = Program.Field(providers, "_manager");
                    var resetDraft = Program.Field(activeManager!, "_ratings");
                    Require((int)getSessionRating.Invoke(resetDraft, new object[] { "alpha", speedCategory })! == 4
                        && ((TextBox)Program.Field(activeManager!, "_notes")).Text == "",
                        "Header X discards notes and ratings instead of leaking them into the next editor");
                    ((TextBox)Program.Field(activeManager!, "_url")).Text = "https://changed.invalid/";
                    Invoke(activeManager!, "Save");
                    Program.Pump((Task)providers.GetType().GetMethod("WaitForSettingsAsync")!.Invoke(providers, null)!);
                    Require(Program.Field(providers, "_manager") != null, "Connection edits cannot disrupt an active task");
                    Require(((TextBlock)Program.Field(activeManager!, "_error")).Text!.Contains("notes and ratings can be saved"), "Blocked connection edit explains the safe alternative");
                    var previousSave = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    Program.Set(providers, "_saveTask", previousSave.Task);
                    Invoke(activeManager!, "Save");
                    Require(ReferenceEquals(Program.Field(providers, "_saveTask"), previousSave.Task), "Rejected settings save retains the original in-flight task");
                    previousSave.SetResult(true);
                    Invoke(providers, "CloseManager");
                    providers.GetType().GetMethod("SetConfigurationBusy")!.Invoke(providers, new object[] { false });
                    cog.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    activeManager = Program.Field(providers, "_manager");
                    var hide = (Avalonia.Controls.Primitives.ToggleButton)Program.Field(activeManager!, "_enabled");
                    var hiddenId = ((System.Collections.IEnumerable)Program.Field(activeManager!, "_agents")).Cast<object>().First().GetType().GetProperty("Id")!.GetValue(((System.Collections.IEnumerable)Program.Field(activeManager!, "_agents")).Cast<object>().First())!;
                    hide.IsChecked = false;
                    hide.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Invoke(activeManager!, "Save");
                    Program.Pump((Task)providers.GetType().GetMethod("WaitForSettingsAsync")!.Invoke(providers, null)!);
                    var mainButtons = (IDictionary)Program.Field(providers, "_buttons");
                    Require(mainButtons.Contains(hiddenId) == false, "Saving Disable hides that agent from the main browser buttons");
                    providers.GetType().GetMethod("SetHandoffBusy")!.Invoke(providers, new object[] { true });
                    cog.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(cog.IsEnabled && (bool)Program.Field(providers, "_managerAfterHandoff"), "Cog queues opening during an attachment transfer");
                    providers.GetType().GetMethod("SetHandoffBusy")!.Invoke(providers, new object[] { false });
                    Require(Program.Field(providers, "_manager") != null, "Queued settings open when the transfer finishes");
                }
                finally
                {
                    providers.GetType().GetMethod("CloseBrowsers")!.Invoke(providers, null);
                    providerOwner.Close();
                }

                var freshRatings = Program.Create("AgentRatingsModel");
                var category = Enum.Parse(freshRatings.GetType().GetMethod("Get")!.GetParameters()[1].ParameterType, "Intelligence");
                Require((int)freshRatings.GetType().GetMethod("Get")!.Invoke(freshRatings, new object[] { "alpha", category })! == 0,
                    "A new app-session ratings model starts untested");

                void CheckHeader()
                {
                    var title = manager.GetVisualDescendants().OfType<Control>().Single(control => AutomationProperties.GetAutomationId(control) == "AgentSettingsTitle");
                    var close = manager.GetVisualDescendants().OfType<Button>().Single(control => AutomationProperties.GetAutomationId(control) == "AgentSettingsClose");
                    var add = manager.GetVisualDescendants().OfType<Button>().Single(control => AutomationProperties.GetAutomationId(control) == "AgentSettingsAdd");
                    var save = manager.GetVisualDescendants().OfType<Button>().Single(control => AutomationProperties.GetAutomationId(control) == "AgentSettingsSave");
                    var divider = manager.GetVisualDescendants().OfType<Border>().Single(control => AutomationProperties.GetAutomationId(control) == "AgentSettingsTitleDivider");
                    var titlePoint = title.TranslatePoint(default, manager)!.Value;
                    var closePoint = close.TranslatePoint(default, manager)!.Value;
                    var addPoint = add.TranslatePoint(default, manager)!.Value;
                    var savePoint = save.TranslatePoint(default, manager)!.Value;
                    var orderPoint = ((Control)Program.Field(manager, "_order")).TranslatePoint(default, manager)!.Value;
                    var identity = (Control)Program.Field(manager, "_identity");
                    var identityRow = (Control)Program.Field(manager, "_identityRow");
                    var identityDivider = manager.GetVisualDescendants().OfType<Border>().Single(control => AutomationProperties.GetAutomationId(control) == "AgentSettingsIdentityDivider");
                    Require(identityDivider.Bounds.Height == 1 && Math.Abs(identityDivider.TranslatePoint(new Point(0, 1), identityRow)!.Value.Y
                        - identityRow.Bounds.Height) < 0.5 && identityDivider.Bounds.Width == identityRow.Bounds.Width,
                        "One divider runs behind the bottom edge of the tabs");
                    var identityText = (TextBlock)Program.Field(manager, "_editorTitle");
                    var identityIcon = (Control)Program.Field(manager, "_editorIcon");
                    var tabs = (Control)Program.Field(manager, "_tabs");
                    Require(identity.TranslatePoint(default, identityRow)!.Value.X < 1
                        && Math.Abs(tabs.TranslatePoint(new Point(tabs.Bounds.Width, 0), identityRow)!.Value.X - identityRow.Bounds.Width) < 1,
                        "Agent identity and tabs align to opposite edges");
                    Require(Math.Abs(identityText.TranslatePoint(default, identity)!.Value.X
                        - identityIcon.TranslatePoint(new Point(identityIcon.Bounds.Width, 0), identity)!.Value.X - 9) < 1,
                        "The agent icon retains its nine-DIP gap beside the centred name");

                    var titleText = title.GetVisualDescendants().OfType<TextBlock>().Single();
                    Require(titleText.Text == "Agent settings" && Math.Abs(titlePoint.X - 18) < 1
                        && Math.Abs(closePoint.X + close.Bounds.Width - manager.Bounds.Width + 18) < 1,
                        "Agent settings title and close button align to the overlay edges");
                    var enabledControl = (Control)Program.Field(manager, "_enabled");
                    var switchCentre = enabledControl.TranslatePoint(new Point(0, enabledControl.Bounds.Height / 2), tabs)!.Value.Y;
                    Require(Math.Abs(tabs.Bounds.Height - 44) < 1 && Math.Abs(switchCentre - tabs.Bounds.Height / 2) < 1,
                        "The enabled switch centres against the taller settings tabs");
                    var order = (Control)Program.Field(manager, "_order");
                    var options = (Grid)Program.Field(order, "_options");
                    var addInOptions = add.TranslatePoint(default, options)!.Value;
                    Require(addInOptions.X + add.Bounds.Width >= options.Bounds.Width - 0.5
                        && ReferenceEquals(add.Parent, options) && closePoint.Y < addPoint.Y,
                        "Add agent sits at the far right of the options row below the ordering list");
                    Require(close.Bounds.Width == 30 && close.Bounds.Height == 30 && close.CornerRadius == new CornerRadius(15)
                        && close.GetVisualDescendants().OfType<Viewbox>().Any(),
                        "Header close uses the shared round vector X button");
                    Require(Math.Abs(savePoint.X + save.Bounds.Width - manager.Bounds.Width + 18) < 1
                        && Math.Abs(savePoint.Y + save.Bounds.Height - manager.Bounds.Height + 18) < 1
                        && manager.GetVisualDescendants().OfType<Button>().Count(control => AutomationProperties.GetAutomationId(control) == "AgentSettingsCancel") == 1,
                        "Save & close remains at the bottom-right beside a single Cancel action");
                    Require(divider.Bounds.Height == 1 && divider.TranslatePoint(default, manager)!.Value.Y > titlePoint.Y + title.Bounds.Height
                        && divider.TranslatePoint(default, manager)!.Value.Y < orderPoint.Y,
                        "A divider separates the left-aligned header from the draggable agent buttons");
                }

                int Rating(string id, string categoryName)
                {
                    var get = ratings.GetType().GetMethod("Get")!;
                    var categoryValue = Enum.Parse(get.GetParameters()[1].ParameterType, categoryName);

                    return (int)get.Invoke(ratings, new object[] { id, categoryValue })!;
                }

                void Rate(string categoryName, int rank)
                {
                    var button = ratingView.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "AgentRating-" + categoryName + "-" + rank);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Pump(Task.Delay(30));
                }

                string Ids()
                    => string.Join(",", ((IEnumerable)Program.Field(manager, "_agents")).Cast<object>().Select(item => item.GetType().GetProperty("Id")!.GetValue(item)));

                void Drag(Control button, Point end, bool expectedMarker, bool loseCapture = false)
                {
                    var pointer = new Avalonia.Input.Pointer(1, PointerType.Mouse, true);

                    var handle = button.GetVisualDescendants().OfType<Button>().Single(control => AutomationProperties.GetAutomationId(control)?.StartsWith("DragAgent-") == true);
                    var grabOffset = handle.TranslatePoint(new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2), button)!.Value;

                    var start = handle.TranslatePoint(new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2), window)
                        ?? throw new InvalidOperationException(
                            "Drag handle is not attached.");

                    var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
                    handle.RaiseEvent(new PointerPressedEventArgs(handle, pointer, window, start, 0, pressed, KeyModifiers.None, 1));
                    handle.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, handle, pointer, window, end, 1, pressed, KeyModifiers.None));
                    Require(ReferenceEquals(pointer.Captured, handle), "Only the handle captures the reorder pointer");
                    Console.WriteLine("Drop slot: " + Program.Field(order, "_target") + "; " + ((TextBlock)Program.Field(order, "_hint")).Text);
                    Require(marker.IsVisible == expectedMarker, "Insertion feedback matches the drop area's validity");
                    if ((bool)Program.Field(order, "_samePosition"))
                        Require(((TextBlock)Program.Field(order, "_hint")).Text == "Keep current position",
                            "A no-op drop hint never refers to the dragged button as its own neighbour");
                    var ghost = (Image)Program.Field(order, "_dragImage");
                    Require(button.Opacity == 0 && ghost.IsVisible && ghost.Source != null,
                        "The lifted button leaves a blank slot and its complete graphic follows the pointer");
                    Require(ReferenceEquals(Program.Field(order, "_popTarget"), ghost)
                        && ghost.RenderTransform is ScaleTransform lift && lift.ScaleX < 1,
                        "Lifting begins a pop-out animation on the moving graphic");
                    var localEnd = window.TranslatePoint(end, panel)!.Value;
                    Require(Math.Abs(Canvas.GetLeft(ghost) + grabOffset.X - localEnd.X) < 1
                        && Math.Abs(Canvas.GetTop(ghost) + grabOffset.Y - localEnd.Y) < 1,
                        "The dragged graphic preserves its pointer grab offset");
                    if (expectedMarker)
                    {
                        Program.Pump(Task.Delay(40));
                        using var preview = new RenderTargetBitmap(new PixelSize(410, 740));
                        preview.Render(manager);
                        preview.Save(Path.Combine(AppContext.BaseDirectory, "agent-order-drag.png"));
                    }
                    if (loseCapture)
                        pointer.Capture(null);
                    else
                        handle.RaiseEvent(new PointerReleasedEventArgs(handle, pointer, window, end, 2,
                            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
                    if (loseCapture == false)
                        Require(Program.Field(order, "_popTarget") is Button,
                            "Dropping begins a pop-in animation on the placed button");
                    var popDeadline = Stopwatch.StartNew();
                    while (Program.Field(order, "_popTarget") != null && popDeadline.ElapsedMilliseconds < 3000)
                        Program.Pump(Task.Delay(25));
                    Require(Program.Field(order, "_popTarget") == null, "Drop animation settles and releases its target");
                    Require(ghost.IsVisible == false && ghost.Source == null && Program.Field(order, "_dragBitmap") == null
                        && button.Opacity == 1, "Drop or cancellation restores the source and releases the drag graphic");
                }
            }
            finally
            {
                var stoppedSleep = (Control)Program.Field(manager, "_sleep");
                window.Close();
                Require(((Avalonia.Threading.DispatcherTimer)Program.Field(stoppedSleep, "_timer")).IsEnabled == false,
                    "Closing settings releases the sleep animation timer");
            }
        }

        private static object Agent(string id)
            => Program.Create("AgentDefinitionDto", id, "Fixture " + id, "favicon", "https://example.invalid/", "", false, "", Array.Empty<string>());

        private static void Invoke(object target, string name, params object[] args)
            => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);

        private static void Require(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
