using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace GameStudio.App
{
    /// <summary>Coordinates the prompt editor, recent messages and attachment menus as the available space changes.</summary>
    internal sealed class PromptHistoryView : Grid
    {
        public PromptDraftModel Draft { get; }
        public Button SaveButton
            => _save;
        public Button ClearButton
            => _clear;
        private TextBox _prompt;
        private PromptRequestModeEnum _requestType = PromptRequestModeEnum.PromptOnly;
        private readonly PromptLibraryModel _library;
        private readonly StudioDropdownView _open;
        private readonly StudioDropdownView _savedOpen;
        private readonly StudioDropdownView _phraseOpen;
        private readonly PhraseBookView _phraseBook = new();
        private readonly StackPanel _savedItems = new() { Spacing = 5, VerticalAlignment = VerticalAlignment.Bottom };
        private readonly ScrollViewer _savedScroll;
        private readonly TextBlock _savedError = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSalmon, IsVisible = false };
        private readonly ConfirmationButtonView _save;
        private readonly Button _clearRecent;
        private readonly Button _clear;
        private (string Text, int Start, int End)? _cleared;
        private bool _sidebar;
        private bool _sideButton;
        private bool _compactSave;
        private bool _posting;
        public bool CanUndoClear
            => _cleared.HasValue;
        private readonly StackPanel _items = new() { Spacing = 5, VerticalAlignment = VerticalAlignment.Bottom };
        private readonly ScrollViewer _scroll;
        private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSalmon, IsVisible = false };
        private bool _closed;
        public Task Completion { get; private set; } = Task.CompletedTask;
        public event Action<string>? FailedEvt;
        public event Action<Exception>? DiagnosticErrorEvt;

        public PromptHistoryView(TextBox prompt) : this(prompt, new PromptLibraryModel())
        {
        }

        public PromptHistoryView(TextBox prompt, PromptLibraryModel library)
        {
            ArgumentNullException.ThrowIfNull(prompt);
            _prompt = prompt;

            _library = library
                ?? throw new ArgumentNullException(nameof(library));

            Draft = new PromptDraftModel(library);
            Draft.ErrorEvt += error => DiagnosticErrorEvt?.Invoke(error);
            Draft.ChangedEvt += UpdateSave;
            Draft.ArtworkChangedEvt += RefreshMenus;
            base.ColumnDefinitions = new ColumnDefinitions("*,*,*");
            base.ColumnSpacing = 5;
            var menu = new StackPanel { Spacing = 8 };
            PromptMenuStyle.AddHeading(menu, "Recent prompts", StudioIcons.RecentPrompts);
            menu.Children.Add(new TextBlock { Text = "Newest at the bottom · click a prompt to reuse it", FontSize = 11, Foreground = Brushes.LightSlateGray });
            _scroll = CreatePromptScroll(_items);
            menu.Children.Add(_scroll);

            _clearRecent = new Button
            {
                Content = StudioIcons.Label("Clear prompts", StudioIcons.Clear, 12),
                FontSize = 11,
                Padding = new Thickness(8, 4),
                HorizontalAlignment = HorizontalAlignment.Right
            };

            Avalonia.Automation.AutomationProperties.SetName(_clearRecent, "Clear recent prompts");
            ToolTip.SetTip(_clearRecent, "Delete all recent prompts for this project. Saved prompts are kept.");
            _clearRecent.Click += (_, _) => StartClearRecent();
            menu.Children.Add(_clearRecent);
            menu.Children.Add(_error);

            _open = new StudioDropdownView("Recent prompts", menu, 544)
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MinWidth = 28,
                Padding = new Thickness(8, 3)
            };

            ToolTip.SetTip(_open, "The latest 20 posted prompts for this project.");
            Avalonia.Automation.AutomationProperties.SetName(_open, "Recent prompts");
            Grid.SetColumn(_open, 0);
            base.Children.Add(_open);
            _savedScroll = CreatePromptScroll(_savedItems);
            var savedMenu = new StackPanel { Spacing = 8 };
            PromptMenuStyle.AddHeading(savedMenu, "Saved prompts", StudioIcons.SavedPrompts);
            savedMenu.Children.Add(new TextBlock { Text = "Click a saved prompt to reuse it", FontSize = 11, Foreground = Brushes.LightSlateGray });
            savedMenu.Children.Add(_savedScroll);
            savedMenu.Children.Add(_savedError);

            _savedOpen = new StudioDropdownView("Saved prompts", savedMenu, 544)
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 28, Padding = new Thickness(8, 3)
            };

            Avalonia.Automation.AutomationProperties.SetName(_savedOpen, "Saved prompts");
            ToolTip.SetTip(_savedOpen, "Prompts saved for this project across restarts.");
            Grid.SetColumn(_savedOpen, 1);
            base.Children.Add(_savedOpen);

            _phraseOpen = new StudioDropdownView("Phrase book", _phraseBook, 440)
            {
                Padding = new Thickness(8, 3), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, MinWidth = 28, FontSize = 12
            };

            Avalonia.Automation.AutomationProperties.SetName(_phraseOpen, "Phrase book");
            ToolTip.SetTip(_phraseOpen, "Phrase book");
            Grid.SetColumn(_phraseOpen, 2);
            base.Children.Add(_phraseOpen);
            foreach (var dropdown in new[] { _open, _savedOpen, _phraseOpen })
            {
                if (dropdown.Content is Grid caption && caption.Children.Count > 1)
                {
                    caption.Children[1].RenderTransform = new RotateTransform(180);
                    caption.Children[1].RenderTransformOrigin = RelativePoint.Center;
                    caption.ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
                    caption.ColumnSpacing = 6;
                    Grid.SetColumn(caption.Children[0], 1);
                    Grid.SetColumn(caption.Children[1], 2);

                    var glyph = ReferenceEquals(dropdown, _open)
                        ? StudioIcons.RecentPrompts
                        : ReferenceEquals(dropdown, _savedOpen)
                            ? StudioIcons.SavedPrompts
                            : StudioIcons.PhraseBook;

                    caption.Children.Add(StudioIcons.Create(glyph, StudioTheme.Brush("#B7C8DF"), 12));
                }
            }

            base.SizeChanged += (_, args) => FitMenus(args.NewSize.Width);

            _phraseOpen.Click += (_, _) =>
            {
                if (_closed)
                    return;

                _open.CloseMenu();
                _savedOpen.CloseMenu();
                if (_phraseOpen.IsMenuOpen)
                    _phraseOpen.CloseMenu();
                else
                {
                    _phraseBook.SetMenuHeight(MenuHeight());
                    _phraseBook.Present(_library.Phrases);
                    _phraseOpen.OpenMenu();
                }
            };

            _phraseBook.ActionRequestedEvt += command =>
            {
                if (_closed)
                    return;

                _phraseBook.SetBusy(true);
                Completion = ChangePhraseAsync(Completion, command, _prompt);
                UpdateSave();
            };

            _save = new ConfirmationButtonView("Save draft", StudioIcons.Save, 16);
            _clear = new Button { Content = StudioIcons.Label("Clear draft", StudioIcons.Eraser, 16, 4) };
            foreach (var action in new Button[] { _save, _clear })
            {
                ActionButtonStyle.Regular(action);
                action.Height = action.MinHeight = action.MaxHeight = 34;
                action.HorizontalAlignment = HorizontalAlignment.Stretch;
                action.Padding = new Thickness(0);
            }

            AutomationProperties.SetName(_save, "Save draft");
            AutomationProperties.SetName(_clear, "Clear draft");
            ToolTip.SetTip(_clear, "Clear this draft and its attachments.");
            ToolTip.SetTip(_save, "Save this draft and its attachments for this game.");
            _save.Click += (_, _) => StartSave(_prompt.Text, false);

            _clear.Click += (_, _) => ClearOrRestore();
            _prompt.PropertyChanged += ObserveText;

            _open.Click += (_, _) => ToggleMenu(_open, _savedOpen);
            _savedOpen.Click += (_, _) => ToggleMenu(_savedOpen, _open);

            _phraseBook.EditorStateChangedEvt += UpdateSave;
            _prompt.TextChanged += OnPromptChanged;
            UpdateSave();
        }

        private async Task ChangePhraseAsync(Task previous, PhraseActionDto command, TextBox input)
        {
            await previous;
            _phraseBook.SetBusy(true);

            try
            {
                if (command.Action is PhraseActionEnum.Add or PhraseActionEnum.Insert)
                {
                    if (_closed)
                        return;

                    var text = input.Text
                        ?? "";

                    var phrases = _library.Phrases;
                    if (command.Action == PhraseActionEnum.Insert)
                    {
                        var phrase = phrases.FirstOrDefault(item => item.Id == command.Id);
                        if (phrase == null)
                            return;

                        phrases = new[] { new PhraseEntryDto(phrase.Id, phrase.Text, true, phrase.CreatedAtUtc) };
                    }
                    input.Text = PhraseBookText.Append(text, phrases);
                    input.CaretIndex = input.Text.Length;
                    _phraseOpen.CloseMenu();
                    input.Focus();
                }
                else
                {
                    await _library.ChangePhraseAsync(command);
                    if (_closed == false)
                    {
                        _phraseBook.Saved(command);
                        _phraseBook.Present(_library.Phrases);
                    }
                }
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                if (_closed == false)
                    _phraseBook.Present(_library.Phrases);
                _phraseBook.ShowError("Could not update phrase book: " + error.Message);
                FailedEvt?.Invoke(error.Message);
            }
            finally
            {
                _phraseBook.SetBusy(false);
                UpdateSave();
            }
        }

        private void RefreshMenus()
        {
            if (_open.IsMenuOpen || _savedOpen.IsMenuOpen)
                RenderItems();
        }

        public async Task RefreshResourcesAsync()
        {
            try
            {
                await Draft.RefreshAsync();
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
            }
        }

        private static ScrollViewer CreatePromptScroll(StackPanel items)
        {
            var scroll = new ScrollViewer
            {
                Content = items, MaxHeight = 560,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Cursor = new Cursor(StandardCursorType.Arrow)
            };

            scroll.Styles.Add(new Style(selector => selector.Is<ScrollBar>())
            {
                Setters = { new Setter(InputElement.CursorProperty, new Cursor(StandardCursorType.Arrow)) }
            });

            scroll.Styles.Add(new Style(selector => selector.Is<ScrollBar>().Descendant().Is<InputElement>())
            {
                Setters = { new Setter(InputElement.CursorProperty, new Cursor(StandardCursorType.Arrow)) }
            });

            return scroll;
        }

        public void SetLayout(bool sidebar, bool sideButton, bool compactSave)
        {
            _open.CloseMenu();
            _savedOpen.CloseMenu();
            _phraseOpen.CloseMenu();
            _sidebar = sidebar;
            _sideButton = sideButton;
            if (_compactSave != compactSave)
            {
                _compactSave = compactSave;

                Control label = compactSave
                    ? StudioIcons.Create(StudioIcons.Save, Brushes.LightSteelBlue, 16)
                    : StudioIcons.Label("Save draft", StudioIcons.Save, 16, 4);

                _save.SetPresentation("Save draft", label);
            }

            base.ColumnDefinitions = new ColumnDefinitions(sidebar
                ? "*"
                : "*,*,*");

            base.RowDefinitions = new RowDefinitions(sidebar
                ? "Auto,Auto,Auto"
                : "Auto");

            base.RowSpacing = 5;
            var index = 0;
            foreach (var menu in new[] { _open, _savedOpen, _phraseOpen })
            {
                Grid.SetColumn(menu, sidebar
                    ? 0
                    : index);

                Grid.SetRow(menu, sidebar
                    ? index
                    : 0);

                menu.Height = sidebar
                    ? 34
                    : sideButton
                        ? 30
                        : 24;

                index++;
            }
            FitMenus(base.Bounds.Width);
            PresentClear();
        }

        public void SetPosting(bool posting)
        {
            _posting = posting;
            UpdateSave();
        }

        private void ClearOrRestore()
        {
            if (_cleared is { } previous)
            {
                _cleared = null;
                Draft.UndoClear();
                _prompt.Text = previous.Text;
                _prompt.SelectionStart = previous.Start;
                _prompt.SelectionEnd = previous.End;
            }
            else
            {
                var text = _prompt.Text
                    ?? "";

                var previousDraft = (text, _prompt.SelectionStart, _prompt.SelectionEnd);
                _prompt.Text = "";
                Draft.Clear();
                _cleared = previousDraft;
            }
            _save.ResetFeedback();
            PresentClear();
            UpdateSave();
            _prompt.Focus();
        }

        private void ObserveText(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property == TextBox.TextProperty && CanUndoClear)
                UpdateSave();
        }

        private void PresentClear()
        {
            var undo = CanUndoClear;

            var name = undo
                ? "Undo clear"
                : "Clear draft";

            var glyph = undo
                ? StudioIcons.Undo
                : StudioIcons.Eraser;

            _clear.Opacity = _sideButton
                ? 0.78
                : 1;

            _clear.Content = _sideButton
                ? StudioIcons.Create(glyph, StudioTheme.Brush("#B7C8DF"), 16)
                : StudioIcons.Label(name, glyph, 16, 4);

            _clear.MinWidth = 0;

            _clear.Width = _sideButton
                ? 30
                : double.NaN;

            _clear.Height = _clear.MinHeight = _clear.MaxHeight = _sideButton
                ? 48
                : 34;

            _clear.HorizontalAlignment = _sideButton
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Stretch;

            _clear.CornerRadius = _sideButton
                ? new CornerRadius(10, 0, 0, 10)
                : new CornerRadius(8);

            _clear.BorderThickness = _sideButton
                ? new Thickness(1, 1, 0, 1)
                : new Thickness(1);

            AutomationProperties.SetName(_clear, name);
            ToolTip.SetTip(_clear, name);
        }

        private void FitMenus(double width)
        {
            var buttonWidth = _sidebar
                ? width
                : Math.Floor((width - 2 * base.ColumnSpacing) / 3);

            // Reserve the same space for the longest caption in every menu.
            var compact = buttonWidth < 146;
            var chevron = buttonWidth >= 34;
            foreach (var menu in new[] { _open, _savedOpen, _phraseOpen })
            {
                if (menu.Content is not Grid caption)
                    continue;

                menu.MinHeight = 24;

                menu.Padding = compact
                    ? new Thickness(1, 3)
                    : new Thickness(8, 3);

                menu.HorizontalContentAlignment = compact
                    ? HorizontalAlignment.Center
                    : HorizontalAlignment.Stretch;

                caption.Children[0].IsVisible = !compact;
                caption.Children[1].IsVisible = chevron;

                caption.ColumnSpacing = !compact
                    ? 6
                    : chevron
                        ? 2
                        : 0;
            }
        }

        private double MenuHeight()
        {
            var root = TopLevel.GetTopLevel(this);
            if (root == null)
                return 560;

            var top = this.TranslatePoint(default, root)?.Y
                ?? root.ClientSize.Height;

            return Math.Min(root.ClientSize.Height * 0.7, top - 16);
        }

        private void ToggleMenu(StudioDropdownView menu, StudioDropdownView other)
        {
            other.CloseMenu();
            _phraseOpen.CloseMenu();
            if (menu.IsMenuOpen)
                menu.CloseMenu();
            else
            {
                var height = MenuHeight();
                _scroll.MaxHeight = Math.Clamp(height - 110, 80, 560);
                _savedScroll.MaxHeight = Math.Clamp(height - 70, 80, 560);
                RenderItems();
                menu.OpenMenu();
                if (_library.RecentEntries.Concat(_library.SavedEntries).SelectMany(entry => entry.Attachments).Any(item => item.Kind == "Resource"))
                    _ = RefreshResourcesAsync();
                ScrollToNewest();
            }
        }

        public async Task InitializeAsync()
        {
            try
            {
                await _library.LoadAsync();
                if (_library.Unfinished is { } draft)
                {
                    Draft.Replace(draft.Attachments);
                    _prompt.Text = draft.Text;
                    _prompt.CaretIndex = draft.Text.Length;
                    if (draft.Attachments.Any(item => item.Kind == "Resource"))
                        await RefreshResourcesAsync();
                }
                Draft.Collect();
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                ShowError("Could not load prompts: " + error.Message);
            }
            UpdateSave();
        }

        public void SetPrompt(TextBox prompt)
        {
            ArgumentNullException.ThrowIfNull(prompt);
            if (_closed || ReferenceEquals(prompt, _prompt))
                return;

            _open.CloseMenu();
            _savedOpen.CloseMenu();
            _phraseOpen.CloseMenu();
            _save.ResetFeedback();
            _prompt.PropertyChanged -= ObserveText;
            _prompt.TextChanged -= OnPromptChanged;
            _prompt = prompt;
            _prompt.PropertyChanged += ObserveText;
            _prompt.TextChanged += OnPromptChanged;
            UpdateSave();
        }

        private void OnPromptChanged(object? sender, TextChangedEventArgs args)
            => UpdateSave();

        public void RecordPost(string instruction)
            => RecordPostForInput(instruction, _prompt);

        public void SetRequestType(PromptRequestModeEnum requestType)
        {
            if (Enum.IsDefined(requestType) == false)
                throw new ArgumentOutOfRangeException(nameof(requestType));
            _requestType = requestType;
        }

        public void RecordPostForInput(string instruction, TextBox input)
            => RecordTypedPost(instruction, input, _requestType);

        public void RecordTypedPost(string instruction, TextBox input, PromptRequestModeEnum requestType, IReadOnlyList<PromptAttachmentDto>? posted = null)
        {
            ArgumentNullException.ThrowIfNull(input);
            posted ??= Draft.Items;
            _library.RecordEntry(new PromptEntryDto(instruction, DateTimeOffset.UtcNow, requestType, posted));
            if (string.Equals(input.Text
                ?? "", instruction, StringComparison.Ordinal) && ReferenceEquals(posted, Draft.Items))
            {
                input.Text = "";
                Draft.Replace(Array.Empty<PromptAttachmentDto>());
            }
            RenderItems();
            Completion = PersistRecentAsync(Completion);
            UpdateSave();
        }

        private async Task PersistRecentAsync(Task previous)
        {
            await previous;

            try
            {
                await _library.SaveRecentAsync();
                Draft.Collect();
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                ShowError("Could not remember recent prompts: " + error.Message);
            }
            UpdateSave();
        }

        public async Task SaveUnfinishedAsync()
        {
            await Completion;

            if (_closed == false)
                await _library.SaveDraftAsync(_prompt.Text
                    ?? "", Draft.Items);
        }

        public void Reset()
        {
            _closed = true;
            _cleared = null;
            Draft.Release();
            _prompt.PropertyChanged -= ObserveText;
            _prompt.TextChanged -= OnPromptChanged;
            _open.CloseMenu();
            _savedOpen.CloseMenu();
            _phraseOpen.CloseMenu();
            _phraseOpen.IsEnabled = false;
            _items.Children.Clear();
            _savedItems.Children.Clear();
            _save.ResetFeedback();
            _clearRecent.IsEnabled = false;
        }

        private void StartSave(string? instruction, bool remove, PromptEntryDto? source = null)
        {
            if (Completion.IsCompleted == false || _closed || source == null && string.IsNullOrWhiteSpace(instruction) && (Draft.Items.Count == 0 || Draft.Change))
                return;

            Completion = SaveAsync(instruction
                ?? "", remove, source);
        }

        private async Task SaveAsync(string instruction, bool remove, PromptEntryDto? source)
        {
            var sourceInput = _prompt;
            _save.IsEnabled = false;
            _clearRecent.IsEnabled = false;
            _items.IsEnabled = false;
            _savedItems.IsEnabled = false;
            _error.IsVisible = false;
            _savedError.IsVisible = false;

            try
            {
                source ??= new PromptEntryDto(instruction, null,
                    Draft.Change
                        ? PromptRequestModeEnum.Project
                        : PromptRequestModeEnum.PromptOnly, Draft.Items);

                await _library.SaveFromRecentAsync(source, remove);
                Draft.Collect();

                if (_closed == false)
                {
                    RenderItems();
                    if (remove == false && ReferenceEquals(sourceInput, _prompt))
                        _save.Confirm();
                }
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                ShowError("Could not update saved prompts: " + error.Message);
            }
            finally
            {
                _items.IsEnabled = true;
                _savedItems.IsEnabled = true;
                UpdateSave();
            }
        }

        private void StartDeleteRecent(PromptEntryDto entry)
        {
            if (Completion.IsCompleted == false || _closed)
                return;

            Completion = DeleteRecentAsync(entry);
        }

        private async Task DeleteRecentAsync(PromptEntryDto entry)
        {
            _save.IsEnabled = false;
            _clearRecent.IsEnabled = false;
            _items.IsEnabled = false;
            _savedItems.IsEnabled = false;
            _error.IsVisible = false;
            _savedError.IsVisible = false;

            try
            {
                await _library.DeleteRecentAsync(entry.Text, entry);
                Draft.Collect();
                if (_closed == false)
                    RenderItems();
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                ShowError("Could not remove recent prompt: " + error.Message);
            }
            finally
            {
                _items.IsEnabled = true;
                _savedItems.IsEnabled = true;
                UpdateSave();
            }
        }

        private void StartClearRecent()
        {
            if (Completion.IsCompleted == false || _closed || _library.RecentEntries.Count == 0)
                return;

            Completion = ClearRecentAsync();
        }

        private async Task ClearRecentAsync()
        {
            _clearRecent.IsEnabled = false;
            _save.IsEnabled = false;
            _items.IsEnabled = false;
            _savedItems.IsEnabled = false;
            _error.IsVisible = false;
            _savedError.IsVisible = false;

            try
            {
                await _library.ClearRecentAsync();
                Draft.Collect();
                if (_closed == false)
                    RenderItems();
            }
            catch (Exception error)
            {
                DiagnosticErrorEvt?.Invoke(error);
                ShowError("Could not clear recent prompts: " + error.Message);
            }
            finally
            {
                _items.IsEnabled = true;
                _savedItems.IsEnabled = true;
                UpdateSave();
            }
        }

        private void RenderItems()
        {
            RenderList(false, _items, _open);
            RenderList(true, _savedItems, _savedOpen);
            ScrollToNewest();
        }

        private void RenderList(bool saved, StackPanel items, StudioDropdownView menu)
        {
            items.Children.Clear();

            var prompts = saved
                ? _library.SavedEntries
                : _library.RecentEntries;

            var now = DateTimeOffset.UtcNow;

            for (var index = 0; index < prompts.Count; index++)
            {
                var entry = prompts[index];
                var instruction = entry.Text;
                if (saved == false && prompts.Count > 1 && index == prompts.Count - 1)
                {
                    items.Children.Add(new Border
                    {
                        Height = 1,
                        Background = StudioTheme.Brush("#456079"),
                        Margin = new Thickness(6, 5)
                    });
                }

                var height = PromptMenuStyle.ItemHeight + (entry.DraftItems.Any()
                    ? 84
                    : 0);

                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 3, Height = height };

                var frame = new Border
                {
                    Background = StudioTheme.Brush("#1A293B"),
                    BorderBrush = StudioTheme.Brush("#334A63"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    IsHitTestVisible = false
                };

                Grid.SetColumnSpan(frame, 2);
                row.Children.Add(frame);
                var text = new ActivityMessageView(string.Join(" ", instruction.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), Brushes.White) { Height = 32, FontSize = 12 };

                var date = saved
                    ? entry.SavedAtUtc
                        ?? entry.SentAtUtc
                    : entry.SentAtUtc;

                var timestamp = new StudioCaptionView
                {
                    Text = PromptTimestampFormatter.Format(date, now),
                    FontSize = 11,
                    Foreground = Brushes.LightSteelBlue,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Left
                };

                var metadata = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 5 };
                var icon = StudioIcons.Create(PromptRequestStyle.Icon(entry.RequestType), new SolidColorBrush(PromptRequestStyle.Accent(entry.RequestType)), 11);
                icon.VerticalAlignment = VerticalAlignment.Center;
                Avalonia.Automation.AutomationProperties.SetName(icon, PromptRequestStyle.Title(entry.RequestType));
                Avalonia.Automation.AutomationProperties.SetAutomationId(icon, "PromptType-" + entry.RequestType);
                metadata.Children.Add(icon);
                Grid.SetColumn(timestamp, 1);
                metadata.Children.Add(timestamp);
                var content = new StackPanel { Spacing = 4 };
                content.Children.Add(metadata);
                if (instruction.Length > 0)
                    content.Children.Add(text);
                if (entry.DraftItems.Any())
                    content.Children.Add(new PromptAttachmentsView(Draft, entry));
                var button = new Button { Content = content, Height = height, MaxHeight = height, VerticalContentAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
                if (instruction.Length > 0)
                    StudioDropdownView.SetPreviewTip(button, instruction);

                button.Click += (_, _) =>
                {
                    Draft.Replace(entry.DraftItems);
                    _prompt.Text = instruction;
                    menu.CloseMenu();
                    _prompt.Focus();
                    _prompt.CaretIndex = instruction.Length;
                };

                row.Children.Add(button);
                var actions = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 3, 4, 0) };
                var removeSaved = saved;

                var description = removeSaved
                    ? "Delete saved prompt"
                    : "Remove recent prompt";

                var delete = StudioIcons.CloseButton(Brushes.LightSteelBlue, 26, 14);
                delete.CornerRadius = new CornerRadius(8);
                ToolTip.SetTip(delete, description);
                Avalonia.Automation.AutomationProperties.SetName(delete, description);

                delete.Click += (_, _) =>
                {
                    if (removeSaved)
                        StartSave(instruction, true, entry);
                    else
                        StartDeleteRecent(entry);
                };

                actions.Children.Add(delete);
                if (saved == false)
                {
                    if (_library.IsSaved(entry) == false)
                    {
                        var save = new Button { Content = StudioIcons.Create(StudioIcons.Save, Brushes.LightSteelBlue, 14), Width = 26, Height = 26, MinHeight = 0, Padding = new Thickness(4) };
                        ToolTip.SetTip(save, "Save this prompt");
                        Avalonia.Automation.AutomationProperties.SetName(save, "Save this prompt");
                        save.Click += (_, _) => StartSave(instruction, false, entry);
                        actions.Children.Add(save);
                    }
                    else
                    {
                        var savedIcon = StudioIcons.Create(StudioIcons.Check, Brushes.LightGreen, 16);
                        savedIcon.Height = 26;
                        savedIcon.Margin = new Thickness(5, 0);
                        ToolTip.SetTip(savedIcon, "Already saved");
                        Avalonia.Automation.AutomationProperties.SetName(savedIcon, "Already saved");
                        actions.Children.Add(savedIcon);
                    }
                }
                Grid.SetColumn(actions, 1);
                row.Children.Add(actions);
                items.Children.Add(row);
            }
            if (prompts.Count == 0)
            {
                var empty = saved
                    ? "No saved prompts. Use Save draft or save a recent entry."
                    : "Your latest 20 successfully posted prompts appear here across app restarts.";

                items.Children.Add(new TextBlock { Text = empty, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSlateGray, Margin = new Thickness(8) });
            }
        }

        private void ScrollToNewest()
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_closed == false && _open.IsMenuOpen)
                    _scroll.ScrollToEnd();
                if (_closed == false && _savedOpen.IsMenuOpen)
                    _savedScroll.ScrollToEnd();
            }, DispatcherPriority.Loaded);
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _savedError.Text = message;
            _error.IsVisible = true;
            _savedError.IsVisible = true;
            FailedEvt?.Invoke(message);
            if (_closed == false && _savedOpen.IsMenuOpen == false)
                _open.OpenMenu();
        }

        private void UpdateSave()
        {
            var populated = Draft.Items.Count > 0 || string.IsNullOrEmpty(_prompt.Text) == false;
            if (CanUndoClear && populated)
            {
                _cleared = null;
                Draft.ForgetClear();
                PresentClear();
            }

            var editing = _phraseBook.IsEditing;
            _open.IsEnabled = editing == false && _library.IsBusy == false && _closed == false;
            _savedOpen.IsEnabled = _open.IsEnabled;
            _clear.IsEnabled = !_posting && _open.IsEnabled && (populated || CanUndoClear);
            _save.IsEnabled = !_posting && editing == false && _library.IsBusy == false && (string.IsNullOrWhiteSpace(_prompt.Text) == false || Draft.Items.Count > 0 && Draft.Change == false) && _closed == false;
            _clearRecent.IsEnabled = editing == false && _library.IsBusy == false && _library.RecentEntries.Count != 0 && _closed == false;
        }
    }
}
