using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    /// <summary>Presents the current activity list and routes actions to their owners.</summary>
    internal sealed class ActivitiesView : Grid, IDisposable
    {
        private readonly StackPanel _items;
        private readonly StackPanel _toolbar;
        private readonly Button _cancelAll;
        private readonly Button _checkPages;
        private readonly CancellationTokenSource _faviconLifetime = new();

        private readonly HttpClient _faviconClient = new(new HttpClientHandler
        {
            UseCookies = false, AutomaticDecompression = DecompressionMethods.All, MaxConnectionsPerServer = 2
        }) { Timeout = TimeSpan.FromSeconds(6) };

        private readonly TextBlock _notice = new() { FontSize = 11, Foreground = Brushes.LightSalmon, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        private readonly List<ActivityCardView> _cards = new();
        private readonly Dictionary<string, bool> _failureExpansion = new(StringComparer.Ordinal);
        private readonly CardArrivalTracker _failureArrivals = new(StringComparer.Ordinal);
        private readonly CardArrivalTracker _cardArrivals = new(StringComparer.Ordinal);
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
        private IReadOnlyList<DiffActivityDto> _snapshot = Array.Empty<DiffActivityDto>();
        private string _projectId = "";
        private bool _active;
        private bool _actionBusy;
        private bool _pageAvailable;
        private bool _disposed;

        public CardPageView Page { get; }

        public event Func<ActivityActionRequestDto, Task>? ActionRequestedEvt;
        public event Action? LayoutRequestedEvt;

        public ActivitiesView(ActivityPresentationEnum presentation)
        {
            if (Enum.IsDefined(presentation) == false)
                throw new ArgumentOutOfRangeException(nameof(presentation));

            _items = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8, VerticalAlignment = VerticalAlignment.Stretch
            };

            _cancelAll = new Button { Content = StudioIcons.Label("Cancel all", StudioIcons.Stop, 12, 4), IsVisible = false, IsEnabled = false };
            ActionButtonStyle.Compact(_cancelAll);
            Avalonia.Automation.AutomationProperties.SetName(_cancelAll, "Cancel all");
            _cancelAll.Click += async (_, _) => await RequestAsync(new ActivityActionRequestDto(_projectId, "", ActivityActionEnum.CancelAll));
            _checkPages = new Button { Content = StudioIcons.Label("Check pages", StudioIcons.CheckPages, 14, 4), IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
            ActionButtonStyle.Compact(_checkPages);
            Avalonia.Automation.AutomationProperties.SetName(_checkPages, "Check pages");
            Avalonia.Automation.AutomationProperties.SetAutomationId(_checkPages, "ActivityCheckPages");
            ToolTip.SetTip(_checkPages, "Check the visible agent page and this game's waiting agents. May expand code and copy text to your clipboard. Nothing is applied.");
            _checkPages.Click += async (_, _) => await RequestAsync(new ActivityActionRequestDto(_projectId, "", ActivityActionEnum.CheckPages));
            var tools = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), RowSpacing = 8 };

            _cancelAll.HorizontalAlignment = HorizontalAlignment.Stretch;
            tools.Children.Add(_cancelAll);
            Grid.SetRow(_checkPages, 1);
            tools.Children.Add(_checkPages);
            _toolbar = new StackPanel { Spacing = 6 };
            _toolbar.Children.Add(tools);
            _toolbar.Children.Add(_notice);

            Page = new CardPageView(_toolbar, _items);
            base.Children.Add(Page);
            SetVertical(presentation == ActivityPresentationEnum.Vertical);

            _timer.Tick += (_, _) =>
            {
                foreach (var card in _cards)
                    card.UpdateClock();
            };

            base.DetachedFromVisualTree += (_, _) => SetActive(false);
        }

        private bool _vertical;
        private bool _layoutChanged;

        public void SetVertical(bool vertical)
        {
            if (_vertical == vertical)
                return;
            Page.SetVertical(vertical);
            _vertical = vertical;
            _layoutChanged = true;

            _items.Orientation = vertical
                ? Orientation.Vertical
                : Orientation.Horizontal;

            if (_cardArrivals.HasBaseline)
                Present(_projectId, "", _snapshot);
        }

        public void Present(string projectId, string name, IReadOnlyList<DiffActivityDto> activities)
        {
            ArgumentNullException.ThrowIfNull(projectId);
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(activities);
            if (_disposed)
                return;
            if (activities.Any(activity => activity == null))
                throw new ArgumentException(
                    "Activities must not contain null entries.", nameof(activities));


            if (_cardArrivals.HasBaseline && _layoutChanged == false && _projectId == projectId && _snapshot.Count == activities.Count
                && _snapshot.Zip(activities).All(pair => ReferenceEquals(pair.First, pair.Second)))
                return;

            var replaceAll = _layoutChanged || _projectId != projectId;
            var existing = _cards.ToDictionary(card => card.Snapshot.DiffId, StringComparer.Ordinal);
            if (replaceAll == false)
                Page.PreserveScrollAnchor();

            if (_projectId != projectId)
            {
                _failureExpansion.Clear();
                _failureArrivals.Reset();
                _cardArrivals.Reset();
            }

            _cardArrivals.Observe(activities.Select(item => item.DiffId));
            _layoutChanged = false;
            var currentFailures = activities.SelectMany(item => item.Failures).Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            _failureArrivals.Observe(currentFailures);
            foreach (var id in _failureExpansion.Keys.Where(id => currentFailures.Contains(id) == false).ToArray())
                _failureExpansion.Remove(id);
            _projectId = projectId;
            _snapshot = Array.AsReadOnly(activities.ToArray());
            _notice.IsVisible = false;
            var next = new List<ActivityCardView>();
            foreach (var activity in activities)
            {
                if (replaceAll == false && existing.TryGetValue(activity.DiffId, out var retained)
                    && ReferenceEquals(retained.Snapshot, activity))
                    next.Add(retained);
                else
                    next.Add(CreateCard(projectId, activity));
            }
            var retainedCards = next.ToHashSet();
            foreach (var card in _cards.Where(card => retainedCards.Contains(card) == false))
            {
                _items.Children.Remove(card);
                card.Dispose();
            }
            if (_cards.Count == 0)
                _items.Children.Clear();
            for (var index = 0; index < next.Count; index++)
            {
                var card = next[index];
                if (_items.Children.Count > index && ReferenceEquals(_items.Children[index], card))
                    continue;
                _items.Children.Remove(card);
                _items.Children.Insert(index, card);
            }
            _cards.Clear();
            _cards.AddRange(next);
            UpdateActions();
            if (activities.Count == 0)
                _items.Children.Add(StudioLayout.EmptyState("No activities for this game."));
            SetActive(_active);
        }

        private ActivityCardView CreateCard(string projectId, DiffActivityDto activity)
        {
            Control? icon = null;
            if (activity.Agent is { } agent)
            {
                var source = agent.IconSource == "favicon"
                    ? null
                    : new Uri(agent.IconSource);

                icon = new ProviderFaviconView(_faviconClient, new Uri(agent.Url), _faviconLifetime.Token, source);
            }

            var card = new ActivityCardView(projectId, activity, _vertical
                ? ActivityPresentationEnum.Vertical
                : ActivityPresentationEnum.Board, icon);

            foreach (var failure in card.FailureViews)
            {
                var expanded = _failureExpansion.TryGetValue(failure.FailureId, out var saved)
                    ? saved
                    : _vertical || failure.FailureId == activity.Failures[0].Id;

                failure.SetExpanded(expanded);
                failure.ExpansionChangedEvt += (id, value) => _failureExpansion[id] = value;
            }
            card.ActionRequestedEvt += RequestAsync;

            return card;
        }

        public void SetFailureExpanded(string activityId, string failureId, bool expanded)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(activityId);
            ArgumentException.ThrowIfNullOrWhiteSpace(failureId);
            var card = _cards.FirstOrDefault(item => item.Snapshot.DiffId == activityId);
            var failure = card?.FailureViews.FirstOrDefault(item => item.FailureId == failureId);
            if (failure == null)
                return;
            _failureExpansion[failureId] = expanded;
            failure.SetExpanded(expanded);
        }

        public void Reveal(string activityId)
        {
            var card = _cards.FirstOrDefault(item => item.Snapshot.DiffId == activityId);
            if (card != null)
                Page.Reveal(card);
        }

        public void RevealLatest()
        {
            if (_items.Children.Count > 0)
                Page.Reveal(_items.Children[0]);
        }

        public void SetActive(bool active)
        {
            _active = active && _disposed == false;
            foreach (var card in _cards)
            {
                card.SetActive(_active);
                if (_active && _cardArrivals.Take(card.Snapshot.DiffId))
                    card.PopIn();
                if (_active)
                    foreach (var failure in card.FailureViews)
                        if (_failureArrivals.Take(failure.FailureId))
                            failure.PopIn();
                if (_active)
                    card.UpdateClock();
            }
            if (_active && _snapshot.Any(item => item.Phase is "waiting" or "processing" or "applying" or "rejected"))
                _timer.Start();
            else
                _timer.Stop();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _faviconLifetime.Cancel();
            SetActive(false);
            foreach (var card in _cards)
                card.Dispose();
            _cards.Clear();
            _faviconClient.Dispose();
            _faviconLifetime.Dispose();
        }

        private async Task RequestAsync(ActivityActionRequestDto request)
        {
            if (_disposed || _actionBusy || ActionRequestedEvt == null)
                return;

            var checking = request.Action == ActivityActionEnum.CheckPages;
            var label = _checkPages.Content;

            var minimum = checking
                ? Task.Delay(300)
                : Task.CompletedTask;

            if (checking)
            {
                var spinner = new BusyIndicatorView();
                _checkPages.Content = spinner;
                spinner.SetActive(true);
            }
            _actionBusy = true;
            UpdateActions();
            if (_notice.IsVisible)
            {
                _notice.IsVisible = false;
                LayoutRequestedEvt?.Invoke();
            }

            try
            {
                await ActionRequestedEvt(request);
            }
            catch (Exception error)
            {
                if (_projectId == request.ProjectId)
                {
                    _notice.Text = error.Message;
                    _notice.IsVisible = true;
                    LayoutRequestedEvt?.Invoke();
                }
            }
            finally
            {
                if (checking)
                {
                    await minimum;
                    (_checkPages.Content as BusyIndicatorView)?.SetActive(false);
                    _checkPages.Content = label;
                }
                _actionBusy = false;
                UpdateActions();
            }
        }

        public void SetPageAvailable(bool available)
        {
            _pageAvailable = available;
            UpdateActions();
        }

        private void UpdateActions()
        {
            _cancelAll.IsVisible = _projectId.Length > 0 && _snapshot.Any(DiffActivityModel.CanCancel);
            _cancelAll.IsEnabled = _cancelAll.IsVisible && _actionBusy == false;

            _checkPages.IsEnabled = _actionBusy == false && _projectId.Length > 0
                && (_pageAvailable || _snapshot.Any(item => item.IsResource == false && item.Phase is "waiting" or "rejected"));
        }
    }
}
