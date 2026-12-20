# Studio UI Gallery

Run [view-gallery.cmd](../../view-gallery.cmd) from the repository root, or start GameStudio.Gallery under Tests in [GameStudio.sln](../../GameStudio.sln). Windows x64, the Studio .NET 10 SDK and WebView2 are required for the complete live experience. The launcher builds once on demand into artifacts/check/gallery. Close the gallery before rebuilding into that location. There is no source watcher.

## Card overlays

Open [view-card-overlays.cmd](../../view-card-overlays.cmd) or select **Card overlays**
in the Gallery. This filter contains 62 examples. Search inside the filter for
Activity, History or Resources to compare one family. Select a thumbnail and use
Previous and Next to compare the frames, or Open live to interact with a dialog.

| Family | Examples | Variations |
| --- | ---: | --- |
| Activity details | 13 | Waiting, processing, ready, blocked, applying, succeeded, cancelled, failed, rejected, each of two numbered faults, an error without a fault number and expanded technical information |
| Other Activity dialogs | 3 | Discard a pending update, resource delivery with Retry, stopped delivery |
| History details | 15 | Applied, undone and redone for V4A, Aider, explicit Aider, data changes and legacy entries without format information |
| History confirmations | 6 | Undo and Redo for one, three and eight changes, including the truncated summary |
| Saved resources | 13 | Text and Markdown in their initial and edited states, WAV, JSON, SVG, ZIP, PNG, WebM, HTML, JavaScript and GLB |
| Resource contexts | 7 | Protected starting point, starting point selection, multiple files, incoming text with and without a game, incoming Markdown and image |
| Resource actions and snapshot | 5 | Rename, empty and duplicate names, delete and snapshot preview |

[CardOverlayCatalogue.cs](Catalogue/CardOverlayCatalogue.cs) registers the variants
alongside existing resource dialogs in [SceneCatalogue.cs](Catalogue/SceneCatalogue.cs).
The resource delivery examples use Studio's details dialog with a local copy of
the body normally assembled by MainWindowView. Retry disables itself without
contacting an agent. The samples use disposable data. Open live to switch files,
change preview mode or try controls. These operations do not change a real game.

[ResourceFrames.cs](Preview/ResourceFrames.cs) captures Studio's browser content
offscreen for static thumbnails. Open live uses WebView2 directly. GLB and ZIP
show Studio's current unsupported-preview message. The Gallery adds no viewer.

## Checkpoint review

Run `view-gallery.cmd --checkpoints` for a filtered start. Select Current, A or B
and stay in an interactive inspector mode to switch treatments on the same frame.
Try image opens a local screenshot for that example only. Fit image and 200% show
the cached sample. The study uses the real checkpoint shader for Current and
two Gallery-only alternatives. Saved milestones remains the live empty fixture.
All overlays groups the owned dialogs across categories. Select Open live to
exercise one.

## Inspection

- Filter by category or search a scene, group or source class. Star a tile to keep it in Favourites.
- Select a tile for original size in Avalonia layout units. Ordinary examples are live. Owned dialogs open first as a captured frame so you can inspect them without a modal window blocking navigation. **Open live** starts a fresh resizable sample and opens its real dialog. Narrow and Medium select the live owner width for dialogs.
- Use Previous and Next or Alt+Left and Alt+Right. Escape closes the inspector. Fill window lets a control reflow. Fit image and 200% image use a captured frame, so moving indicators are still in those two modes.
- Choose any built-in Studio theme. Refresh regenerates previews for that theme from the loaded build. Relaunch via the script to see source edits.
- Coverage compares registered and rendered types with Studio classes ending in View or Dialog. A dash is a review prompt. A tick says nothing about untested states. Wait for thumbnails to finish before reviewing coverage.

## Ownership and isolation

[SceneCatalogue.cs](Catalogue/SceneCatalogue.cs) declares the scenes. Add an entry when a new screen or useful state appears. Use the real control or its owned dialog entry point and supply fictional data in [ControlExamples.cs](Example/ControlExamples.cs) or [OverlayExamples.cs](Example/OverlayExamples.cs). The gallery references the app directly. Keep application commands disconnected from fixtures. Window chrome, native file pickers, the full startup sequence, real game execution and account sign-in remain outside the gallery.

Workspace examples combine Studio controls around an offline chat and placeholder game. They do not boot MainWindowView. Browser-message thumbnails use popup content on a synthetic backdrop. The live examples host [BrowserView](../GameStudio.App/View/Browser/BrowserView.cs) with a local in-memory HTML page. [BrowserExamples.cs](Example/BrowserExamples.cs) obtains the initialized controller using reflection, so recheck that adapter after browser ownership changes. Captured text, sample snapshot art, history and resource metadata are fictional. Some files only illustrate extension-based fallback icons. Dialog saves and destructive actions have no live project target. The applying cover dismisses automatically.

The gallery and render worker each use a unique disposable workspace under %LOCALAPPDATA%\GameStudio.Gallery\Sessions. Session cleanup is best effort when Windows still holds browser files. Favourites and the Cache folder persist. [PreviewCache.cs](Preview/PreviewCache.cs) keys PNGs by gallery and Studio assembly IDs and theme. The renderer publishes complete files and yields between examples. Switching theme or closing the gallery asks the worker to stop between examples. Old cache folders can be removed with the gallery closed.

## Verification

Run `view-gallery.cmd --smoke` to exercise the thumbnail worker or reuse its cache, decode the frames, filter the gallery, navigate the inspector, test sizing and change theme. Gallery.png, CardOverlays.png, Compact.png and Inspector.png are written in %LOCALAPPDATA%\GameStudio.Gallery. Failures go to failure.log or the affected preview's .error sidecar. The executable also accepts `--render Forest` to populate a theme without opening a desktop window.

Use the separate [alignment viewer](../GameStudio.App/.Tools/view-alignment.cmd) for pixel checks and simulated input states. Use [NativeUi](../GameStudio.App/.Test/NativeUi/README.md) for native behaviour and WebView2 lifetime checks. The gallery is a developer tool and stays out of Studio distribution.
