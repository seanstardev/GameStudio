using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GameStudio.Engine;

namespace GameStudio.App
{
    // One retained pair of library pages belongs to one game session.
    /// <summary>Presents the selected resource library and its available actions.</summary>
    internal sealed class ResourcePageView : Grid, IDisposable
    {
        private readonly StackPanel _gameItems = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        private readonly StackPanel _globalItems = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        private readonly ResourceScopeView _gameControls = new(false);
        private readonly ResourceScopeView _globalControls = new(true);
        private readonly CardPageView _gamePage;
        private readonly CardPageView _globalPage;
        private readonly Dictionary<string, ResourceCardView> _cards = new(StringComparer.OrdinalIgnoreCase);
        private readonly CardArrivalTracker _arrivals = new(StringComparer.OrdinalIgnoreCase);
        private readonly CancellationTokenSource _lifetime = new();
        private ResourceLibraryStore? _library;
        private AgentCatalogStore? _agents;
        private string _projectName = "";
        private string? _savedDirectory;
        private bool _active;
        private bool _vertical;
        private bool _dirty = true;
        private bool _disposed;
        private long _version;
        public Task Completion { get; private set; } = Task.CompletedTask;
        public event Action<ResourceBundleDto>? PreviewRequestedEvt;
        public event Action<Exception>? ReadFailedEvt;

        public ResourcePageView()
        {
            _gamePage = new CardPageView(_gameControls, _gameItems);
            _globalPage = new CardPageView(_globalControls, _globalItems);
            _gamePage.ConnectCommand(_gameControls.Selected, _gameControls.Commands);
            _globalPage.ConnectCommand(_globalControls.Selected, _globalControls.Commands);
            _gameControls.SelectedEvt += SelectScope;
            _globalControls.SelectedEvt += SelectScope;
            base.Children.Add(_gamePage);
            base.Children.Add(_globalPage);
            Notice(_gameItems, "No resources for this game.");
            Notice(_globalItems, "No global resources.");
            SelectScope(false);
        }

        public void Configure(ResourceLibraryStore library, string projectName)
        {
            ArgumentNullException.ThrowIfNull(library);
            ArgumentNullException.ThrowIfNull(projectName);
            if (_disposed)
                return;
            if (ReferenceEquals(library, _library) && _projectName == projectName)
                return;

            _savedDirectory = null;
            _arrivals.Reset();
            _library = library;
            _projectName = projectName;
            Invalidate();
        }

        public void ConfigureAgents(AgentCatalogStore agents)
        {
            ArgumentNullException.ThrowIfNull(agents);
            _agents = agents;
            Invalidate();
        }

        public void SetProjectName(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            if (_projectName == name)
                return;

            _savedDirectory = null;
            _arrivals.Reset();
            _projectName = name;
            Invalidate();
        }

        public void Invalidate()
        {
            if (_disposed)
                return;

            _dirty = true;
            _version++;
            if (_active)
                Refresh();
        }

        public void SetActive(bool active)
        {
            var activated = active && _active == false;
            _active = active && _disposed == false;
            UpdateCards();
            if (activated)
                _dirty = true;
            if (_active && _dirty)
                Refresh();
        }

        public void SetVertical(bool vertical)
        {
            _vertical = vertical;
            _gamePage.SetVertical(vertical);
            _globalPage.SetVertical(vertical);
            _gameControls.SetVertical(vertical);
            _globalControls.SetVertical(vertical);

            _gameItems.Orientation = vertical
                ? Orientation.Vertical
                : Orientation.Horizontal;

            _globalItems.Orientation = _gameItems.Orientation;
            foreach (var card in _cards.Values)
                card.SetVertical(vertical);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _version++;
            _lifetime.Cancel();
            foreach (var card in _cards.Values)
                card.Dispose();
            _cards.Clear();
            _gameItems.Children.Clear();
            _globalItems.Children.Clear();
            _ = Completion.ContinueWith(_ => _lifetime.Dispose(), TaskScheduler.Default);
        }

        public void CheckInitialScope(Action<bool?> select)
        {
            if (_library != null && !_disposed)
                Completion = CheckInitialScopeAsync(_library, _version, select);
        }

        private async Task CheckInitialScopeAsync(ResourceLibraryStore library, long version, Action<bool?> select)
        {
            ResourceLibraryListingDto listing;

            try
            {
                listing = await library.ListWithStatusAsync(_projectName, _lifetime.Token);
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                if (!_disposed)
                    ReadFailedEvt?.Invoke(error);
                return;
            }

            if (!_disposed && version == _version)
                select(listing.GameBundles.Any()
                    ? false
                    : listing.GlobalBundles.Any()
                        ? true
                        : null);
        }

        public void ShowSaved(ResourceBundleDto bundle)
        {
            ArgumentNullException.ThrowIfNull(bundle);
            if (_library == null || _disposed)
                return;

            _savedDirectory = bundle.Directory;
            SelectScope(_library.IsGlobal(bundle));
            Invalidate();
        }

        public void SelectScope(bool global)
        {
            _gamePage.IsVisible = global == false;
            _globalPage.IsVisible = global;
            UpdateCards();
        }

