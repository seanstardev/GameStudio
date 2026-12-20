using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using GameStudio.App;
using GameStudio.Engine;
using static GameStudio.Gallery.ControlExamples;

namespace GameStudio.Gallery
{
    /// <summary>Registers card destinations independently of the actions that normally open them.</summary>
    internal static class CardOverlayCatalogue
    {
        internal static void Register(List<GalleryScene> scenes, Func<Control> backdrop)
        {
            ArgumentNullException.ThrowIfNull(scenes);
            ArgumentNullException.ThrowIfNull(backdrop);

            void Add(string group, string name, string source, Func<Window, Task> open)
                => scenes.Add(new GalleryScene(group, name, 1080, 710, source, backdrop, open));

            ResourceExamples.Register((name, source, open) => Add("Resources", name, source, open));
            foreach (var phase in new[] { "waiting", "processing", "ready", "blocked", "applying", "succeeded", "canceled", "failed", "rejected" })
                Add("Activity", "Request · " + phase, nameof(ActivityDetailsView), owner =>
                    ActivityDetailsView.ShowAsync(owner, CardExamples.Request(phase)));

            Add("Activity", "Error · unnumbered", nameof(ActivityDetailsView), owner =>
                ActivityDetailsView.ShowAsync(owner, CardExamples.Request("failed", false)));
            Add("Activity", "Request · technical information", nameof(ActivityDetailsView), async owner =>
            {
                var dialog = ActivityDetailsView.ShowAsync(owner, CardExamples.Request("ready"));
                for (var attempt = 0; attempt < 100 && dialog.IsCompleted == false; attempt++)
                {
                    var section = owner.OwnedWindows.SelectMany(window => window.GetVisualDescendants()).OfType<Expander>().FirstOrDefault();

                    if (section != null)
                    {
                        section.IsExpanded = true;
                        break;
                    }

                    await Task.Delay(15);
                }

                await dialog;
            });

            foreach (var number in new[] { 1, 2 })
                Add("Activity", "Fault · " + number, nameof(ActivityDetailsView), owner =>
                {
                    var item = CardExamples.Request("rejected");

                    return ActivityDetailsView.ShowAsync(owner, item, item.Failures.Single(fault => fault.Number == number));
                });

            Add("Activity", "Resource · waiting", nameof(ReadOnlyDetailsView), owner =>
                CardExamples.ResourceStatusAsync(owner, true));
            Add("Activity", "Resource · stopped", nameof(ReadOnlyDetailsView), owner =>
                CardExamples.ResourceStatusAsync(owner, false));

            Add("Activity", "Discard pending update", nameof(PendingUpdateDiscardView), owner =>
                PendingUpdateDiscardView.ShowAsync(owner, Games[0], new PendingUpdateDto("diff-0", "fixture", Story, "Atlas", Brief)));

            foreach (var format in new[] { "v4a", "aider", "aider-explicit", "none", "unknown" })
            {
                foreach (var state in new[] { "Applied", "Undone", "Redone" })
                    Add("History", state + " · " + format, nameof(HistoryDetailsView), owner =>
                        HistoryDetailsView.ShowAsync(owner, CardExamples.Change(format, state)));
            }

            foreach (var direction in new[] { HistoryDirectionEnum.Undo, HistoryDirectionEnum.Redo })
            {
                foreach (var count in new[] { 1, 3, 8 })
                {
                    var title = count == 3
                        ? direction + " changes"
                        : direction + " · " + count;

                    Add("History", title, nameof(HistoryConfirmationView), owner =>
                        HistoryConfirmationView.ShowAsync(owner, direction, count, new[] { Brief, Story, "Tune the harbour lighting" }.Take(count)));
                }
            }
        }
    }
}
