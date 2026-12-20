using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;

namespace GameStudio.App
{
    internal static class StudioMenuView
    {
        private static readonly IBrush IconColour = Brush.Parse("#BFC4CB");

        public static void AddStyle(Styles styles)
        {
            ArgumentNullException.ThrowIfNull(styles);
            styles.Add(new Style(selector => selector.OfType<FlyoutPresenter>().Class("studioMenu"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, new DynamicResourceExtension("ToolTipBackground")),
                    new Setter(TemplatedControl.BorderBrushProperty, new DynamicResourceExtension("ToolTipBorderBrush")),
                    new Setter(TemplatedControl.ForegroundProperty, new DynamicResourceExtension("ToolTipForeground"))
                }
            });
        }

        public static Button WorkspaceCommand()
            => Command("Change workspace\u2026", StudioIcons.Folder, "StudioMenuWorkspace");

        public static Button Create(Button workspace, Func<Task> choose, ThemePickerView theme, Button cycle, Func<bool> promptVisible,
            Func<string?> workspaceRoot, Func<ProjectSessionView?> activeProject, Func<AgentDefinitionDto?> activeAgent,
            Func<Task> restoreDemos, Func<int> recoveryCount, Func<Task> recover)
        {
            ArgumentNullException.ThrowIfNull(workspace);
            ArgumentNullException.ThrowIfNull(choose);
            ArgumentNullException.ThrowIfNull(theme);
            ArgumentNullException.ThrowIfNull(cycle);
            ArgumentNullException.ThrowIfNull(promptVisible);
            ArgumentNullException.ThrowIfNull(workspaceRoot);
            ArgumentNullException.ThrowIfNull(activeProject);
            ArgumentNullException.ThrowIfNull(activeAgent);
            ArgumentNullException.ThrowIfNull(recoveryCount);
            ArgumentNullException.ThrowIfNull(recover);

            var logo = StudioBranding.CreateLogo(32);
            AutomationProperties.SetAutomationId(logo, "WorkspaceBrandLogo");
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            brand.Children.Add(logo);
            brand.Children.Add(new StudioCaptionView
            {
                Text = "Game Studio", FontSize = 15, FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            brand.Children.Add(StudioIcons.Create(StudioIcons.Chevron, StudioTheme.Brush("#B7C8DF"), 14));
            var content = new StackPanel { Spacing = 3, Width = 252 };
            var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Content = content };

            flyout.FlyoutPresenterClasses.Add("studioMenu");
            var hover = Brush.Parse("#18FFFFFF");
            var pressed = Brush.Parse("#26FFFFFF");
            foreach (var key in new[] { "ButtonBackground", "ComboBoxBackground", "ComboBoxItemBackground" })
            {
                content.Resources[key + "PointerOver"] = hover;
                content.Resources[key + "Pressed"] = pressed;
            }
            content.Resources["ComboBoxItemBackgroundSelected"] = pressed;
            content.Resources["ComboBoxItemBackgroundSelectedPointerOver"] = pressed;

            var open = new Button
            {
                Content = brand, Flyout = flyout, Padding = new Thickness(0, 0, 8, 0),
                BorderThickness = default, Background = Brushes.Transparent
            };

            AutomationProperties.SetAutomationId(open, "StudioMenu");
            AutomationProperties.SetName(open, "Game Studio menu");
            ToolTip.SetShowOnDisabled(workspace, true);

            workspace.Click += async (_, _) =>
            {
                flyout.Hide();
                await choose();
            };

            var explorer = Command("Studio Explorer", null, "StudioMenuExplorer");

            flyout.Opened += (_, _) =>
            {
                explorer.IsEnabled = workspaceRoot() != null;
                cycle.IsEnabled = promptVisible();
            };

            explorer.Click += async (_, _) =>
            {
                flyout.Hide();
                if (workspaceRoot() is string root)
                    await StudioExplorerView.ShowAsync(open, root, activeProject(), activeAgent());
            };

            var recovery = Command("Game recovery", StudioIcons.GameRecovery, "StudioMenuRecovery");

            flyout.Opened += (_, _) =>
            {
                var count = recoveryCount();
                recovery.IsEnabled = count > 0;

                recovery.Content = StudioIcons.LabelWithColour(count > 0
                    ? $"Game recovery ({count})"
                    : "Game recovery", StudioIcons.GameRecovery, 18, 10, IconColour);
            };

            recovery.Click += async (_, _) =>
            {
                flyout.Hide();
                await recover();
            };

            var restore = Command("Restore missing demos", StudioIcons.RestoreDemos, "StudioMenuRestoreDemos");
            restore.IsVisible = false;
            var checking = 0;

            flyout.Opened += async (_, _) =>
            {
                var request = ++checking;
                restore.IsVisible = false;
                if (StudioRuntime.IsAuthoring || workspaceRoot() is not string root)
                    return;

                try
                {
                    var missing = await Task.Run(StudioRuntime.Create(root).HasMissingDemos);
                    if (request == checking && workspaceRoot() == root)
                        restore.IsVisible = missing;
                }
                catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
                {
                    await new AppLog(System.IO.Path.Combine(root, "Workspace")).RecordErrorAsync("demo-check", error);
                }
            };

            restore.Click += async (_, _) =>
            {
                flyout.Hide();
                restore.IsEnabled = false;

                try
                {
                    await restoreDemos();
                }
                finally
                {
                    restore.IsEnabled = true;
                }
            };

            content.Children.Add(explorer);
            content.Children.Add(recovery);
            content.Children.Add(restore);
            content.Children.Add(workspace);
            var divider = DialogLayout.Divider();
            divider.Background = Brush.Parse("#36FFFFFF");
            divider.Margin = new Thickness(4, 6);
            content.Children.Add(divider);
            theme.Focusable = true;
            AddChoice("Theme", theme);
            AddChoice("Prompt layout", cycle);

            return open;

            void AddChoice(string title, TemplatedControl choice)
            {
                var row = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10,
                    Margin = new Thickness(10, 2, 6, 2)
                };

                row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
                choice.Background = Brush.Parse("#26000000");
                choice.BorderBrush = Brush.Parse("#36FFFFFF");
                choice.Foreground = Brushes.White;
                Grid.SetColumn(choice, 1);
                row.Children.Add(choice);
                content.Children.Add(row);
            }
        }

        private static Button Command(string title, string? icon, string id)
        {
            var button = new Button
            {
                Content = icon == null
                    ? new StudioIconCaptionView
                    {
                        Spacing = 10,
                        Children = { StudioBranding.ExplorerMenuLogo(), new StudioCaptionView { Text = title, VerticalAlignment = VerticalAlignment.Center } }
                    }
                    : StudioIcons.LabelWithColour(title, icon, 18, 10, IconColour),
                Foreground = Brushes.White,
                Height = 36, Padding = new Thickness(10, 0),
                Background = Brushes.Transparent, BorderThickness = default,
                CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center
            };

            AutomationProperties.SetAutomationId(button, id);
            AutomationProperties.SetName(button, title);

            return button;
        }
    }
}
