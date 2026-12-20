using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Builds the activity details table and exposes the associated message and failure information.</summary>
    internal static class ActivityDetailsView
    {
        public static Button MessageButton(Control source, DiffActivityDto activity, ActivityMessageView message, ActivityFailureDto? failure = null, Func<Task>? open = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(activity);
            ArgumentNullException.ThrowIfNull(message);

            var button = CardDetailsButtonFactory.Create(message, failure == null
                ? "ActivityDetailsBody"
                : "ActivityFailureDetailsBody", failure == null
                    ? "View activity details"
                    : "View #" + failure.Number + " details");

            button.Click += async (_, _) =>
            {
                if (open != null)
                    await open();
                else
                    await ShowAsync(source, activity, failure);
            };

            return button;
        }

        public static async Task ShowAsync(Control source, DiffActivityDto activity, ActivityFailureDto? failure = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(activity);

            var owner = TopLevel.GetTopLevel(source) as Window;
            while (owner?.Owner is Window parent)
                owner = parent;

            var log = source.GetValue(PatchCodeView.LogProperty)
                ?? owner?.GetValue(PatchCodeView.LogProperty);

            var title = failure == null
                ? "Activity details"
                : "Activity fault #" + failure.Number;

            using var overlay = ReadOnlyDetailsView.Begin(source, title, "ActivityDetails");
            if (overlay == null)
                return;

            overlay.TitleIcon = failure == null
                ? StudioIcons.Change
                : StudioIcons.ActivityFault;

            await overlay.WaitForLoadingAsync();

            var files = failure == null && activity.PendingBody != null
                ? await Task.Run(() => PatchPreviewReader.Parse(activity.PendingBody))
                : await PatchPreviewReader.ReadAsync(log, activity, failure);

            if (overlay.IsClosed)
                return;
            var content = new StackPanel { Spacing = 18 };
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var finish = activity.FinishedAt
                ?? now;

            var elapsed = TimeSpan.FromMilliseconds(Math.Max(0, finish - activity.StartedAt));

            var status = activity.Phase switch
            {
                "waiting" => "Waiting for response",
                "processing" => "Checking update",
                "rejected" => "Listening — latest response rejected",
                "applying" => "Applying update",
                "succeeded" => "Applied",
                "canceled" => "Canceled",
                "failed" => "Stopped with error",
                _ => activity.Phase
            };

            var activityTable = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1.4*,1.2*,Auto") };
            AutomationProperties.SetAutomationId(activityTable, "ActivityMetadata");
            SummaryField("Game", activity.ProjectName);
            SummaryField("Status", status);
            SummaryField("Started", Time(activity.StartedAt));
            SummaryField("Elapsed", (int)elapsed.TotalMinutes + ":" + elapsed.Seconds.ToString("00"));
            overlay.CaptionContent = TableFrame(activityTable);
            var agent = activity.Agent;
            var pill = HistoryAgentLogoView.Pill(new HistoryAgentDto(activity.Provider, agent?.Id, agent?.Url, agent?.IconSource));
            AutomationProperties.SetAutomationId(pill, "ActivityAgentIdentity");
            overlay.SetTitleBadge(pill);

            if (failure != null)
                AddFailure(failure);
            Section("Request", activity.Task);
            if (failure == null)
            {
                foreach (var item in activity.Failures)
                    AddFailure(item);
                if (activity.Failures.Count == 0 && activity.ErrorText != null)
                    Section("Error", activity.ErrorText);
            }
            if (string.IsNullOrWhiteSpace(activity.Notice) == false)
                Section("Notice", activity.Notice);

            var technical = CreateTable("ActivityTechnicalMetadata");
            AddField(technical, "Activity ID", activity.DiffId);
            if (failure != null)
                AddField(technical, "Fault ID", failure.Id);

            var technicalSection = new Expander
            {
                Header = "Technical information", Content = technical,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = StudioTheme.Brush("#13243A"),
                BorderBrush = StudioTheme.Brush("#2B425B"),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(0)
            };

            foreach (var state in new[] { "", "PointerOver", "Pressed" })
            {
                technicalSection.Resources["ExpanderHeaderBackground" + state] = StudioTheme.Brush("#192D44");
                technicalSection.Resources["ExpanderHeaderBorderBrush" + state] = StudioTheme.Brush("#344C66");
                technicalSection.Resources["ExpanderHeaderForeground" + state] = Brushes.LightSteelBlue;
            }

            technicalSection.Expanded += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (overlay.IsClosed == false)
                    technicalSection.BringIntoView();
            }, DispatcherPriority.Loaded);

            content.Children.Add(technicalSection);

            var code = new PatchCodeView(files);

            overlay.FooterContent = DialogLayout.Information(overlay.Dispose);
            await overlay.PresentAsync("", content, code, code.FileIndex);

            await overlay.Completion;

            void SummaryField(string name, string value)
            {
                var column = activityTable.Children.Count;
                var cell = new StackPanel { Spacing = 7, Margin = new Thickness(12, 9) };
                cell.Children.Add(new TextBlock { Text = name, FontSize = 12, Foreground = Brushes.LightSteelBlue });
                cell.Children.Add(new SelectableTextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap });

                var frame = new Border
                {
                    Child = cell,
                    Background = StudioTheme.Brush(column % 2 == 0
                        ? "#15283E"
                        : "#122337"), BorderBrush = StudioTheme.Brush("#253A50"),
                    BorderThickness = new Thickness(0, 0, column < 3
                        ? 1
                        : 0, 0)
                };

                Grid.SetColumn(frame, column);
                activityTable.Children.Add(frame);
            }

            void Section(string heading, string message)
            {
                var section = new StackPanel { Spacing = 8 };
                section.Children.Add(new Border { MinHeight = ActionButtonStyle.RegularHeight, Child = Heading(heading) });
                section.Children.Add(new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 });
                content.Children.Add(section);
            }

            void AddFailure(ActivityFailureDto item)
            {
                var fault = new StackPanel { Spacing = 8 };
                var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
                heading.Children.Add(new TextBlock { Text = "#" + item.Number, Foreground = Brushes.LightSalmon, FontWeight = FontWeight.SemiBold });
                var date = new StudioCaptionView { Text = Time(item.OccurredAt), FontSize = 11, Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(date, 1);
                heading.Children.Add(date);
                fault.Children.Add(heading);

                var faultScroll = new ScrollViewer
                {
                    Content = new SelectableTextBlock { Text = item.Message, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 },
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    IsScrollChainingEnabled = false
                };


                faultScroll.Bind(Layoutable.MaxHeightProperty, new Binding("ClientSize.Height")
                {
                    RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = typeof(Window) },
                    Converter = new FuncValueConverter<double, double>(height => Math.Clamp(height * 0.18, 100, 220))
                });

                AutomationProperties.SetAutomationId(faultScroll, "ActivityFaultScroll-" + item.Id);
                fault.Children.Add(faultScroll);
                var section = new StackPanel { Spacing = 7 };

                section.Children.Add(new Border
                {
                    Child = fault, Padding = new Thickness(12), CornerRadius = new CornerRadius(8),
                    Background = StudioTheme.Brush("#241F2B"),
                    BorderBrush = StudioTheme.Brush("#51404C"), BorderThickness = new Thickness(1)
                });

                var copy = new ConfirmationButtonView("Copy fault", StudioIcons.Copy, 13)
                {
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Height = 30, MinHeight = 0, FontSize = 11, Padding = new Thickness(8, 4)
                };

                AutomationProperties.SetAutomationId(copy, "ActivityCopyFault-" + item.Id);
                ToolTip.SetTip(copy, "Copy the full fault, request, captured activity details and technical identifiers.");
                var copyError = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSalmon, IsVisible = false };

                copy.Click += async (_, _) =>
                {
                    copy.IsEnabled = false;
                    copyError.IsVisible = false;

                    try
                    {
                        var clipboard = TopLevel.GetTopLevel(copy)?.Clipboard
                            ?? throw new InvalidOperationException("The clipboard is unavailable.");

                        var correction = await ActivityCorrectionComposer.ComposeAsync(activity, item);
                        var report = ActivityFaultReport.CreateWithCorrection(activity, item, now, correction);

                        await clipboard.SetTextAsync(report);
                        copy.Confirm();
                    }
                    catch (Exception error)
                    {
                        copyError.Text = "Could not copy fault: " + error.Message;
                        copyError.IsVisible = true;
                    }
                    finally
                    {
                        copy.IsEnabled = true;
                    }
                };

                section.Children.Add(copy);
                section.Children.Add(copyError);
                content.Children.Add(section);
            }
        }

        private static TextBlock Heading(string title)
        {
            var heading = StudioLayout.Heading(title);
            heading.Foreground = StudioTheme.Brush("#87CEFA");
            return heading;
        }

        internal static Grid CreateTable(string identity)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("100,*"), HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(grid, identity);

            return grid;
        }

        internal static Border TableFrame(Grid table)
            => new()
            {
                Child = table, CornerRadius = new CornerRadius(8), ClipToBounds = true,
                BorderBrush = StudioTheme.Brush("#2B4058"), BorderThickness = new Thickness(1)
            };

        internal static void AddField(Grid table, string name, string value)
            => AddField(table, new TextBlock { Text = name, FontSize = 12, Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap }, value);

        internal static void AddField(Grid table, Control label, string value)
        {
            var index = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            var row = new Border
            {
                Background = StudioTheme.Brush(index % 2 == 0
                    ? "#15283E"
                    : "#122337"),
                BorderBrush = StudioTheme.Brush("#253A50"), BorderThickness = new Thickness(0, 0, 0, 1)
            };

            Grid.SetRow(row, index);
            Grid.SetColumnSpan(row, 2);
            table.Children.Add(row);

            var key = new Border
            {
                Padding = new Thickness(12, 8), BorderBrush = StudioTheme.Brush("#253A50"), BorderThickness = new Thickness(0, 0, 1, 0),
                Child = label
            };

            Grid.SetRow(key, index);
            table.Children.Add(key);
            var field = new SelectableTextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8) };
            Grid.SetRow(field, index);
            Grid.SetColumn(field, 1);
            table.Children.Add(field);
        }

        private static string Time(long milliseconds)
            => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToLocalTime().ToString("dd MMM yyyy, HH:mm:ss");
    }
}
