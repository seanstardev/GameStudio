using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Presents saved phrases and manages the selection and editing controls while a change is pending.</summary>
    internal sealed class PhraseBookView : StackPanel
    {
        private readonly CheckBox _all = new() { Content = "Select all", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        private readonly StudioCaptionView _selection = new() { FontSize = 11, Foreground = Brushes.LightSteelBlue, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        private readonly StackPanel _rows = new() { Spacing = 5 };
        private readonly ScrollViewer _list;
        private readonly TextBox _input = new() { Watermark = "Enter a new phrase…", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 66, MaxHeight = 120 };
        private readonly Button _save = new() { Content = StudioIcons.Label("Save", StudioIcons.Save, 14) };
        private readonly Button _cancel = new() { Content = StudioIcons.Label("Cancel", StudioIcons.Clear, 14) };
        private readonly Button _add = new() { Content = StudioIcons.Label("Add", StudioIcons.LeftArrow, 17), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        private readonly TextBlock _error = new() { Foreground = Brushes.LightSalmon, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        private IReadOnlyList<PhraseEntryDto> _phrases = Array.Empty<PhraseEntryDto>();
        private string _editingId = "";
        private bool _busy;

        public bool IsEditing
            => _editingId.Length != 0 || string.IsNullOrEmpty(_input.Text) == false;
        public event Action? EditorStateChangedEvt;
        public event Action<PhraseActionDto>? ActionRequestedEvt;

        public PhraseBookView()
        {
            base.Spacing = 8;
            PromptMenuStyle.AddHeading(this, "Phrase book", StudioIcons.PhraseBook);
            var selection = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(10, 0, 4, 0) };
            selection.Children.Add(_all);
            Grid.SetColumn(_selection, 1);
            selection.Children.Add(_selection);
            base.Children.Add(selection);

            _list = new ScrollViewer
            {
                Content = _rows, MaxHeight = 320,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
            };

            base.Children.Add(_list);

            base.Children.Add(Divider());
            var editor = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            editor.Children.Add(_input);
            var actions = new StackPanel { Spacing = 5, Width = 92 };
            _save.HorizontalAlignment = HorizontalAlignment.Stretch;
            ActionButtonStyle.Regular(_save);
            ActionButtonStyle.Regular(_add);
            ActionButtonStyle.Neutral(_cancel);
            _cancel.HorizontalAlignment = HorizontalAlignment.Stretch;
            actions.Children.Add(_save);
            actions.Children.Add(_cancel);
            Grid.SetColumn(actions, 1);
            editor.Children.Add(actions);
            base.Children.Add(editor);
            base.Children.Add(_error);
            base.Children.Add(Divider());
            base.Children.Add(_add);
            AutomationProperties.SetName(_all, "Select all phrases");
            AutomationProperties.SetName(_input, "Phrase text");
            AutomationProperties.SetName(_add, "Add selected phrases to prompt");
            _all.Click += (_, _) => ActionRequestedEvt?.Invoke(new PhraseActionDto(PhraseActionEnum.CheckAll, isChecked: _phrases.All(item => item.IsChecked) == false));
            _input.TextChanged += (_, _) => UpdateAvailability();
            _cancel.Click += (_, _) => ClearEditor();

            _save.Click += (_, _) =>
            {
                var text = _input.Text
                    ?? "";

                ActionRequestedEvt?.Invoke(new PhraseActionDto(PhraseActionEnum.Save, _editingId, text));
            };

            _add.Click += (_, _) => ActionRequestedEvt?.Invoke(new PhraseActionDto(PhraseActionEnum.Add));
            Present(Array.Empty<PhraseEntryDto>());
        }

        public void SetMenuHeight(double available)
            => _list.MaxHeight = Math.Clamp(available - 250, 60, 320);

        public void Present(IReadOnlyList<PhraseEntryDto> phrases)
        {
            ArgumentNullException.ThrowIfNull(phrases);
            _phrases = Array.AsReadOnly(phrases.ToArray());

            _all.IsChecked = _phrases.Count == 0 || _phrases.All(item => item.IsChecked == false)
                ? false
                : _phrases.All(item => item.IsChecked)
                    ? true
                    : null;

            _rows.Children.Clear();
            foreach (var phrase in _phrases)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8, Height = PromptMenuStyle.ItemHeight };
                var tick = new CheckBox { IsChecked = phrase.IsChecked, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                AutomationProperties.SetName(tick, "Select phrase: " + phrase.Text);
                tick.Click += (_, _) => ActionRequestedEvt?.Invoke(new PhraseActionDto(PhraseActionEnum.Check, phrase.Id, isChecked: tick.IsChecked == true));
                row.Children.Add(tick);
                var label = new ActivityMessageView(string.Join(" ", phrase.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), Brushes.White) { Height = 32, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                StudioDropdownView.SetPreviewTip(label, phrase.Text);
                var content = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4) };
                content.Children.Add(new TextBlock
                {
                    Text = PromptTimestampFormatter.Format(phrase.CreatedAtUtc, DateTimeOffset.UtcNow),
                    FontSize = 10, Foreground = Brushes.LightSteelBlue, TextTrimming = TextTrimming.CharacterEllipsis
                });

                content.Children.Add(label);

                var insert = new Button
                {
                    Content = content, Height = PromptMenuStyle.ItemHeight, Padding = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(6),
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0)
                };

                StudioDropdownView.SetPreviewTip(insert, phrase.Text);
                AutomationProperties.SetName(insert, "Add phrase to prompt: " + phrase.Text);

                insert.Click += (_, _) =>
                {
                    if (_busy == false && IsEditing == false)
                        ActionRequestedEvt?.Invoke(new PhraseActionDto(PhraseActionEnum.Insert, phrase.Id));
                };

                Grid.SetColumn(insert, 1);
                row.Children.Add(insert);
                var remove = IconButton(StudioIcons.Clear, "Delete phrase", 14);
                var actions = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 3, 4, 0) };
                Grid.SetColumn(actions, 2);
                remove.Click += (_, _) => ActionRequestedEvt?.Invoke(new PhraseActionDto(PhraseActionEnum.Delete, phrase.Id));
                actions.Children.Add(remove);
                var edit = IconButton("M4 16 L3 21 L8 20 L20 8 L16 4 Z M14 6 L18 10", "Edit phrase", 14);
                edit.Click += (_, _) => BeginEdit(phrase);
                actions.Children.Add(edit);
                row.Children.Add(actions);

                var frame = new Border
                {
                    Background = StudioTheme.Brush("#1A293B"), BorderBrush = StudioTheme.Brush("#334A63"),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), IsHitTestVisible = false
                };

                Grid.SetColumnSpan(frame, 3);
                row.Children.Insert(0, frame);
                _rows.Children.Add(row);
            }
            if (_phrases.Count == 0)
                _rows.Children.Add(new TextBlock { Text = "No phrases yet. Add one below.", Foreground = Brushes.LightSlateGray, Margin = new Thickness(4, 10) });
            if (_editingId.Length != 0 && _phrases.All(item => item.Id != _editingId))
                ClearEditor();
            UpdateAvailability();
        }

        private void BeginEdit(PhraseEntryDto phrase)
        {
            _editingId = phrase.Id;
            _input.Text = phrase.Text;
            _input.Watermark = "Edit phrase…";
            UpdateAvailability();
            _input.Focus();
            _input.CaretIndex = phrase.Text.Length;
        }

        public void Saved(PhraseActionDto command)
        {
            if (command.Action == PhraseActionEnum.Save && _editingId == command.Id && _input.Text == command.Text)
                ClearEditor();
        }

        private void ClearEditor()
        {
            _editingId = "";
            _input.Text = "";
            _input.Watermark = "Enter a new phrase…";
            _save.Content = StudioIcons.Label("Save", StudioIcons.Save, 14);
            UpdateAvailability();
        }

        public void SetBusy(bool busy)
        {
            _busy = busy;
            if (busy)
                _error.IsVisible = false;
            UpdateAvailability();
        }

        public void ShowError(string message)
        {
            _error.Text = message;
            _error.IsVisible = true;
        }

        private void UpdateAvailability()
        {
            var editing = IsEditing;
            _rows.IsEnabled = _busy == false && editing == false;
            _all.IsEnabled = _busy == false && editing == false && _phrases.Count != 0;
            _selection.Text = _phrases.Count(item => item.IsChecked) + " selected";
            _input.IsEnabled = _busy == false;

            _save.Content = _busy
                ? new TextBlock { Text = "…", HorizontalAlignment = HorizontalAlignment.Center }
                : StudioIcons.Label("Save", StudioIcons.Save, 14);

            _save.IsEnabled = _busy == false && string.IsNullOrWhiteSpace(_input.Text) == false;

            _cancel.IsEnabled = _busy == false && editing;
            _add.IsEnabled = _busy == false && editing == false && _phrases.Any(item => item.IsChecked);
            EditorStateChangedEvt?.Invoke();
        }

        private static Border Divider()
            => new() { Height = 1, Background = StudioTheme.Brush("#456079") };

        private static Button IconButton(string icon, string title, double size)
        {
            var button = new Button { Content = StudioIcons.Create(icon, Brushes.LightSteelBlue, size), Width = 26, Height = 26, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), CornerRadius = new CornerRadius(8), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(button, title);
            AutomationProperties.SetName(button, title);

            return button;
        }
    }
}