        private void UpdateCards()
        {
            UpdateScope(_gameItems, _active && _gamePage.IsVisible);
            UpdateScope(_globalItems, _active && _globalPage.IsVisible);

            void UpdateScope(StackPanel items, bool visible)
            {
                foreach (var card in items.Children.OfType<ResourceCardView>())
                {
                    card.SetActive(visible);
                    if (!visible)
                        continue;

                    var saved = string.Equals(_savedDirectory, card.Bundle.Directory, StringComparison.OrdinalIgnoreCase);
                    if (_arrivals.Take(card.Bundle.Directory) || saved)
                        card.PlayArrival();
                    if (saved)
                    {
                        _savedDirectory = null;
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (_active && !_disposed && card.IsEffectivelyVisible)
                                (items == _gameItems
                                    ? _gamePage
                                    : _globalPage).Reveal(card);
                        }, DispatcherPriority.Loaded);
                    }
                }
            }
        }

        private void Refresh()
        {
            if (_library == null || _disposed)
                return;

            _dirty = false;
            var version = ++_version;
            Completion = ReadAsync(Completion, _library, _projectName, version);
        }

        private async Task ReadAsync(Task previous, ResourceLibraryStore library, string projectName, long version)
        {
            await previous;
            if (_disposed || version != _version)
                return;

            if (_arrivals.HasBaseline == false)
            {
                Notice(_gameItems, "Loading resources…");
                Notice(_globalItems, "Loading resources…");
            }

            try
            {
                var listing = await library.ListWithStatusAsync(projectName, _lifetime.Token);

                var catalog = _agents == null
                    ? null
                    : await Task.Run(_agents.LoadOrCreate, _lifetime.Token);

                if (_disposed || version != _version)
                    return;

                Present(listing, catalog);
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
                // The owning game is closing; no late UI publication.
            }
            catch (Exception error)
            {
                if (_disposed || version != _version)
                    return;

                ClearCards();
                Notice(_gameItems, "Could not read resources. Reopen this tab to retry.");
                Notice(_globalItems, "Could not read resources. Reopen this tab to retry.");
                _dirty = true;
                ReadFailedEvt?.Invoke(error);
            }
        }

        private void Present(ResourceLibraryListingDto listing, AgentCatalogDto? catalog)
        {
            var bundles = listing.Bundles;
            _gamePage.PreserveScrollAnchor();
            _globalPage.PreserveScrollAnchor();
            var previous = new Dictionary<string, ResourceCardView>(_cards, StringComparer.OrdinalIgnoreCase);
            _cards.Clear();
            _gameItems.Children.Clear();
            _globalItems.Children.Clear();
            PresentScope(false, _gameItems);
            PresentScope(true, _globalItems);
            foreach (var stale in previous.Values)
                stale.Dispose();
            _arrivals.Observe(bundles.Select(bundle => bundle.Directory));
            UpdateCards();

            void PresentScope(bool global, StackPanel items)
            {
                var rows = (global
                    ? listing.GlobalBundles
                    : listing.GameBundles).ToArray();

                var index = 0;
                foreach (var bundle in rows.Take(100))
                {
                    ResourceCardView card;
                    if (previous.Remove(bundle.Directory, out var retained) && ReferenceEquals(retained.Bundle, bundle))
                        card = retained;
                    else
                    {
                        retained?.Dispose();

                        var matches = catalog?.Agents.Where(agent => agent.Name.Equals(bundle.Agent, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
                            ?? Array.Empty<AgentDefinitionDto>();

                        var attribution = matches.Length == 1
                            ? new HistoryAgentDto(bundle.Agent, matches[0].Id, matches[0].Url, matches[0].IconSource)
                            : string.IsNullOrWhiteSpace(bundle.Agent)
                                ? null
                                : new HistoryAgentDto(bundle.Agent);

                        card = new ResourceCardView(bundle, index < 12, attribution);
                        card.OpenRequestedEvt += item => PreviewRequestedEvt?.Invoke(item);
                    }
                    card.SetVertical(_vertical);
                    _cards.Add(bundle.Directory, card);
                    items.Children.Add(card);
                    index++;
                }
                if (rows.Length == 0)
                    Notice(items, global
                        ? "No global resources."
                        : "No resources for this game.");
                if (rows.Length > 100)
                    Notice(items, "Showing the 100 newest resources of " + rows.Length + " found.", true);
                if (global
                    ? listing.GlobalLimited
                    : listing.GameLimited)
                    items.Children.Add(new TextBlock { Text = "More library folders exist. This view scanned the first 1,024 folders; newer resources may be outside this scan.", TextWrapping = TextWrapping.Wrap, MaxWidth = 260, Foreground = Brushes.LightSlateGray });
            }
        }

        private void ClearCards()
        {
            foreach (var card in _cards.Values)
                card.Dispose();
            _cards.Clear();
        }

        private static void Notice(StackPanel items, string text, bool append = false)
        {
            if (append == false)
                items.Children.Clear();
            items.Children.Add(StudioLayout.EmptyState(text));
        }
    }
}
