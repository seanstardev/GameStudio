using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class ResourceTabChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "resource-tab-fixture-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(Path.Combine(root, "games", "Global"));
            Directory.CreateDirectory(Path.Combine(root, "games", "Empty game"));
            File.WriteAllText(Path.Combine(root, "games", "Global", "game.html"), "Offline fixture");
            File.WriteAllText(Path.Combine(root, "games", "Empty game", "game.html"), "Offline fixture");
            var library = new ResourceLibraryStore(root);
            var older = Save("Older local", "Global", "clip.wav");
            SaveTestPreview(older);
            var newer = Save("Newest local", "Global");
            var shared = Save("Shared resource", null);
            var page = (Control)Program.Create("ResourcePageView");
            File.WriteAllText(Path.Combine(root, "agents.xml"), "<GameStudioAgents version='1'><agents><agent id='offline'><name>Offline agent</name><url>https://offline-agent.invalid/</url></agent></agents></GameStudioAgents>");
            var agents = Program.Create("AgentCatalogStore", root);
            Call(page, "ConfigureAgents", agents);
            using var icon = new SkiaSharp.SKBitmap(16, 16);
            icon.Erase(SkiaSharp.SKColors.CornflowerBlue);
            using var encodedIcon = icon.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            using var iconStream = new MemoryStream(encodedIcon.ToArray());
            using var cachedIcon = new Bitmap(iconStream);
            Assembly.Load("GameStudio.App").GetType("GameStudio.App.ProviderFaviconCache")!.GetMethod("Store")!
                .Invoke(null, new object?[] { new Uri("https://offline-agent.invalid/"), null, cachedIcon });
            Call(page, "Configure", library, "Global");
            var panels = (Control)Program.Create("ProjectPanelsView", Program.Create("ActivitiesView", Enum.Parse(Assembly.Load("GameStudio.App").GetType("GameStudio.App.ActivityPresentationEnum")!, "Board")), Program.Create("HistoryView"), page);
            var owner = new Window { FontFamily = new Avalonia.Media.FontFamily("Segoe UI"), Width = 1050, Height = 280, Content = panels, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            owner.Show();
            Call(panels, "SetActive", true);
            ResourceBundleDto? opened = null;
            page.GetType().GetEvent("PreviewRequestedEvt")!.AddEventHandler(page, new Action<ResourceBundleDto>(bundle => opened = bundle));

            try
            {
                Check(Button(panels, "ProjectPanel-Activities").GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Activity"),
                    "The Activity tab keeps its automation identity with a singular caption");
                Click(panels, "ProjectPanel-Resource");
                Drain();
                Check(page.IsVisible && Button(panels, "ProjectPanel-Resource").GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Resources"),
                    "Resources heading selects the retained page");
                Check(page.GetVisualDescendants().Where(item => item.GetType().Name == "HistoryAgentLogoView")
                    .Any(item => item.GetVisualDescendants().OfType<Image>().Any(image => image.Source != null)),
                    "Resource cards reuse the existing cached agent artwork control");
                Check(page.GetVisualDescendants().OfType<TextBlock>().Count(text => AutomationProperties.GetAutomationId(text) == "ResourceDateTime"
                    && text.Text == newer.CreatedAt.ToLocalTime().ToString("g")) >= 1,
                    "Card datetime uses the same local format as History below the header");
                var game = (StackPanel)Program.Field(page, "_gameItems");
                var global = (StackPanel)Program.Field(page, "_globalItems");
                Check(Cards(game).SequenceEqual(new[] { newer.Id, older.Id }), "Game named Global stays separate and cards sort newest first");
                Check(Cards(global).SequenceEqual(new[] { shared.Id }), "Global scope contains only the shared library");

                var photo = ((Grid)Button(game, "ResourceOpen-" + older.Id).Parent!).GetVisualDescendants().OfType<Border>()
                    .Single(item => item.GetType().Name == "ResourceThumbnailView");

                for (var attempt = 0; attempt < 100 && photo.Child is not Image; attempt++)
                    Program.Pump(Task.Delay(50));

                Check(photo.Child is Image { Source: Bitmap bitmap, Stretch: Avalonia.Media.Stretch.UniformToFill } && bitmap.PixelSize.Width == 256,
                    "Saved preview uses the full icon resolution and proportional fill");
                var compactIconWidth = 0d;
                foreach (var height in new[] { 220, 450, 280 })
                {
                    owner.Height = height;
                    Drain();
                    owner.UpdateLayout();

                    var footers = game.GetVisualDescendants().OfType<TextBlock>()
                        .Where(text => AutomationProperties.GetAutomationId(text) == "ResourceFooter").ToArray();

                    Check(footers.Length == 2 && footers.All(text => text.Bounds.Height == 16 && text.Text!.Contains("KiB", StringComparison.Ordinal))
                        && footers.Select(text => text.TranslatePoint(default, owner)!.Value.Y).Distinct().Count() == 1,
                        "Resource footers share one fixed line after resizing");
                    SaveRender(owner, $"resource-size-{height}.png");
                    var art = Button(game, "ResourceOpen-" + newer.Id);

                    var preview = ((Grid)art.Parent!).GetVisualDescendants().OfType<Border>()
                        .Single(item => item.GetType().Name == "ResourceThumbnailView");

                    Check(preview.Bounds.Size == art.Bounds.Size, "Artwork fills the entire clickable preview between dividers at " + height);
                    Check(photo.Bounds.Size == preview.Bounds.Size && photo.Child!.Bounds.Size == photo.Bounds.Size,
                        "The saved photo follows the same resizing as the fallback image");
                    var iconPair = preview.GetVisualDescendants().OfType<StackPanel>().Single();

                    var iconWidth = iconPair.TranslatePoint(new Point(iconPair.Bounds.Width, 0), preview)!.Value.X
                        - iconPair.TranslatePoint(default, preview)!.Value.X;

                    if (height == 220)
                        compactIconWidth = iconWidth;
                    if (height == 450)
                        Check(iconWidth > compactIconWidth && iconWidth <= preview.Bounds.Width, "Fallback icons grow together and fit inside tall cards");
                    Check(game.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text != "Offline agent"),
                        "The card does not repeat the agent name beneath the thumbnail");
                }

                var controls = (Control)Program.Field(page, "_gameControls");
                var gameButton = Button(controls, "ResourceScope-Game");
                var globalButton = Button(controls, "ResourceScope-Global");
                Check(gameButton.Bounds.Width == 112 && gameButton.Bounds.Height == 32 && globalButton.Bounds.Size == gameButton.Bounds.Size,
                    "Scope controls use Checkpoints rail width and regular height");
                Check(gameButton.BorderThickness.Right == 0 && globalButton.BorderThickness.Right == 0,
                    "Both scope headings extend to the shared divider connector");
                foreach (var heading in new[] { gameButton, globalButton })
                    CheckScopeInk(heading, "horizontal");

                var captions = controls.GetVisualDescendants().Where(item => item.GetType().Name == "StudioCaptionView").ToArray();
                Check(captions.Length == 2, "Both scope captions use shared icon and text alignment");
                var open = Button(game, "ResourceOpen-" + newer.Id);
                var body = (Grid)open.Parent!;
                var thumbnail = body.Children.Single(child => child is Panel && Grid.GetRow(child) == 2);
                Check(Grid.GetRow(open) == 2 && Grid.GetRowSpan(open) == 1 && open.Bounds.Contains(thumbnail.Bounds)
                    && body.Children.IndexOf(open) > body.Children.IndexOf(thumbnail),
                    "Resource hover and clicks cover the artwork above the image only between the two dividers");
                Click(game, "ResourceOpen-" + newer.Id);
                Check(opened?.Directory == newer.Directory, "Card activation opens the exact saved resource");
                SaveRender(owner, "resource-tab-game-horizontal.png");

                var thumbnails = game.GetVisualDescendants().OfType<Border>()
                    .Where(item => item.GetType().Name == "ResourceThumbnailView").ToArray();

                Check(thumbnails.Length == 2, "Text and audio fixtures both have thumbnails");
                foreach (var thumbnailView in thumbnails.Where(item => item != photo))
                {
                    var pair = thumbnailView.GetVisualDescendants().OfType<StackPanel>().Single();
                    var centre = pair.TranslatePoint(new Point(pair.Bounds.Width / 2, pair.Bounds.Height / 2), thumbnailView)!.Value;
                    Check(pair.Children.OfType<Viewbox>().Count() == 2 && Math.Abs(centre.X - thumbnailView.Bounds.Width / 2) <= 0.5
                        && Math.Abs(centre.Y - thumbnailView.Bounds.Height / 2) <= 0.5, "Resource and file type icons form one centred pair");
                }

                Check(ComposedAlignmentChecks.Audit(owner, "resource-tab-horizontal") == 0,
                    "Actual horizontal Resource controls pass the shared painted-ink alignment audit");
                Click(controls, "ResourceScope-Global");
                Program.Pump(Task.Delay(60));
                Check(((Control)Program.Field(page, "_globalPage")).IsVisible, "Global selection switches libraries");
                SaveRender(owner, "resource-tab-global-horizontal.png");
                Call(panels, "SetVertical", true);
                owner.Width = 400;
                owner.Height = 700;
                Program.Pump(Task.Delay(100));
                var globalControls = (Control)Program.Field(page, "_globalControls");
                Check(Button(globalControls, "ResourceScope-Global").BorderThickness.Bottom == 0,
                    "Vertical scope opens at the bottom into the horizontal divider");
                Check(global.Orientation == Avalonia.Layout.Orientation.Vertical, "Right-docked resources flow vertically");
                Check(((Control)global.Children[0]).Bounds.Width > 250, "Right-docked cards stretch across the available page");
                SaveRender(owner, "resource-tab-global-vertical.png");
                var divider = (Control)Program.Field(Program.Field(page, "_globalPage"), "_connection");
                foreach (var scope in new[] { "Game", "Global" })
                {
                    var heading = Button(globalControls, "ResourceScope-" + scope);
                    var bottom = heading.TranslatePoint(new Point(0, heading.Bounds.Height), divider)!.Value.Y;
                    Check(Math.Abs(bottom - (divider.Bounds.Height - 1)) < 0.5,
                        "The entire visible scope heading ends at the divider without an extra strip below the caption");
                    CheckScopeInk(heading, "vertical");
                }
                Check(ComposedAlignmentChecks.Audit(owner, "resource-tab-vertical") == 0,
                    "Actual vertical Resource controls pass the shared painted-ink alignment audit");
                Click(globalControls, "ResourceScope-Game");
                foreach (var width in new[] { 280, 500, 340 })
                {
                    owner.Width = width;
                    Drain();
                    SaveRender(owner, $"resource-dock-{width}.png");
                    var openPhoto = Button(game, "ResourceOpen-" + older.Id);
                    var openFallback = Button(game, "ResourceOpen-" + newer.Id);
                    var size = photo.Bounds.Size;
                    Check(size == openPhoto.Bounds.Size && size == openFallback.Bounds.Size
                        && Math.Abs(size.Width * 9 / 16 - size.Height) <= 1,
                        "Right-docked artwork and fallback fill matching widescreen targets at " + width);
                    Check(photo.Child is Image image && image.Bounds.Size == size,
                        "The image fills its preview after a dock resize");
                }

                Call(panels, "SetVertical", false);
                owner.Width = 1050;
                owner.Height = 280;
                Drain();
                Check(photo.Bounds.Width > photo.Bounds.Height && photo.Bounds.Width < 224,
                    "Returning to the bottom dock restores the compact card width");
                Click(controls, "ResourceScope-Global");
                var added = Save("Added during session", "Global");
                Call(page, "Invalidate");
                Drain();
                var arrival = Program.Field(game.Children.First(), "_arrival");
                var running = arrival.GetType().GetProperty("IsRunning")!;
                Check((bool)running.GetValue(arrival)! == false, "Hidden resource scope defers a new card");
                Click(globalControls, "ResourceScope-Game");
                Program.Pump(Task.Delay(40));
                Check((bool)running.GetValue(arrival)! == (bool)Program.Field(arrival, "_motionAllowed"),
                    "New resource animates when its scope is shown");
                Check(Cards(game).First() == added.Id, "Newly saved resources refresh into newest position");
                Program.Pump(library.RenameAsync(added, "Renamed during session"));
                Call(page, "Invalidate");
                Drain();
                Check(Cards(game).Length == 3, "Rename refresh keeps the resource once");
                var listing = library.ListAsync("Global", CancellationToken.None);
                Program.Pump(listing);
                var renamed = listing.Result.Single(bundle => bundle.Id == added.Id);
                Program.Pump(library.DeleteAsync(renamed));
                Call(page, "Invalidate");
                Drain();
                Check(Cards(game).Length == 2, "Delete refresh removes only the deleted bundle");
                Click(panels, "ProjectPanel-History");
                Check(page.IsVisible == false, "History remains independently selectable");
                Click(panels, "ProjectPanel-Resource");
                Drain();
                Call(panels, "ActivityUpdated");
                Check(page.IsVisible == false, "Existing activity attention still routes to Activities");
                Click(panels, "ProjectPanel-Resource");
                Drain();
                var headers = panels.GetVisualDescendants().Where(item => item.GetType().Name == "StudioTabHeaderView").ToArray();
                Check(headers.All(header => (bool)Program.Field(header, "_unread") == false), "Sibling and Resource headers do not flash");
                Call(page, "SetProjectName", "Empty game");
                Drain();
                Check(game.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "No resources for this game."),
                    "Empty game has an explicit independent message");
                SaveRender(owner, "resource-tab-empty.png");
                var picker = (Control)Program.Create("ResourcePickerView");
                var pickerListing = library.ListWithStatusAsync("Global", CancellationToken.None);
                Program.Pump(pickerListing);
                Call(picker, "ShowListing", pickerListing.Result);
                var localRows = (StackPanel)Program.Field(picker, "_localRows");
                var globalRows = (StackPanel)Program.Field(picker, "_globalRows");
                Check(localRows.Children.Count == 2 && globalRows.Children.Count == 1,
                    "Prompt picker uses path identity for a game named Global too");
                Call(page, "SetProjectName", "Global");
                Drain();
                for (var index = 0; index < 8; index++)
                    Save("Scroll resource " + index, "Global");
                Call(page, "Invalidate");
                Drain();
                var gamePage = (Control)Program.Field(page, "_gamePage");
                var scroller = gamePage.GetType().GetProperty("Scroller")!.GetValue(gamePage)!;
                var viewer = (ScrollViewer)scroller.GetType().GetProperty("Viewer")!.GetValue(scroller)!;
                viewer.Offset = new Vector(300, 0);
                Program.Pump(Task.Delay(60));
                var retainedOffset = viewer.Offset.X;
                Click((Control)Program.Field(page, "_gameControls"), "ResourceScope-Global");
                Click((Control)Program.Field(page, "_globalControls"), "ResourceScope-Game");
                Program.Pump(Task.Delay(60));
                Check(retainedOffset > 0 && Math.Abs(viewer.Offset.X - retainedOffset) < 1,
                    "Scope switching preserves the independent horizontal scroll position");
                Call(page, "Invalidate");
                Drain();
                Check(Math.Abs(viewer.Offset.X - retainedOffset) < 1, "Metadata refresh preserves the visible resource anchor");
                var errors = 0;
                page.GetType().GetEvent("ReadFailedEvt")!.AddEventHandler(page, new Action<Exception>(_ => errors++));
                Call(page, "SetProjectName", "Missing game");
                Drain();
                Check(errors == 1 && game.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text!.StartsWith("Could not read", StringComparison.Ordinal)),
                    "IO failure is reported as an error rather than an empty library");
                Call(page, "SetProjectName", "Empty game");
                Call(page, "SetProjectName", "Global");
                Drain();
                Check(Cards(game).Length == 10, "A stale queued read cannot replace the latest game scope");
                foreach (var theme in new[] { "Forest", "Rose", "Default" })
                {
                    Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { theme });
                    SaveRender(owner, "resource-tab-theme-" + theme + ".png");
                }
                Call(panels, "SetVertical", true);
                Call(panels, "SetActivityCount", 1);
                foreach (var width in new[] { 330, 280, 800, 280 })
                {
                    owner.Width = width;
                    Program.Pump(Task.Delay(100));
                    var dock = (Button)Program.Field(panels, "_dock");

                    var tabs = new[] { "_activityHeader", "_historyHeader", "_resourceHeader" }
                        .Select(field => (Control)Program.Field(panels, field)).ToArray();

                    var icons = tabs.Select(tab => tab.GetVisualDescendants().OfType<Viewbox>()
                        .Single(item => AutomationProperties.GetAutomationId(item)?.StartsWith("PanelIcon-", StringComparison.Ordinal) == true)).ToArray();

                    var spinner = (Control)Program.Field(panels, "_activitySpinner");
                    var caption = tabs[0].GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Activity");

                    var next = icons[0].IsVisible
                        ? (Control)icons[0]
                        : caption;

                    Check(icons.All(icon => icon.IsVisible == (width == 800)), "Tab icons follow available width together at " + width);
                    Check(spinner.IsVisible && spinner.TranslatePoint(default, tabs[0])!.Value.X >= 0
                        && spinner.TranslatePoint(new Point(spinner.Bounds.Width, 0), next)!.Value.X <= 0,
                        "Active spinner remains visible before the Activity icon or caption");
                    SaveRender(owner, "panel-icons-busy-" + width + ".png");
                    var expected = Math.Min(110, (dock.TranslatePoint(default, panels)!.Value.X - 6 - 8) / 3);
                    Check(tabs.All(tab => Math.Abs(tab.Bounds.Width - expected) <= 1)
                        && tabs[0].TranslatePoint(default, panels)!.Value.X == 0
                        && tabs[2].TranslatePoint(new Point(tabs[2].Bounds.Width, 0), dock)!.Value.X <= -6,
                        "All three headers share available space up to normal width and clear the dock at " + width);
                }
                Call(panels, "SetActivityCount", 0);
                SaveRender(owner, "resource-tab-narrow.png");
                Check(Button((Control)Program.Field(page, "_gameControls"), "ResourceScope-Global").Bounds.Right <= 260,
                    "Both scope selectors fit the narrow docked page");
                Click(panels, "ProjectPanel-Activities");
                var sharedSave = Save("New global resource", null);
                Call(panels, "ShowSavedResource", sharedSave);
                Drain();
                Check(page.IsEffectivelyVisible && global.IsEffectivelyVisible && Cards(global).First() == sharedSave.Id,
                    "Saving a global resource opens Resources at the global card");
                Call(panels, "ShowSavedResource", Save("Local resource", "Global"));
                Drain();
                Check(game.IsEffectivelyVisible && (bool)running.GetValue(Program.Field(game.Children.First(), "_arrival"))!,
                    "Saving to a game named Global reveals and animates the game card");
                Call(page, "Invalidate");
                ((IDisposable)page).Dispose();
                Drain();
                Check(game.Children.Count == 0 && global.Children.Count == 0, "Closing cancels reads and prevents stale card publication");
                Check(page.GetVisualDescendants().Any(item => item.GetType().Name == "BrowserView") == false,
                    "Resource listing creates no preview browsers");
                VerifyFallbacks(owner, newer);
                VerifyStartingPoint(owner, newer);
                VerifyScanLimit(root, library);
            }
            finally
            {
                ((IDisposable)page).Dispose();
                owner.Close();
            }

            ResourceBundleDto Save(string name, string? scope, string filename = "story.txt")
            {
                var id = "resource-" + Guid.NewGuid().ToString("N");
                var staging = library.CreateStagingAsync(id, CancellationToken.None);
                Program.Pump(staging);
                File.WriteAllText(Path.Combine(staging.Result, filename), "A plain text resource for the card page.".PadRight(1024));
                var completed = library.CompleteCaptureAsync(id, name, "Offline agent", filename, CancellationToken.None);
                Program.Pump(completed);
                var saved = library.SaveAsync(completed.Result, name, scope, CancellationToken.None);
                Program.Pump(saved);
                Program.Pump(library.DiscardAsync(id));

                return saved.Result;
            }

            void Drain()
            {
                Program.Pump((Task)page.GetType().GetProperty("Completion")!.GetValue(page)!);
                Program.Pump(Task.Delay(80));
            }
        }

        private static void SaveTestPreview(ResourceBundleDto bundle)
        {
            using var photo = new SkiaSharp.SKBitmap(256, 144);
            photo.Erase(SkiaSharp.SKColors.MidnightBlue);
            using var canvas = new SkiaSharp.SKCanvas(photo);
            using var paint = new SkiaSharp.SKPaint { IsAntialias = true, Color = SkiaSharp.SKColors.CornflowerBlue };
            canvas.DrawCircle(128, 72, 44, paint);
            paint.Color = SkiaSharp.SKColors.Gold;
            canvas.DrawCircle(128, 72, 24, paint);
            using var encoded = photo.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            var png = encoded.ToArray();
            Program.Pump(new ResourcePreviewStore(bundle).SaveAsync(png, png));
        }

        private static void CheckScopeInk(Button heading, string layout)
        {
            ComposedAlignmentChecks.CheckTabInk(heading, layout + "-" + AutomationProperties.GetAutomationId(heading),
                heading.GetVisualDescendants().OfType<TextBlock>().Single(), heading.GetVisualDescendants().OfType<Viewbox>().Single());
        }

        private static void VerifyFallbacks(Window owner, ResourceBundleDto source)
        {
            var app = Assembly.Load("GameStudio.App");
            var icons = app.GetType("GameStudio.App.StudioIcons")!;
            var select = app.GetType("GameStudio.App.ResourceThumbnailView")!.GetMethod("FallbackIcon", BindingFlags.Static | BindingFlags.NonPublic)!;
            var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };

            var groups = new[]
            {
                ("TextDocument", "txt TXT"), ("VideoCamera", "mp4 webm ogv"), ("Code", "js css json"), ("HtmlFile", "html htm"),
                ("Landscape", "svg gif png jpg jpeg webp"), ("ArchiveFile", "zip 7z RAR tar tar.gz bz2 xz zst jar cab"), ("Package", "bin glb"), ("Sound", "wav mp3 m4a ogg oga")
            };

            foreach (var (glyph, extensions) in groups)
            {
                foreach (var extension in extensions.Split(' '))
                {
                    var media = ResourceLibraryStore.MediaType("sample." + extension);
                    Check(Equals(select.Invoke(null, new object[] { media, "sample." + extension }), icons.GetField(glyph)!.GetRawConstantValue()),
                        extension + " uses the " + glyph + " fallback");
                }

                var name = "sample." + extensions.Split(' ')[0];

                var file = (ResourceFileDto)typeof(ResourceFileDto).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                    .Invoke(new object[] { name, source.Files[0].Path, 10L, ResourceLibraryStore.MediaType(name) });

                var bundle = (ResourceBundleDto)typeof(ResourceBundleDto).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                    .Invoke(new object[] { source.Id, name, "", "", source.CreatedAt, source.Directory, source.Scope, new[] { file }, false });

                row.Children.Add((Control)Program.Create("ResourceCardView", bundle, false, null!));
            }
            owner.Width = 1760;
            owner.Height = 180;
            owner.Content = row;
            SaveRender(owner, "resource-file-types.png");
            Check(row.GetVisualDescendants().OfType<Border>().Count(item => item.GetType().Name == "ResourceThumbnailView"
                && item.GetVisualDescendants().OfType<StackPanel>().Single().Children.Count == 2) == groups.Length, "Every fallback shows the resource and type pair");
            owner.Content = null;
            foreach (var card in row.Children.OfType<IDisposable>())
                card.Dispose();
            owner.Width = 280;
        }

        private static void VerifyStartingPoint(Window owner, ResourceBundleDto source)
        {
            var bundle = (ResourceBundleDto)typeof(ResourceBundleDto).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object[] { source.Id, source.Name, source.Description, "Imported file", source.CreatedAt, source.Directory, source.Scope, source.Files, true });

            var card = (Control)Program.Create("ResourceCardView", bundle, false, null!);
            using var lifetime = (IDisposable)card;
            owner.Content = card;
            owner.Height = 180;
            Program.Pump(Task.Delay(100));
            var artwork = card.GetVisualDescendants().OfType<Border>().Single(item => item.GetType().Name == "ResourceThumbnailView");
            var badge = card.GetVisualDescendants().OfType<Border>().Single(item => item.GetType().Name == "StartingPointBadgeView");
            using var snapshot = new Bitmap(Path.Combine(AppContext.BaseDirectory, "resource-tab-game-horizontal.png"));
            foreach (var showImage in new[] { false, true })
            {
                if (showImage)
                    artwork.Child = new Image { Source = snapshot, Stretch = Avalonia.Media.Stretch.UniformToFill };
                SaveRender(owner, "resource-starting-point-" + showImage + ".png");
                var centre = badge.TranslatePoint(new Point(badge.Bounds.Width / 2, badge.Bounds.Height / 2), artwork)!.Value;
                Check(Math.Abs(centre.X - artwork.Bounds.Width / 2) <= 0.5 && Math.Abs(centre.Y - artwork.Bounds.Height / 2) <= 0.5
                    && badge.IsHitTestVisible == false, "Starting point badge centres over the artwork without intercepting clicks");
                var footer = card.GetVisualDescendants().OfType<TextBlock>().Single(item => AutomationProperties.GetAutomationId(item) == "ResourceFooter");
                Check(footer.Bounds.Height == 16 && footer.Text!.EndsWith("KiB", StringComparison.Ordinal)
                    && card.GetVisualDescendants().OfType<TextBlock>().All(item => item.Text != "Imported file"),
                    "Imported starting points retain one size and count line without origin text");
            }
            owner.Content = null;
        }

        private static void VerifyScanLimit(string root, ResourceLibraryStore library)
        {
            var folders = Path.Combine(root, "games", "Many", "resource");
            for (var index = 0; index < 1025; index++)
                Directory.CreateDirectory(Path.Combine(folders, "folder-" + index));
            File.WriteAllText(Path.Combine(root, "games", "Many", "game.html"), "Offline fixture");
            var listing = library.ListWithStatusAsync("Many", CancellationToken.None);
            Program.Pump(listing);
            Check(listing.Result.GameLimited && listing.Result.GlobalLimited == false,
                "Bounded enumeration reports omitted folders separately for each scope");
        }

        private static string[] Cards(StackPanel panel)
            => panel.Children.Where(item => item.GetType().Name == "ResourceCardView")
                .Select(item => ((ResourceBundleDto)item.GetType().GetProperty("Bundle")!.GetValue(item)!).Id).ToArray();

        private static Button Button(Control owner, string id)
            => owner.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == id);

        private static void Click(Control owner, string id)
            => Button(owner, id).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

        private static object? Call(object owner, string name, params object[] args)
            => owner.GetType().GetMethod(name)!.Invoke(owner, args);

        private static void SaveRender(Window owner, string name)
        {
            Program.Pump(Task.Delay(60));
            using var image = new RenderTargetBitmap(new PixelSize((int)owner.ClientSize.Width, (int)owner.ClientSize.Height));
            image.Render(owner);
            image.Save(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
