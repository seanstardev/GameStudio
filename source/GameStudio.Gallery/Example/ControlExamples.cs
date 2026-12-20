using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameStudio.App;
using GameStudio.Engine;

namespace GameStudio.Gallery
{
    /// <summary>Builds Gallery controls with local sample data in place of live game sessions.</summary>
    internal static class ControlExamples
    {
        internal const string Brief = "Add a lantern to the harbour. Its reflection should follow the tide, even while the player is standing still.";
        internal const string Problem = "The agent page could not accept the attachment. Check the conversation and try again.";
        internal const string Story = "The harbour at dusk\n\nAt six, the lighthouse keeper turned the brass key. A ribbon of light crossed the water. On the far shore, the windows answered one by one.";
        internal static readonly string LongText = string.Join("\n\n", Enumerable.Range(1, 16).Select(i => $"Chapter {i}   ·   {Story}"));
        private static readonly DateTimeOffset Date = new(2026, 12, 15, 9, 30, 0, TimeSpan.Zero);
        internal static readonly string[] Games = { "Emberfall", "Orbital", "The Clockwork Kingdom of Northmere", "Hollow Harbour", "Signal Lost", "Harbour • 夜" };

        internal static readonly ProjectInfoDto[] Projects = Games.Select((name, i) =>
            new ProjectInfoDto(name, Date.AddDays(-30).DateTime, Date.AddDays(-i).DateTime, 356000 + i * 190500)).ToArray();

        internal static readonly AgentDefinitionDto[] Agents = new[] { "Atlas", "Nora", "Pine", "Mariner", "Cedar", "North Star", "Indigo", "Horizon", "Lumen" }
            .Select((name, i) => new AgentDefinitionDto("agent" + i, name, "favicon", $"https://agent{i}.example.invalid/", "Offline writing and design assistant.",
                i > 5, i > 5
                    ? "Temporarily unavailable"
                    : "", Array.Empty<string>())).ToArray();

        internal static readonly ResourceLibraryStore Library = new(Path.Combine(Program.Root, "Workspace"));
        internal static readonly List<ResourceBundleDto> Resources = new();

        internal static async Task PrepareAsync()
        {
            AgentCatalogStore.Validate(new AgentCatalogDto(Agents, Array.Empty<string>()));
            var colours = new[] { "#56DAEC", "#C084FC", "#82E6AD", "#FFAF68", "#FB7185" };
            for (int i = 0; i < Agents.Length; i++)
            {
                using var mark = new RenderTargetBitmap(new PixelSize(32, 32));
                using (var drawing = mark.CreateDrawingContext())
                {
                    drawing.DrawEllipse(Brush.Parse(colours[i % colours.Length]), null, new Point(16, 16), 14, 14);
                    drawing.DrawEllipse(Brushes.MidnightBlue, null, new Point(13 + i % 7, 12 + i % 5), 7, 7);
                }
                ProviderFaviconCache.Store(new Uri(Agents[i].Url), null, mark);
            }
            var game = Directory.CreateDirectory(Path.Combine(Program.Root, "Workspace", "games", Games[0]));
            await File.WriteAllTextAsync(Path.Combine(game.FullName, "game.html"), "<title>Emberfall</title>");
            foreach (var file in new[] { "Harbour story.txt", "Lighting plan.md", "jump.wav", "Level map.json", "Lantern.svg", "Scenery.zip", "island.png", "walk.webm", "three.html", "lights.js", "ship.glb" })
            {
                var id = "resource-" + Guid.NewGuid().ToString("N");
                var directory = await Library.CreateStagingAsync(id, CancellationToken.None);

                var text = Path.GetExtension(file) switch
                {
                    ".txt" => LongText,
                    ".md" => """
                        # Old Harbour

                        The **lighthouse** guides the fleet past *Beacon Rock*.

                        ## First visit

                        - Speak to the keeper
                        - Inspect the brass key

                        > Return here after sunset.

                        | Item | Cost |
                        | --- | --- |
                        | Lantern | 12 |
                        | Compass | 30 |
                        """,
                    _ => Brief
                };

                await ResourceExamples.WriteAsync(directory, file, text);
                var draft = await Library.CompleteCaptureAsync(id, Path.GetFileNameWithoutExtension(file), "Atlas", file, CancellationToken.None);
                Resources.Add(await Library.SaveAsync(draft, draft.Name, Resources.Count < 3
                    ? Games[0]
                    : null, CancellationToken.None));
                await Library.DiscardAsync(id);
            }
        }

