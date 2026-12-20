using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Edits the agent catalogue, including ordering, availability and patch preferences.</summary>
    internal sealed class AgentManagerView : Border, IDisposable
    {
        private readonly List<AgentDefinitionDto> _agents;
        private readonly List<string> _tags;

        private readonly TextBox _name = new();
        private readonly TextBox _url = new();
        private readonly TextBox _description = new();

        private readonly ToggleButton _enabled = new()
        {
            Width = 120, Height = 32, MinHeight = 0, FontSize = 12,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(13, 4),
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1)
        };

        private readonly Button _remove = new()
        {
            Content = StudioIcons.Label("Remove agent", StudioIcons.Bin, 14, 6),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Width = 120, Height = 32, MinHeight = 0, Padding = new Thickness(10, 5),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };

        private readonly Grid _identityRow = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 12, RowSpacing = 10 };
        private readonly Grid _identity = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 9, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly StackPanel _leftActions = new() { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBox _reason = new();
        private readonly TextBox _usage = new();
        private readonly TextBox _notes = new();
        private readonly AgentRatingsModel _ratings = new();
        private readonly WrapPanel _tagChoices = new() { Orientation = Orientation.Horizontal };
        private readonly TextBox _newTag = new() { Watermark = "New tag", MinWidth = 90 };
        private readonly TextBlock _error = new() { Foreground = Brushes.Salmon, TextWrapping = TextWrapping.Wrap };

        private readonly Button _save = new()
        {
            Content = StudioIcons.Label("Save & close", StudioIcons.Save, 14, 6)
        };

        private readonly StackPanel _form = new() { Spacing = 7 };
        private readonly AgentOrderView _order = new();
        private int _selected = -1;
        private readonly AgentRatingsView _ratingsView;
        private readonly Grid _detailColumns = Columns();
        private readonly Border _details;
        private readonly Border _tagsCard;

        private readonly ToggleButton _resourceRole = new()
        {
            Height = 40, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1)
        };

        private readonly Button _generalTab = SettingsTab("General");
        private readonly Button _integrationTab = SettingsTab("Integration");
        private readonly Button _ratingsTab = SettingsTab("Ratings & notes");
        private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        private readonly Grid _integrationCard = Columns();
        private readonly Grid _ratingsCard = Columns();
        private readonly StackPanel _reasonField;
        private readonly ThinScrollView _scroll;

        private readonly AgentDiffFormatView _diffFormat = new();
        private readonly AgentUploadSizeView _uploadSize = new();
        private readonly Viewbox _editorIcon = new() { Width = 24, Height = 24 };
        private readonly StudioCaptionView _editorTitle = new() { IsHeading = true, FontSize = 18, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly SleepIndicatorView _sleep = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        private readonly HashSet<string> _sleepingIds = new(StringComparer.OrdinalIgnoreCase);
        private bool _presentationActive = true;
        private bool _disposed;
        private string _headerKey = "";
        private bool _stacked;

        public event Action<AgentCatalogDto>? SaveRequestedEvt;
        public event Action? CloseRequestedEvt;
        public event Action<AgentDefinitionDto>? RemoveRequestedEvt;

        public AgentManagerView(AgentCatalogDto catalog, string? error = null)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            _agents = catalog.Agents.ToList();

            _tags = DevelopmentSwitches.GlobalAgentTagsEnabled
                ? catalog.Tags.ToList()
                : new List<string>();

            foreach (var agent in _agents)
                _ratings.Load(agent);
            _ratingsView = new AgentRatingsView(_ratings);
            base.Background = StudioTheme.Brush("#101C2C");
            // The live dialog adds an eight-DIP inset around this content.
            base.Padding = new Thickness(18);
            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
            var heading = new StackPanel { Spacing = DialogLayout.SectionGap, Margin = new Thickness(0, 0, 0, DialogLayout.SectionGap) };
            var title = StudioIcons.OverlayTitle("Agent settings", StudioIcons.Agent);
            AutomationProperties.SetAutomationId(title, "AgentSettingsTitle");

            var close = StudioIcons.CloseButton(Brushes.LightSteelBlue, 30, 15);
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(close, "Close agent settings");
            ToolTip.SetTip(close, "Close without saving");
            ActionButtonStyle.Green(_save);
            ActionButtonStyle.DestructiveEntry(_remove);
            AutomationProperties.SetAutomationId(close, "AgentSettingsClose");
            AutomationProperties.SetAutomationId(_save, "AgentSettingsSave");
            close.Click += (_, _) => CloseRequestedEvt?.Invoke();
            _save.Click += (_, _) => Save();
            var titleRow = DialogLayout.Header(title, close);
            var cancel = DialogLayout.Cancel(() => CloseRequestedEvt?.Invoke());
            AutomationProperties.SetAutomationId(cancel, "AgentSettingsCancel");
            var actions = DialogLayout.Management(_remove, cancel, _save);
            var footerContent = new StackPanel { Spacing = 8 };
            footerContent.Children.Add(_error);
            footerContent.Children.Add(actions);

            var footer = new Border
            {
                Padding = new Thickness(0, DialogLayout.SectionGap, 0, 0),
                Child = footerContent
            };

            AutomationProperties.SetAutomationId(footer, "AgentSettingsFooter");
            Grid.SetRow(footer, 2);
            layout.Children.Add(footer);

            var add = new Button
            {
                Content = StudioIcons.Label("Add agent", StudioIcons.Add, 14, 6), FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };

            ActionButtonStyle.Regular(add);
            AutomationProperties.SetAutomationId(add, "AgentSettingsAdd");
            ((StudioCaptionView)((Panel)add.Content!).Children.OfType<TextBlock>().Single()).SharedBaseline = true;
            _order.SetTrailingAction(add);
            heading.Children.Add(titleRow);
            var titleDivider = DialogLayout.Divider();
            AutomationProperties.SetAutomationId(titleDivider, "AgentSettingsTitleDivider");
            heading.Children.Add(titleDivider);
            heading.Children.Add(_order);
            _order.MoveRequestedEvt += Reorder;
            _order.SelectedEvt += SelectAgent;
            layout.Children.Add(heading);

            _form.Children.Add(Field("Name", _name, heading: true));
            _form.Children.Add(Field("Website URL", _url));
            _form.Children.Add(Field("Description", _description, true));
            _detailColumns.Children.Add(_form);
            var role = new StackPanel { Spacing = 6 };
            role.Children.Add(Heading("Resources"));
            AutomationProperties.SetAutomationId(_resourceRole, "AgentPreferResources");
            AutomationProperties.SetName(_resourceRole, "Mainly for resources");
            SetSwitchPalette(_resourceRole, "", "#121E2E", "#33465F", "#B7C7DA", "#20334A", "#28425F");
            SetSwitchPalette(_resourceRole, "Checked", "#121E2E", "#33465F", "#B7C7DA", "#20334A", "#28425F");
            _resourceRole.IsCheckedChanged += (_, _) => UpdateResourceRole();
            UpdateResourceRole();
            role.Children.Add(_resourceRole);
            role.Children.Add(Hint("Use this for agents you mainly ask to create artwork, sounds or other files. Studio adds a resource icon beside the agent’s name and warns you before you send a game change request. You can still send it."));
            _reasonField = Field("Disabled reason", _reason, true, true);
            role.Children.Add(_reasonField);
            AddSecondColumn(_detailColumns, role);
            _ratingsCard.Children.Add(_ratingsView);
            var notes = Field("Notes", _notes, true, true, heading: true);
            _notes.Height = 244;
            AddSecondColumn(_ratingsCard, notes);
            var detailContent = new StackPanel { Spacing = 14 };
            _identity.Children.Add(_editorIcon);
            Grid.SetColumn(_editorTitle, 1);
            _identity.Children.Add(_editorTitle);
            AutomationProperties.SetAutomationId(_sleep, "AgentSettingsSleep");
            _enabled.HorizontalAlignment = HorizontalAlignment.Left;
            _leftActions.Children.Add(_sleep);
            _leftActions.Children.Add(_enabled);
            _identityRow.Children.Add(_identity);
            Grid.SetColumn(_leftActions, 1);
            _identityRow.Children.Add(_leftActions);
            Grid.SetColumn(_tabs, 2);
            _identityRow.Children.Add(_tabs);
            foreach (var tab in new[] { _generalTab, _integrationTab, _ratingsTab })
            {
                tab.Click += (_, _) => SelectTab(tab);
                var tabBody = new Grid();
                tabBody.Children.Add(tab);
                _tabs.Children.Add(new StudioTabHeaderView(tabBody, false));
                tabBody.Height = 39;
                tab.Padding = new Thickness(15, 4);
            }

            AutomationProperties.SetAutomationId(_remove, "AgentSettingsRemove");
            ToolTip.SetTip(_remove, "Remove this agent from Studio and agents.xml after confirmation.");

            _remove.Click += (_, _) =>
            {
                if (_selected >= 0)
                    RemoveRequestedEvt?.Invoke(_agents[_selected]);
            };

            SetSwitchPalette(_enabled, "", "#121E2E", "#33465F", "#B7C7DA", "#20334A", "#28425F");
            SetSwitchPalette(_enabled, "Checked", "#113129", "#28634D", "#78E7B3", "#184537", "#205845");
            _tabs.VerticalAlignment = VerticalAlignment.Bottom;
            _identity.VerticalAlignment = VerticalAlignment.Center;
            var identityDivider = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Background = StudioTheme.Brush("#2A4058") };
            AutomationProperties.SetAutomationId(identityDivider, "AgentSettingsIdentityDivider");
            detailContent.Children.Add(new Grid { Children = { identityDivider, _identityRow } });

            _enabled.Click += (_, _) =>
            {
                if (_selected >= 0)
                    _order.SetDisabled(_agents[_selected].Id, _enabled.IsChecked != true);
                UpdateEnabledAction();
                UpdateSleep();
            };

            var identityHeader = new Border
            {
                Child = detailContent, Padding = new Thickness(14, 14, 14, 0)
            };

            AutomationProperties.SetAutomationId(identityHeader, "AgentSettingsIdentityHeader");
            var cardLayout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            cardLayout.Children.Add(identityHeader);

            var tagContent = new StackPanel { Spacing = 10 };
            tagContent.Children.Add(new TextBlock { Text = "Global tags", FontSize = 16, FontWeight = FontWeight.SemiBold });
            tagContent.Children.Add(new TextBlock { Text = "Tick to assign to this agent · × removes a tag everywhere", TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.LightSlateGray });
            tagContent.Children.Add(_tagChoices);
            var newTagRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
            var createTag = new Button { Content = StudioIcons.Label("Add tag", StudioIcons.Add) };
            ActionButtonStyle.Regular(createTag);
            createTag.Click += (_, _) => AddTag();
            newTagRow.Children.Add(_newTag);
            Grid.SetColumn(createTag, 1);
            newTagRow.Children.Add(createTag);
            tagContent.Children.Add(newTagRow);
            _tagsCard = Card(tagContent);
            _tagsCard.IsVisible = DevelopmentSwitches.GlobalAgentTagsEnabled;
            var body = new StackPanel { Spacing = 16 };
            body.Children.Add(_detailColumns);
            var integration = new StackPanel { Spacing = 6 };
            integration.Children.Add(PatchFormatHeading());
            integration.Children.Add(_diffFormat);
            integration.Children.Add(Hint("Choose how this agent should describe edits to game files."));
            var uploadSizeSection = new StackPanel { Spacing = 10, IsVisible = false };
            uploadSizeSection.Children.Add(new Border
            {
                Height = 1, Background = StudioTheme.Brush("#33465F"), Margin = new Thickness(0, 6)
            });
            uploadSizeSection.Children.Add(_uploadSize);
            integration.Children.Add(uploadSizeSection);
            _diffFormat.SelectionChangedEvt += () => _uploadSize.SetFormat(AgentDiffFormats.Resolve(_diffFormat.Selected));
            _integrationCard.Children.Add(integration);
            var usage = Field("Usage instruction", _usage, true, true, heading: true);
            _usage.Height = 126;
            usage.Children.Add(Hint("Shown in the agent tooltip. This text stays out of the prompt."));
            AddSecondColumn(_integrationCard, usage);
            AutomationProperties.SetAutomationId(_integrationCard, "AgentIntegration");
            body.Children.Add(_integrationCard);
            body.Children.Add(_ratingsCard);
            body.Children.Add(_tagsCard);

            _scroll = new ThinScrollView(body, Orientation.Vertical) { Margin = new Thickness(14) };
            Grid.SetRow(_scroll, 1);
            cardLayout.Children.Add(_scroll);
            SelectTab(_generalTab);
            _details = Card(cardLayout);
            _details.Padding = default;
            AutomationProperties.SetAutomationId(_details, "AgentSettingsCard");
            Grid.SetRow(_details, 1);
            layout.Children.Add(_details);
            _error.Text = error;
            _error.IsVisible = string.IsNullOrWhiteSpace(error) == false;
            base.Child = layout;
            add.Click += (_, _) => ShowAddAgent();

            void ShowAddAgent()
            {
                if (!CommitCurrent())
                    return;

                var name = new TextBox { MaxLength = 100 };
                var website = new TextBox { Watermark = "https://" };
                var editor = new StackPanel { MaxWidth = 460, Spacing = 14 };
                AutomationProperties.SetAutomationId(editor, "AgentSettingsNew");
                editor.Children.Add(Heading("Add agent"));
                editor.Children.Add(Field("Name", name));
                editor.Children.Add(Field("Website URL", website));
                var back = new Button { Content = StudioIcons.Label("Back", StudioIcons.LeftArrow) };
                ActionButtonStyle.Neutral(back);
                var accept = new Button { Content = StudioIcons.Label("Add agent", StudioIcons.Add) };
                ActionButtonStyle.Green(accept);
                AutomationProperties.SetAutomationId(accept, "AgentSettingsConfirmAdd");
                var entry = new ThinScrollView(editor, Orientation.Vertical);
                Grid.SetRow(entry, 1);
                layout.Children.Add(entry);
                _details.IsVisible = _order.IsVisible = actions.IsVisible = false;
                _error.IsVisible = false;
                name.Focus();

                void Finish()
                {
                    layout.Children.Remove(entry);
                    _details.IsVisible = _order.IsVisible = actions.IsVisible = true;
                    _error.IsVisible = false;
                    add.Focus();
                }

                back.Click += (_, _) => Finish();

                accept.Click += (_, _) =>
                {
                    if (!AddAgent(Text(name).Trim(), Text(website).Trim()))
                        return;

                    Finish();
                    SelectTab(_generalTab);
                    _name.Focus();
                };

                editor.Children.Add(DialogLayout.Selection(back, accept));
            }


            base.DetachedFromVisualTree += (_, _) => Dispose();
            base.SizeChanged += (_, _) => UpdateDetailsLayout();

            _name.TextChanged += (_, _) => _editorTitle.Text = string.IsNullOrWhiteSpace(_name.Text)
                ? "Agent details"
                : _name.Text;

            var initial = _agents.FindIndex(agent => agent.Disabled == false || _order.ShowDisabledAgents);

            RefreshEditor(initial);
        }

        public void SetSleepingAgents(IReadOnlyCollection<string> ids, bool visible)
        {
            ArgumentNullException.ThrowIfNull(ids);
            if (_disposed)
                return;

            _sleepingIds.Clear();
            _sleepingIds.UnionWith(ids);
            _presentationActive = visible;
            UpdateSleep();
        }

        public void RemoveAgent(string id)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            var index = _agents.FindIndex(agent => agent.Id == id);
            if (_disposed || index < 0)
                return;
            if (_selected >= 0 && _agents[_selected].Id != id && CommitCurrent() == false)
                return;

            var selectedId = _selected >= 0
                ? _agents[_selected].Id
                : null;

            _agents.RemoveAt(index);
            _sleepingIds.Remove(id);
            var selected = _agents.FindIndex(agent => agent.Id == selectedId);
            if (selected < 0)
                selected = Math.Min(index, _agents.Count - 1);
            RefreshEditor(selected);
        }

        public void SetSaving(bool saving)
            => base.IsEnabled = saving == false;

        public void ShowError(string message)
        {
            _error.Text = message;
            _error.IsVisible = string.IsNullOrWhiteSpace(message) == false;
        }

        private static void SetSwitchPalette(ToggleButton toggle, string state, string fill, string border, string foreground, string hover, string pressed)
        {
            foreach (var interaction in new[] { "", "PointerOver", "Pressed" })
            {
                var background = interaction switch
                {
                    "PointerOver" => hover,
                    "Pressed" => pressed,
                    _ => fill
                };

                var suffix = state + interaction;
                toggle.Resources["ToggleButtonBackground" + suffix] = StudioTheme.Brush(background);
                toggle.Resources["ToggleButtonBorderBrush" + suffix] = StudioTheme.Brush(border);
                toggle.Resources["ToggleButtonForeground" + suffix] = StudioTheme.Brush(foreground);
            }
        }

        private void UpdateEnabledAction()
        {
            var enabled = _enabled.IsChecked == true;
            _reasonField.IsVisible = !enabled;

            var state = enabled
                ? "Checked"
                : "";

            _enabled.Background = _enabled.Resources["ToggleButtonBackground" + state] as IBrush
                ?? throw new InvalidOperationException(
                    "The agent power-control palette is incomplete.");

            _enabled.BorderBrush = _enabled.Resources["ToggleButtonBorderBrush" + state] as IBrush
                ?? throw new InvalidOperationException(
                    "The agent power-control palette is incomplete.");

            _enabled.Foreground = _enabled.Resources["ToggleButtonForeground" + state] as IBrush
                ?? throw new InvalidOperationException(
                    "The agent power-control palette is incomplete.");

            var track = SwitchTrack(enabled, StudioTheme.Brush("#1D9468"), StudioTheme.Brush("#48CC96"));

            var label = new StudioCaptionView
            {
                FontSize = 12, FontWeight = FontWeight.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Text = enabled
                    ? "Enabled"
                    : "Disabled"
            };

            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            content.Children.Add(track);
            Grid.SetColumn(label, 1);
            content.Children.Add(label);
            _enabled.Content = content;
            AutomationProperties.SetName(_enabled, "Agent enabled");
            ToolTip.SetTip(_enabled, _enabled.IsChecked != true
                ? "Show this agent in the main agent buttons after saving."
                : "Hide this agent from the main agent buttons after saving. It remains editable here.");
        }

        private void UpdateSleep()
        {
            _order.SetSleepingAgents(_sleepingIds, _disposed == false && _presentationActive);
            _sleep.SetActive(_disposed == false && _presentationActive && _selected >= 0
                && _enabled.IsChecked == true && _sleepingIds.Contains(_agents[_selected].Id));
        }

        private static StackPanel Field(string caption, TextBox control, bool optional = false, bool multiline = false, bool heading = false)
        {
            control.AcceptsReturn = multiline;

            control.TextWrapping = multiline
                ? TextWrapping.Wrap
                : TextWrapping.NoWrap;

            if (multiline)
            {
                control.Height = 64;
                control.VerticalContentAlignment = VerticalAlignment.Top;
            }

            control.TextChanged += (_, _) =>
            {
                if (multiline == false && control.Text is { } text && (text.Contains('\r') || text.Contains('\n')))
                    control.Text = text.ReplaceLineEndings(" ");
            };

            AutomationProperties.SetAutomationId(control, "AgentDetail-" + caption.Replace(" ", ""));
            var field = new StackPanel { Spacing = 6 };
            var label = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            label.Children.Add(heading
                ? Heading(caption)
                : new TextBlock { Text = caption, FontSize = 11, Foreground = Brushes.LightSlateGray });
            if (optional)
            {
                var hint = new TextBlock { Text = "optional", FontSize = 11, FontStyle = FontStyle.Italic, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.LightSlateGray, HorizontalAlignment = HorizontalAlignment.Right };
                Grid.SetColumn(hint, 1);
                label.Children.Add(hint);
            }
            field.Children.Add(label);
            field.Children.Add(control);

            return field;
        }

        internal static Grid PatchFormatHeading()
            => StudioIcons.Title("Patch format", StudioIcons.FileDiff, 16);

        private static StudioCaptionView Heading(string title)
            => new() { Text = title, IsHeading = true, FontSize = 15, FontWeight = FontWeight.SemiBold };

        private static TextBlock Hint(string message)
            => new() { Text = message, Foreground = Brushes.LightSteelBlue, FontSize = 12, TextWrapping = TextWrapping.Wrap };

        private static Grid Columns()
            => new() { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 24, RowSpacing = 16 };

        private static void AddSecondColumn(Grid grid, Control child)
        {
            Grid.SetColumn(child, 1);
            grid.Children.Add(child);
        }

        private static Border SwitchTrack(bool enabled, IBrush fill, IBrush border)
        {
            var thumb = new Border
            {
                Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Brushes.White,
                HorizontalAlignment = enabled
                    ? HorizontalAlignment.Right
                    : HorizontalAlignment.Left
            };


            return new Border
            {
                Width = 36, Height = 20, Padding = new Thickness(2), CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1), Child = thumb, VerticalAlignment = VerticalAlignment.Center,
                Background = enabled
                    ? fill
                    : StudioTheme.Brush("#41516A"),
                BorderBrush = enabled
                    ? border
                    : StudioTheme.Brush("#657792")
            };
        }

        private void UpdateResourceRole()
        {
            var preferred = _resourceRole.IsChecked == true;
            var accent = PromptRequestStyle.ResourceBrush;

            var track = SwitchTrack(preferred, accent, accent);

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
            var label = StudioIcons.Label("Mainly for resources", StudioIcons.ResourceTiles, 16, 8);
            label.Children[0] = StudioIcons.Create(StudioIcons.ResourceTiles, accent, 16);
            row.Children.Add(label);
            Grid.SetColumn(track, 1);
            row.Children.Add(track);
            _resourceRole.Content = row;
            _order.ShowResourcePreference(preferred);
        }

        private static Button SettingsTab(string title)
        {
            var button = StudioTabHeaderView.SelectButton(new StudioCaptionView
            {
                Text = title, VerticalAlignment = VerticalAlignment.Center
            });

            AutomationProperties.SetName(button, title);

            return button;
        }

        private void SelectTab(Button tab)
        {
            foreach (var header in _tabs.Children.OfType<StudioTabHeaderView>())
            {
                var selected = ((Grid)header.Child!).Children.Contains(tab);
                header.SetSelected(selected);
                if (!selected)
                    header.Margin = new Thickness(0, 3, 0, 0);
            }
            _detailColumns.IsVisible = tab == _generalTab;
            _integrationCard.IsVisible = tab == _integrationTab;
            _ratingsCard.IsVisible = tab == _ratingsTab;
            _tagsCard.IsVisible = DevelopmentSwitches.GlobalAgentTagsEnabled && tab == _generalTab;
            _scroll.Viewer.Offset = default;
        }

        private void UpdateDetailsLayout()
        {
            var stacked = base.Bounds.Width < 780;
            if (_stacked == stacked)
                return;

            _stacked = stacked;
            foreach (var page in new[] { _detailColumns, _integrationCard, _ratingsCard })
            {
                page.ColumnDefinitions = new ColumnDefinitions(stacked
                    ? "*"
                    : "*,*");

                page.RowDefinitions = new RowDefinitions(stacked
                    ? "Auto,Auto"
                    : "Auto");

                Grid.SetColumn(page.Children[1], stacked
                    ? 0
                    : 1);
                Grid.SetRow(page.Children[1], stacked
                    ? 1
                    : 0);
            }

            _identityRow.ColumnDefinitions = new ColumnDefinitions(stacked
                ? "*,Auto"
                : "*,Auto,Auto");

            _identityRow.RowDefinitions = new RowDefinitions(stacked
                ? "Auto,Auto"
                : "Auto");

            _leftActions.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(_leftActions, stacked
                ? 0
                : 1);
            Grid.SetRow(_leftActions, stacked
                ? 1
                : 0);
            Grid.SetColumnSpan(_identity, stacked
                ? 2
                : 1);
            Grid.SetColumn(_tabs, stacked
                ? 1
                : 2);
            Grid.SetRow(_tabs, stacked
                ? 1
                : 0);
        }

        private bool CommitCurrent()
        {
            if (_selected < 0 || _selected >= _agents.Count)
                return true;

            try
            {
                var old = _agents[_selected];

                var tags = _tagChoices.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<CheckBox>())
                    .Where(choice => choice.IsChecked == true).Select(choice => choice.Content).OfType<string>();

                _agents[_selected] = new AgentDefinitionDto(
                    old.Id, Text(_name).Trim(), old.IconSource, Text(_url).Trim(),
                    Text(_description), _enabled.IsChecked != true, Text(_reason), tags,
                    Text(_usage), Text(_notes), _ratings.Snapshot(old.Id), _diffFormat.Selected, _uploadSize.SelectedBytes)
                {
                    PreferForResources = _resourceRole.IsChecked == true
                };

                return true;
            }
            catch (Exception error)
            {
                ShowError(error.Message);

                return false;
            }
        }

        private static string Text(TextBox field)
            => (field.Text
                ?? "").ReplaceLineEndings(field.AcceptsReturn
                    ? "\n"
                    : " ");

        public void SetUploadPreviewError(string? name, string message)
            => _uploadSize.SetError(name, message);

        public void SetUploadPreview(GameStudio.Engine.SourceExportDto? source, string? projectName)
            => _uploadSize.SetSource(source, projectName);

        internal GameDialogView CreateDialog()
        {
            var dialog = new GameDialogView("Agent settings", this, () => IsEnabled == false);
            dialog.CardWidth = 1220;
            base.MaxHeight = 800;
            dialog.UseContentLayout();
            Background = Brushes.Transparent;

            return dialog;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _sleep.SetActive(false);
            if (_editorIcon.Child is IDisposable icon)
                icon.Dispose();
            _editorIcon.Child = null;
            _order.Dispose();
            _uploadSize.Dispose();
        }

        private static Border Card(Control content)
            => new()
            {
                Child = content, Padding = new Thickness(14), CornerRadius = new CornerRadius(10),
                Background = StudioTheme.Brush("#0C1726"),
                BorderBrush = StudioTheme.Brush("#2A4058"), BorderThickness = new Thickness(1)
            };

        internal void SelectAgent(string id)
        {
            var selected = _agents.FindIndex(agent => agent.Id == id);
            if (selected < 0 || CommitCurrent() == false)
                return;
            RefreshEditor(selected);
        }

        private void RefreshEditor(int selected)
        {
            _order.SetAgents(_agents);
            _selected = selected;
            _details.IsEnabled = selected >= 0;
            _remove.IsEnabled = selected >= 0;
            _order.SetSelected(selected >= 0
                ? _agents[selected].Id
                : null);

            _ratingsView.ShowAgent(selected >= 0
                ? _agents[selected].Id
                : null);
            if (selected >= 0)
            {
                var agent = _agents[selected];
                _name.Text = agent.Name;
                _url.Text = agent.Url;
                _description.Text = agent.Description;
                _enabled.IsChecked = !agent.Disabled;
                _reason.Text = agent.DisabledReason;
                _usage.Text = agent.UsageInstruction;
                _notes.Text = agent.Notes;
                _resourceRole.IsChecked = agent.PreferForResources;
                _diffFormat.Select(agent.DiffFormat);
                _uploadSize.Select(agent.MaxProjectPartBytes);
                var key = agent.Id + "|" + agent.Url + "|" + agent.IconSource;
                if (_headerKey != key)
                {
                    if (_editorIcon.Child is IDisposable icon)
                        icon.Dispose();
                    _editorIcon.Child = null;
                    _editorIcon.Child = _order.CreateIcon(agent);
                    _headerKey = key;
                }
                RenderTags(agent);
            }
            else
            {
                foreach (var field in new[]
                {
                    _name,
                    _url,
                    _description,
                    _reason,
                    _usage,
                    _notes
                })
                    field.Text = "";
                _enabled.IsChecked = true;
                _resourceRole.IsChecked = false;
                _diffFormat.Select(AgentDiffFormatEnum.Default);
                _uploadSize.Select(null);
                _editorTitle.Text = "Select an agent";
                if (_editorIcon.Child is IDisposable icon)
                    icon.Dispose();
                _editorIcon.Child = null;
                _headerKey = "";
                RenderTags(null);
            }
            UpdateEnabledAction();
            UpdateSleep();
        }

        private void RenderTags(AgentDefinitionDto? agent)
        {
            _tagChoices.Children.Clear();
            foreach (var tag in _tags)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 5) };
                row.Children.Add(new CheckBox { Content = tag, IsChecked = agent?.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase) == true, IsEnabled = agent != null, FontSize = 12 });
                var remove = StudioIcons.CloseButton(Brushes.LightSteelBlue, 22, 12);
                remove.CornerRadius = new CornerRadius(6);
                ActionButtonStyle.DangerIcon(remove, 22);
                remove.Margin = new Thickness(3, 0);
                ToolTip.SetTip(remove, "Remove tag from all agents");
                remove.Click += (_, _) => RemoveTag(tag);
                row.Children.Add(remove);
                _tagChoices.Children.Add(row);
            }
        }

        private void Reorder(string id, int insertion)
        {
            if (CommitCurrent() == false)
                return;

            var from = _agents.FindIndex(agent => agent.Id == id);
            if (from < 0 || insertion < 0 || insertion > _agents.Count)
                return;

            var selectedId = _selected >= 0
                ? _agents[_selected].Id
                : null;

            var target = insertion > from
                ? insertion - 1
                : insertion;

            var agent = _agents[from];
            _agents.RemoveAt(from);
            _agents.Insert(target, agent);
            RefreshEditor(_agents.FindIndex(item => item.Id == selectedId));
        }

        private bool AddAgent(string name, string url)
        {
            var agent = new AgentDefinitionDto("agent-" + Guid.NewGuid().ToString("N"), name, "favicon", url, "", false, "", Array.Empty<string>());

            try
            {
                AgentCatalogStore.Validate(new AgentCatalogDto(_agents.Append(agent).ToList(), _tags));
            }
            catch (System.IO.InvalidDataException error)
            {
                ShowError(error.Message);

                return false;
            }

            _agents.Add(agent);
            RefreshEditor(_agents.Count - 1);

            return true;
        }

        private void AddTag()
        {
            if (CommitCurrent() == false)
                return;

            var tag = _newTag.Text?.Trim()
                ?? "";

            if (tag.Length == 0 || tag.Length > 48 || _tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                ShowError("Choose a unique tag of 1–48 characters.");

                return;
            }

            _tags.Add(tag);
            _newTag.Text = "";
            RefreshEditor(_selected);
        }

        private void RemoveTag(string tag)
        {
            if (CommitCurrent() == false)
                return;

            _tags.Remove(tag);
            for (var index = 0; index < _agents.Count; index++)
            {
                var old = _agents[index];

                _agents[index] = new AgentDefinitionDto(old.Id, old.Name, old.IconSource, old.Url,
                    old.Description, old.Disabled, old.DisabledReason, old.Tags.Where(value => string.Equals(value, tag, StringComparison.OrdinalIgnoreCase) == false),
                    old.UsageInstruction, old.Notes, old.Ratings, old.DiffFormat, old.MaxProjectPartBytes)
                {
                    PreferForResources = old.PreferForResources
                };
            }

            RefreshEditor(_selected);
        }

        private void Save()
        {
            if (CommitCurrent() == false)
                return;

            try
            {
                var catalog = new AgentCatalogDto(_agents, _tags);
                AgentCatalogStore.Validate(catalog);
                SaveRequestedEvt?.Invoke(catalog);
            }
            catch (Exception error)
            {
                ShowError(error.Message);
            }
        }
    }
}
