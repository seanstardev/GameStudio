using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Keeps posting and attachment commands in sync with the request mode and available workspace.</summary>
    internal sealed class PostingBarView : Border
    {
        private bool _iconsOnly;
        private readonly ConfirmationButtonView _game = new("Game", StudioIcons.Terminal, 16);
        private readonly ConfirmationButtonView _project = new(PromptRequestStyle.Title(PromptRequestModeEnum.Project), StudioIcons.Joystick);
        private readonly ConfirmationButtonView _plainPrompt = new(PromptRequestStyle.Title(PromptRequestModeEnum.PromptOnly), StudioIcons.SpeechBubble);

        private readonly Button _startActivity = new()
        {
            Content = RecordingLabel(), IsEnabled = false,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        private readonly ToggleButton _camera;
        private readonly SourceContextView _source;
        private readonly Dictionary<ConfirmationButtonView, PromptUploadLabelView> _busyLabels = new();
        private PromptRequestModeEnum _mode = PromptRequestModeEnum.Project;
        private PromptRequestModeEnum? _busyMode;
        private PromptWorkspaceView? _workspace;
        private bool _creating;
        private bool _agentBusy;
        private PromptRequestModeEnum? _transferMode;
        private bool? _available;
        private bool? _projectAvailable;
        public StudioCheckBoxUI ResourceMode { get; } = new(true) { AlignPromptIndicator = true, IsChecked = true, MinHeight = 32, FontSize = 12 };

        public StudioCheckBoxUI DirectAttachments { get; } = new()
        {
            Content = StudioIcons.Create(StudioIcons.Agent, StudioTheme.Brush("#B7C8DF"), 19),
            IsChecked = false, IndicatorSpacing = ComposerLayoutStyle.DirectAttachmentGap, MinHeight = 32, VerticalAlignment = VerticalAlignment.Center
        };

        public bool AttachToAgent
            => DirectAttachments.IsChecked == true;

        public ResourcePickerView ResourcePicker { get; } = new();
        public SnapshotPickerView SnapshotPicker { get; } = new();
        public event Action<PostContentEnum>? PostRequestedEvt;
        public event Action? StartActivityRequestedEvt;

        public PostingBarView(SourceContextView source, ToggleButton screenshot)
        {
            _source = source
                ?? throw new ArgumentNullException(nameof(source));

            _camera = screenshot
                ?? throw new ArgumentNullException(nameof(screenshot));

            base.Background = Brushes.Transparent;
            base.Padding = new Thickness(0, 6, 0, 0);
            base.BorderThickness = new Thickness(0);
            base.ClipToBounds = true;

            var actions = new WrapPanel
            {
                Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                ItemsAlignment = WrapPanelItemsAlignment.Start, ItemSpacing = ComposerLayoutStyle.AttachmentGap, LineSpacing = 6
            };

            _game.VerticalAlignment = VerticalAlignment.Center;
            source.VerticalAlignment = VerticalAlignment.Center;
            source.IsVisible = DevelopmentSwitches.SourceUploadVisible;
            _startActivity.IsVisible = DevelopmentSwitches.ManualActivityVisible;
            actions.Children.Add(_game);
            actions.Children.Add(SnapshotPicker);
            actions.Children.Add(source);

            AutomationProperties.SetAutomationId(_startActivity, "StartActivity");
            ToolTip.SetTip(_startActivity, "Listen for updates for this game and agent without uploading or posting anything.");
            _startActivity.Click += (_, _) => StartActivityRequestedEvt?.Invoke();
            ResourceMode.IsVisible = false;
            ResourceMode.Content = StudioIcons.Label("Auto detect", StudioIcons.ResourceTiles, 16, 6);
            AutomationProperties.SetAutomationId(ResourceMode, "ResourceMode");
            AutomationProperties.SetName(ResourceMode, "Auto detect");
            ToolTip.SetTip(ResourceMode, "Check agent downloads and selected resources for a pending update before opening Resource details.");
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 6 };
            actions.Children.Add(ResourcePicker);
            AutomationProperties.SetAutomationId(DirectAttachments, "DirectAttachments");
            AutomationProperties.SetName(DirectAttachments, "Attach directly to agent");
            ToolTip.SetTip(DirectAttachments, "Add Game, Snap and Resources directly to the selected agent’s input. Your Studio draft stays unchanged. You still press Send.");
            actions.Children.Add(DirectAttachments);
            tools.Children.Add(ResourceMode);
            base.Child = new PostingActionsLayoutView(actions, _startActivity, tools);
            ConfigurePost(_project, PromptRequestModeEnum.Project);
            ConfigurePost(_plainPrompt, PromptRequestModeEnum.PromptOnly);
            Wire(_game, PostContentEnum.Game, "Attach the latest game project for reference.");
            Wire(_project, PostContentEnum.Project, "Attach the project and instructions, insert the prompt and await patch edits. Review it and press Send in the agent yourself.");
            Wire(_plainPrompt, PostContentEnum.PromptOnly, "Add this draft and its attachments to the agent's input. Review it and press Send yourself.");
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var iconsOnly = base.Child is PostingActionsLayoutView { Inline: true } && availableSize.Width < ComposerLayoutStyle.LabelledStripWidth;
            if (_iconsOnly != iconsOnly)
            {
                _iconsOnly = iconsOnly;

                Control content = iconsOnly
                    ? StudioIcons.Create(StudioIcons.Terminal, StudioTheme.Brush("#BED3EC"), 16)
                    : StudioIcons.Label("Game", StudioIcons.Terminal, 16, 6);

                _game.SetPresentation("Game", content);

                _game.Width = iconsOnly
                    ? ComposerLayoutStyle.AttachmentIconWidth
                    : double.NaN;
            }

            var padding = iconsOnly || availableSize.Width < ComposerLayoutStyle.LabelledStripWidth || ResourceMode.IsVisible && availableSize.Width < 510
                ? 4
                : 12;

            _game.Padding = new Thickness(padding, 5);
            SnapshotPicker.SetButtonLayout(padding, iconsOnly);
            ResourcePicker.SetButtonLayout(padding, iconsOnly);

            return base.MeasureOverride(availableSize);
        }

        public void SetInline(bool inline)
        {
            var layout = (PostingActionsLayoutView)base.Child!;
            layout.Inline = inline;
            layout.InvalidateArrange();

            base.Padding = inline
                ? default
                : new Thickness(0, 6, 0, 0);
        }

        public void AttachWorkspace(PromptWorkspaceView? workspace)
        {
            if (ReferenceEquals(_workspace, workspace))
                return;

            _workspace?.SetUploadButton(PromptRequestModeEnum.Project, null);
            _workspace?.SetUploadButton(PromptRequestModeEnum.PromptOnly, null);
            _workspace = workspace;
            if (workspace == null)
                return;

            workspace.SetUploadButton(PromptRequestModeEnum.Project, _project);
            workspace.SetUploadButton(PromptRequestModeEnum.PromptOnly, _plainPrompt);
        }

        public void SetAvailability(bool available, bool project)
        {
            if (_available == available && _projectAvailable == project)
                return;

            _available = available;
            _projectAvailable = project;
            _source.IsEnabled = available;
            _project.IsEnabled = project;
            _camera.IsEnabled = available;
            UpdateBusyLabels();
        }

        public void SetRequestMode(PromptRequestModeEnum mode)
        {
            if (mode is not (PromptRequestModeEnum.Project or PromptRequestModeEnum.PromptOnly))
                throw new ArgumentOutOfRangeException(nameof(mode));
            if (_mode == mode)
                return;

            _mode = mode;
            UpdateBusyLabels();
        }

        public void SetLibraryAvailability(bool available)
        {
            _game.IsEnabled = available;
            ResourcePicker.IsEnabled = available;
            ResourceMode.IsEnabled = available;
        }

        public void SetCreation(bool creating)
        {
            if (_creating == creating)
                return;

            _creating = creating;
            UpdateProjectTip();
        }

        public void SetResourcePreference(bool preferred)
        {
            var label = _busyLabels[_project];
            if (label.ShowWarning == preferred)
                return;

            label.ShowWarning = preferred;
            UpdateProjectTip();
        }

        private void UpdateProjectTip()
        {
            if (_busyLabels[_project].ShowWarning)
            {
                ToolTip.SetTip(_project, "You marked this agent for resources. It may miss parts of a large project. " +
                    "You can still post, or use Ask agent to request assets and another agent to integrate them.");

                return;
            }

            ToolTip.SetTip(_project, _creating
                ? "Post the initial game project and its creation instructions. Review it and press Send in the agent yourself."
                : "Post the project and change instructions. Review it and press Send in the agent yourself.");
        }

        public void SetActivityAvailability(bool available)
            => _startActivity.IsEnabled = available;

        public void SetPromptAvailability(bool available)
        {
            _plainPrompt.IsEnabled = available;
            UpdateBusyLabels();
        }

        public void SetTransferMode(PromptRequestModeEnum? mode)
        {
            _transferMode = mode;
            UpdateBusyLabels();
        }

        public void SetAgentBusy(bool busy, PromptRequestModeEnum? mode = null)
        {
            if (mode.HasValue && Enum.IsDefined(mode.Value) == false)
                throw new ArgumentOutOfRangeException(nameof(mode));

            _agentBusy = busy;
            _busyMode = mode;
            UpdateBusyLabels();
        }

        public void Confirm(PostContentEnum kind)
        {
            var button = kind switch
            {
                PostContentEnum.Game => _game,
                PostContentEnum.Project => _project,
                PostContentEnum.PromptOnly => _plainPrompt,
                _ => null
            };

            if (_agentBusy && button != _game && button?.IsEnabled == false)
                UpdateBusyLabels();
            else
                button?.Confirm();
        }

        private void ConfigurePost(ConfirmationButtonView button, PromptRequestModeEnum mode)
        {
            button.Height = mode == PromptRequestModeEnum.Project
                ? PromptRequestStyle.ProjectHeight
                : PromptRequestStyle.PlainHeight;

            button.RenderTransform = new ScaleTransform(1, 1);
            button.MinHeight = button.Height;

            button.Padding = mode == PromptRequestModeEnum.PromptOnly
                ? new Thickness(16, 5)
                : new Thickness(8, 5);

            button.CornerRadius = new CornerRadius(0, 0, 8, 8);

            button.HorizontalAlignment = mode == PromptRequestModeEnum.PromptOnly
                ? HorizontalAlignment.Center
                : HorizontalAlignment.Stretch;

            button.HorizontalContentAlignment = mode == PromptRequestModeEnum.Project
                ? HorizontalAlignment.Stretch
                : HorizontalAlignment.Center;

            button.VerticalContentAlignment = VerticalAlignment.Center;
            PromptRequestStyle.ApplyUpload(button, mode);
            var label = new PromptUploadLabelView(mode);
            _busyLabels.Add(button, label);
            button.SetPresentation(PromptRequestStyle.Title(mode), label);
            AutomationProperties.SetAutomationId(button, "PromptUpload-" + mode);
            ToolTip.SetShowOnDisabled(button, true);
        }

        private void Wire(Button button, PostContentEnum kind, string tip)
        {
            ToolTip.SetTip(button, tip);

            button.Click += (_, _) =>
            {
                if (button.IsEffectivelyEnabled == false || kind != PostContentEnum.Game && _workspace == null)
                    return;

                PostRequestedEvt?.Invoke(kind);
            };
        }

        private void UpdateBusyLabels()
        {
            var occupied = _busyMode
                ?? _mode;

            foreach (var item in _busyLabels)
            {
                var mode = ReferenceEquals(item.Key, _project)
                    ? PromptRequestModeEnum.Project
                    : PromptRequestModeEnum.PromptOnly;

                var matching = occupied == mode || occupied == PromptRequestModeEnum.Resource && mode == PromptRequestModeEnum.Project;
                var busy = _transferMode == mode || _agentBusy && matching && item.Key.IsEnabled == false;
                if (busy)
                    item.Key.ResetFeedback();
                item.Value.SetBusy(busy);
            }
        }

        private static Control RecordingLabel()
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };

            row.Children.Add(StudioIcons.CreateFilled("M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 Z", Brushes.IndianRed, 14));
            row.Children.Add(new StudioCaptionView { Text = "Activity", VerticalAlignment = VerticalAlignment.Center });

            return row;
        }
    }
}