        internal static StackPanel Row(params Control[] controls)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            foreach (var control in controls)
                row.Children.Add(control);

            return row;
        }

        internal static Control Prompt(string state)
        {
            var input = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = state switch
            {
                "Empty" => "", "Long draft" => LongText, _ => Brief
            } };

            var history = new PromptHistoryView(input);
            var draftText = input.Text;
            history.RecordPost(Brief);
            history.RecordPost("Keep the title screen visible while loading.");
            input.Text = draftText;
            var area = new PromptWorkspaceView(input, history);
            var check = new StudioCheckBoxUI { IsChecked = true, AlignPromptIndicator = true };
            var bar = new PostingBarView(new SourceContextView(), check);
            bar.AttachWorkspace(area);
            area.SetCreation(state == "Create game", false, null);
            bar.SetCreation(state == "Create game");
            bar.SetAvailability(true, state != "Empty");
            bar.SetLibraryAvailability(true);
            bar.SetPromptAvailability(state != "Empty");
            bar.SetResourcePreference(state == "Advisory");
            if (state == "Uploading")
                bar.SetAgentBusy(true, PromptRequestModeEnum.Project);

            if (state is "Attachments" or "Missing attachment")
            {
                history.Draft.Add(PromptAttachmentDto.Game);
                foreach (var resource in Resources.Take(3))
                    history.Draft.AddResource(resource, false);

                if (state == "Missing attachment")
                    history.Draft.Add(new PromptAttachmentDto("Resource", "missing", "Old map", "Game"));
            }

            area.SetToolbar(bar);
            area.DetachedFromVisualTree += (_, _) => history.Reset();

