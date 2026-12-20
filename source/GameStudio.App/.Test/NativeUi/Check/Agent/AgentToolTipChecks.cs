using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Diagnostics;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class AgentToolTipChecks
    {
        public static void Run()
        {
            var agent = Agent("Keep Think enabled and select the reasoning model.", "Strong visual ideas. Verify exact patch context.", 4, 5, 3, 2);
            var icon = new Border { Width = 16, Height = 16, Background = Brushes.MediumPurple, CornerRadius = new CornerRadius(5) };
            var button = new Button { Content = icon, Width = 100, Height = 40 };
            var window = new Window { Content = button, Width = 600, Height = 700, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            window.Show();
            ToolTip.SetTip(button, "Existing tooltip");
            ToolTip.SetIsOpen(button, true);
            Program.Pump(Task.Delay(100));
            var original = Tip();
            var background = original.Background?.ToString();
            var corners = original.CornerRadius;
            ToolTip.SetIsOpen(button, false);
            var profile = (Control)Program.Create("AgentToolTipView", agent, icon);
            ToolTip.SetTip(button, new ToolTip { Content = profile, MaxWidth = 400 });
            ToolTip.SetIsOpen(button, true);
            Program.Pump(Task.Delay(100));

            try
            {
                var tip = Tip();
                Require(tip.Background?.ToString() == background && tip.CornerRadius == corners,
                    "Agent profiles preserve the original tooltip background and corner radius");
                Require(tip.IsHitTestVisible == false && ((IPopupHostProvider)tip).PopupHost?.IsHitTestVisible == false,
                    "The rich tooltip and its native host remain pointer transparent");
                var origin = profile.TranslatePoint(default, tip)!.Value;
                Require(origin.X >= 0 && origin.X + profile.Bounds.Width <= tip.Bounds.Width,
                    "The native tooltip width contains the complete profile without clipping");
                Require(profile.GetVisualDescendants().OfType<Rectangle>().Single().Fill is VisualBrush brush && ReferenceEquals(brush.Visual, icon),
                    "Tooltip artwork mirrors the existing button icon without another loader or bitmap owner");
                Require(((TextBlock)Program.Field(profile, "_name")).Text == "Meta AI"
                    && ((TextBlock)Program.Field(profile, "_host")).Text == "www.meta.ai",
                    "The tooltip identifies the agent by name and website");
                Require(((Control)Program.Field(profile, "_usageCard")).IsVisible
                    && ((TextBlock)Program.Field(profile, "_usage")).Text!.Contains("Think"),
                    "Configured usage guidance has its prominent Before you start panel");
                var ratings = (Panel)Program.Field(profile, "_ratings");
                Require(ratings.Children.Count == 4 && profile.GetVisualDescendants().OfType<Border>().Count(IsSegment) == 20,
                    "Every rating category has five read-only graphical segments");
                Require(profile.GetVisualDescendants().OfType<Button>().Any() == false,
                    "Rating graphics in tooltips cannot edit user scores");
                var red = profile.GetVisualDescendants().OfType<Border>().First(border => AutomationProperties.GetAutomationId(border) == "AgentProfileRating-Intelligence-1");
                var green = profile.GetVisualDescendants().OfType<Border>().First(border => AutomationProperties.GetAutomationId(border) == "AgentProfileRating-Intelligence-5");
                Require(red.Background is LinearGradientBrush && green.Background is LinearGradientBrush,
                    "Read-only ratings use the same saturated gradient palette as settings");
                foreach (var row in ratings.Children)
                {
                    var cells = row.GetVisualDescendants().OfType<Border>().Where(IsSegment).ToArray();
                    Require(cells.All(cell => Math.Abs(cell.Bounds.Width - cells[0].Bounds.Width) < 0.001),
                        "Read-only rank segments have equal widths");
                }
                var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
                Update(agent, now.AddMinutes(90), 2, now);
                Program.Pump(Task.Delay(80));
                var sleep = (Control)Program.Field(profile, "_sleep");
                var sleepTimer = (Avalonia.Threading.DispatcherTimer)Program.Field(sleep, "_timer");
                Require(sleep.IsVisible && sleepTimer.IsEnabled && ((Control)Program.Field(profile, "_badge")).IsVisible == false,
                    "Sleeping uses the existing animated ZZ instead of a status pill");
                Require(Grid.GetColumn(sleep) == 2 && sleep.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Right
                    && sleep.VerticalAlignment == Avalonia.Layout.VerticalAlignment.Top,
                    "Sleeping ZZ is anchored in the tooltip's top-right header slot");
                Require(Status() == "Sleeping" && Availability() == "Sleeping · 1hr 30m remaining"
                    && ((TextBlock)Program.Field(profile, "_wake")).Text!.Contains("local time"),
                    "Sleeping combines a relative countdown with an explicit local return time");
                Require(((TextBlock)Program.Field(profile, "_activity")).Text == "2 activities running across open games",
                    "Activity status is separate from token availability and counts open games");
                Require(ReferenceEquals((ToolTip.GetTip(button) as ToolTip)?.Content, profile) && ToolTip.GetIsOpen(button),
                    "Status updates keep the same open tooltip instead of replacing it");
                Render("agent-tooltip-sleeping.png");
                ToolTip.SetIsOpen(button, false);
                Program.Pump(Task.Delay(50));
                Update(agent, now.AddMinutes(89), 2, now);
                Require(sleepTimer.IsEnabled == false, "Closing a tooltip stops ZZ and background updates cannot restart it");
                ToolTip.SetIsOpen(button, true);
                Program.Pump(Task.Delay(50));
                Require(sleep.IsVisible && sleepTimer.IsEnabled, "Reopening a sleeping profile resumes its existing ZZ animation");
                Update(agent, now.AddSeconds(20), 1, now);
                Require(Availability() == "Sleeping · less than a minute remaining", "Sub-minute wake times avoid an inaccurate full-minute countdown");
                Update(agent, now.AddMinutes(-1), 0, now);
                Require(Status() == "" && !((Control)Program.Field(profile, "_timing")).IsVisible && sleep.IsVisible == false && sleepTimer.IsEnabled == false
                    && !((Control)Program.Field(profile, "_badge")).IsVisible
                    && ((Control)Program.Field(profile, "_wake")).IsVisible == false
                    && ((Control)Program.Field(profile, "_activity")).IsVisible == false,
                    "Expired sleep and finished activities clear their live details");
                Render("agent-tooltip-idle.png");
                Update(agent, null, 1, now);
                Require(Status() == "Working" && ((Control)Program.Field(profile, "_badge")).IsVisible,
                    "An active request is shown without claiming service availability");
                var empty = Agent("", "", 0, 0, 0, 0);
                Update(empty, null, 0, now);
                Require(((Control)Program.Field(profile, "_usageCard")).IsVisible == false
                    && ((Control)Program.Field(profile, "_notesCard")).IsVisible == false,
                    "Empty optional fields leave no empty panels");
                Require(((Panel)Program.Field(profile, "_ratings")).Children.All(row => AutomationProperties.GetName(row)?.EndsWith("not rated", StringComparison.Ordinal) == true),
                    "Unrated bars retain their accessible meaning without visible score placeholders");
                Require(ratings.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text?.Contains("/5", StringComparison.Ordinal) != true && text.Text is not ("—" or "-"))
                    && profile.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Ratings")
                    && profile.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text is not ("Your ratings" or "empty = not rated")),
                    "Ratings has no legend, numeric score or dash placeholder");
                Require(profile.Width == 304, "The tooltip profile is slightly narrower");
                Render("agent-tooltip-unrated.png");
                var longAgent = Agent(string.Join(" ", Enumerable.Repeat("Use the intended reasoning model.", 100)), new string('n', 4000), 1, 2, 3, 4);
                Update(longAgent, now.AddDays(365), 0, now);
                Render("agent-tooltip-long.png");
                var usage = (TextBlock)Program.Field(profile, "_usage");
                var notes = (TextBlock)Program.Field(profile, "_notes");
                var usageCard = (Border)Program.Field(profile, "_usageCard");
                var notesCard = (Border)Program.Field(profile, "_notesCard");
                Require(usage.MaxLines == 3 && notes.MaxLines == 3
                    && usage.TextLayout.TextLines.Count <= 3 && notes.TextLayout.TextLines.Count <= 3
                    && usage.TextTrimming == TextTrimming.CharacterEllipsis && notes.TextTrimming == TextTrimming.CharacterEllipsis,
                    "Usage and Notes both limit rendered text to three lines with ellipses");
                Require(usageCard.Padding == notesCard.Padding && usageCard.CornerRadius == notesCard.CornerRadius
                    && usageCard.BorderThickness == notesCard.BorderThickness && notesCard.Background?.ToString() != usageCard.Background?.ToString(),
                    "Notes shares the guidance card layout with a distinct muted gray treatment");
                Require(((Control)Program.Field(profile, "_tags")).IsVisible == false,
                    "Profile tooltips omit disabled Global tags");
                Require(tip.Bounds.Height < 720 && profile.GetVisualDescendants().OfType<ScrollViewer>().Any() == false,
                    "Long metadata remains bounded without unusable tooltip scrollbars");
                profile.Width = 280;
                Render("agent-tooltip-narrow.png");
                Require(profile.Bounds.Width <= 280.01 && profile.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).All(text => text.Bounds.Width <= 280.01),
                    "The profile remains constrained at narrow widths");
            }
            finally
            {
                ToolTip.SetIsOpen(button, false);
                ToolTip.SetTip(button, null);
                window.Close();
            }

            ToolTip Tip()
                => button.GetValue(ToolTipDiagnostics.ToolTipProperty) as ToolTip
                    ?? throw new InvalidOperationException(
                        "The native tooltip did not open.");

            string Status()
                => ((TextBlock)Program.Field(profile, "_status")).Text!;

            string Availability()
                => ((TextBlock)Program.Field(profile, "_availability")).Text!;

            void Update(object data, DateTimeOffset? until, int count, DateTimeOffset now)
                => profile.GetType().GetMethod("Update")!.Invoke(profile, new object?[] { data, until, count, now });

            void Render(string name)
            {
                Program.Pump(Task.Delay(100));
                var tip = Tip();
                using var image = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(tip.Bounds.Width), (int)Math.Ceiling(tip.Bounds.Height)));
                image.Render(tip);
                image.Save(Path.Combine(AppContext.BaseDirectory, name));
            }
        }

        private static object Agent(string usage, string notes, int availability, int intelligence, int speed, int integration)
            => Program.Create("AgentDefinitionDto", "meta-ai", "Meta AI", "favicon", "https://www.meta.ai/",
                "A creative coding partner for worlds, characters and ambitious ideas.", false, "", new[] { "Coder", "Artist" },
                usage, notes, Program.Create("AgentRatingsDto", availability, intelligence, speed, integration));

        private static bool IsSegment(Border border)
            => AutomationProperties.GetAutomationId(border)?.StartsWith("AgentProfileRating-", StringComparison.Ordinal) == true;

        private static void Require(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
