using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    internal sealed class ResourceTextEditorView : Grid
    {
        private readonly TextBox _text;
        private readonly Button _undo;
        private string _original;
        public Button Save { get; } = new() { Content = StudioIcons.Label("Save edit", StudioIcons.Save), IsEnabled = false };
        public bool Changed
            => Text != _original;

        public void Accept()
        {
            _original = Text;
            _undo.IsEnabled = Save.IsEnabled = false;
        }

        public event Action<string>? TextChangedEvt;

        public string Text
            => _text.Text
                ?? "";

        public ResourceTextEditorView(string original, bool saved, bool markdown = false)
        {
            ArgumentNullException.ThrowIfNull(original);
            _original = original;

            base.RowDefinitions = new RowDefinitions("Auto,*,Auto");
            base.RowSpacing = 12;

            _text = new TextBox { Text = original, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                MinHeight = 240, VerticalAlignment = VerticalAlignment.Stretch };

            AutomationProperties.SetAutomationId(_text, "ResourceTextEditor");

            ScrollViewer.SetVerticalScrollBarVisibility(_text, ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollBarVisibility(_text, ScrollBarVisibility.Disabled);

            _undo = new Button
            {
                Content = StudioIcons.Label("Undo edit", StudioIcons.Undo),
                HorizontalAlignment = HorizontalAlignment.Right, IsEnabled = false
            };

            ActionButtonStyle.Regular(_undo);
            AutomationProperties.SetAutomationId(_undo, "ResourceTextReset");
            AutomationProperties.SetName(_undo, "Undo edit");

            _text.PropertyChanged += (_, args) =>
            {
                if (args.Property == TextBox.TextProperty)
                {
                    _undo.IsEnabled = Save.IsEnabled = Changed;
                    TextChangedEvt?.Invoke(Text);
                }
            };

            _undo.Click += (_, _) => _text.Text = _original;
            if (saved)
            {
                ActionButtonStyle.Green(Save);
                AutomationProperties.SetAutomationId(Save, "ResourceSaveEdits");
                AutomationProperties.SetName(Save, "Save edit");
            }

            var toolbar = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 9, HorizontalAlignment = HorizontalAlignment.Right
            };

            if (markdown)
                toolbar.Children.Add(CreateModes(saved));
            AddCopy(toolbar);
            base.Children.Add(toolbar);
            Grid.SetRow(_text, 1);
            base.Children.Add(_text);

            var actions = saved
                ? DialogLayout.Management(null, _undo, Save)
                : DialogLayout.Management(null, _undo);

            Grid.SetRow(actions, base.RowDefinitions.Count - 1);
            base.Children.Add(actions);
        }

        private void AddCopy(StackPanel toolbar)
        {
            var feedback = new TextBlock { Foreground = Brushes.LightSalmon, VerticalAlignment = VerticalAlignment.Center };

            var copy = new ConfirmationButtonView("Copy source")
            {
                Width = 34, Height = 34, MinWidth = 0, MinHeight = 0, Padding = default, CornerRadius = new CornerRadius(9)
            };

            copy.SetPresentation("Copy source", StudioIcons.Create(StudioIcons.Copy, StudioTheme.Brush("#BED3EC"), 18));
            AutomationProperties.SetAutomationId(copy, "ResourceCopySource");
            ToolTip.SetTip(copy, "Copy source including unsaved edits");

            copy.Click += async (_, _) =>
            {
                feedback.Text = "";

                try
                {
                    var clipboard = TopLevel.GetTopLevel(this)?.Clipboard
                        ?? throw new InvalidOperationException("Clipboard unavailable.");

                    await clipboard.SetTextAsync(Text);
                    copy.Confirm();
                }
                catch (Exception)
                {
                    feedback.Text = "Copy failed";
                }
            };

            toolbar.Children.Insert(0, feedback);
            toolbar.Children.Add(copy);
        }

        private Control CreateModes(bool previewFirst)
        {
            var preview = new ResourceMarkdownView();
            Grid.SetRow(preview, 1);
            base.Children.Add(preview);
            var read = SegmentedChoiceStyle.Create("Read");
            var edit = SegmentedChoiceStyle.Create("Edit");
            AutomationProperties.SetAutomationId(read, "ResourcePreviewMode");
            AutomationProperties.SetAutomationId(edit, "ResourceEditMode");

            foreach (var button in new[] { read, edit })
            {
                button.MinHeight = button.Height = 26;
                button.FontSize = 11;
                button.Padding = new Thickness(10, 0);
                button.BorderThickness = default;
            }

            var modes = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Children = { read, edit }
            };

            void Select(bool reading)
            {
                SegmentedChoiceStyle.Select(read, reading);
                SegmentedChoiceStyle.Select(edit, !reading);
                _text.IsVisible = !reading;
                preview.IsVisible = reading;
                if (reading)
                    preview.ShowText(Text);
            }

            read.Click += (_, _) => Select(true);

            edit.Click += (_, _) =>
            {
                Select(false);
                _text.Focus();
            };

            TextChangedEvt += text =>
            {
                if (preview.IsVisible)
                    preview.ShowText(text);
            };

            Select(previewFirst);
            return new Border
            {
                Child = modes, Background = StudioTheme.Brush("#0B121D"), BorderBrush = StudioTheme.Brush("#33465F"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(3)
            };
        }
    }
}