            return area;
        }

        internal static DiffActivityDto Activity(string phase, int index = 0)
        {
            var started = DateTimeOffset.UtcNow.AddMinutes(-3 - index).ToUnixTimeMilliseconds();

            var faults = phase == "rejected"
                ? new[]
                {
                    new ActivityFailureDto("f2", 2, Date.ToUnixTimeMilliseconds(), "Patch rejected. The search text in game/lighting.js did not match the current source."),
                    new ActivityFailureDto("f1", 1, Date.AddMinutes(-2).ToUnixTimeMilliseconds(), "Missing closing marker in the second edit.")
                }
                : Array.Empty<ActivityFailureDto>();

            return new DiffActivityDto("diff-" + index, Agents[index].Name, Games[0], Brief, phase, started, null,
                faults.FirstOrDefault()?.Message, null, faults)
            {
                Preview = phase == "ready"
                    ? new UpdatePreviewDto("Added a harbour lantern and animated its reflection in the water.", 4, 12, false)
                    : null
            };
        }

        internal static Control Board(string state, bool vertical)
        {
            var view = new ActivitiesView(ActivityPresentationEnum.Board);

            var phase = state == "Faults"
                ? "rejected"
                : "waiting";

            var rows = state == "Empty"
                ? Array.Empty<DiffActivityDto>()
                : new[] { Activity(phase), Activity("ready", 1), Activity("processing", 2) };

            var history = new HistoryView();
            var resources = new ResourcePageView();
            resources.Configure(Library, Games[0]);
            var panels = new ProjectPanelsView(view, history, resources);
            panels.SetVertical(vertical);
            panels.SetWorkspaceAvailable(true);
            panels.SetActive(true);
            view.Present("game", Games[0], rows);
            panels.SetActivityCount(rows.Length);
            if (state == "Faults")
                view.SetFailureExpanded("diff-0", "f2", true);
            history.Present(Changes(false));

            panels.DetachedFromVisualTree += (_, _) =>
            {
                panels.SetActive(false);
                view.Dispose();
                resources.Dispose();
            };

            return panels;
        }

        // Metadata-only fixtures use the same internal DTO constructors as NativeUi.
        internal static T Fixture<T>(params object?[] args)
            => (T)typeof(T).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single().Invoke(args);

        internal static ProjectHistoryUpdateDto Changes(bool empty)
        {
            var rows = Enumerable.Range(0, empty
                ? 0
                : 6).Select(i => Fixture<HistoryEntryDto>(
                "change-" + i, "diff-" + i, i == 1
                    ? Brief + " " + Story
                    : "Adjust the lantern reflections near the bridge.",
                i == 2
                    ? "data"
                    : "regular", "fingerprint", Date.AddHours(-i), null, null, null,
                i == 0
                    ? HistoryStateEnum.Undone
                    : HistoryStateEnum.Applied, Array.Empty<AppliedEditDto>(), null, "v4a", null, (long)(6 - i)));

            return new ProjectHistoryUpdateDto(rows, false, null);
        }

        internal static Control History(bool vertical, bool empty)
        {
            var view = new HistoryView();
            view.SetVertical(vertical);
            view.SetActive(true);
            view.SetCheckpointAvailable(true);
            view.Present(Changes(empty));
            view.DetachedFromVisualTree += (_, _) => view.SetActive(false);

            return view;
        }

        internal static Control ResourceList(bool vertical)
        {
            var view = new ResourcePageView();
            view.Configure(Library, Games[0]);
            view.SetVertical(vertical);
            view.SetActive(true);
            view.DetachedFromVisualTree += (_, _) => view.Dispose();

            return view;
        }

        internal static Control Tabs(GamePreviewRecoveryEnum recovery)
        {
            var tabs = new GameTabsView();
            tabs.SetEnabled(true);
            tabs.Present("0", Games.Select((name, i) => new ProjectTabDto(i.ToString(), name, i == 1, i == 2, i == 3,
                i == 0
                    ? recovery
                    : GamePreviewRecoveryEnum.None, "Preview is taking longer than expected.", true)).ToArray());

            return tabs;
        }

        internal static Control NewGame()
        {
            var view = new NewGameCreationView(Projects, new Dictionary<string, Bitmap>(), Resources);
            view.EnablePrototypes();
            view.DetachedFromVisualTree += (_, _) => view.DetachSources();

            return view;
        }

        internal static Control AgentSettings(bool failed)
        {
            var agents = Agents.ToArray();
            if (failed)
            {
                var agent = agents[0];

                agents[0] = new AgentDefinitionDto(agent.Id, agent.Name, agent.IconSource, "http://agent0.example.invalid/",
                    agent.Description, false, "", agent.Tags);
            }

            var catalog = new AgentCatalogDto(agents, Array.Empty<string>());
            var view = new AgentManagerView(catalog);
            if (failed)
            {
                try
                {
                    AgentCatalogStore.Validate(catalog);
                }
                catch (InvalidDataException error)
                {
                    view.ShowError(error.Message);
                }
            }
            view.SetSleepingAgents(new[] { "agent2" }, true);
            view.DetachedFromVisualTree += (_, _) => view.Dispose();

            return view;
        }

        internal static Control AgentStrip()
        {
            var strip = new AgentButtonStripView();
            var client = new System.Net.Http.HttpClient();
            foreach (var agent in Agents)
            {
                // The fixture icons have already been seeded into Studio's memory cache.
                var icon = new ProviderFaviconView(client, new Uri(agent.Url), CancellationToken.None);
                var busy = new BusyIndicatorView();
                var sleep = new SleepIndicatorView();
                busy.SetActive(agent == Agents[1]);
                sleep.SetActive(agent == Agents[3]);
                var button = AgentButtonStripView.CreateButton(agent, icon, busy, sleep);
                strip.Buttons.Children.Add(button);
                strip.DetachedFromVisualTree += (_, _) => icon.Dispose();
            }
            strip.DetachedFromVisualTree += (_, _) => client.Dispose();

            return strip;
        }

        internal static Control Spinner()
        {
            var sizes = new[] { 14, 20, 32, 52 };
            return Row(sizes.Select(size =>
            {
                var indicator = new BusyIndicatorView(StudioTheme.Brush("#47D5FA"), size);
                indicator.SetActive(true);

                return (Control)indicator;
            }).ToArray());
        }
    }
}
