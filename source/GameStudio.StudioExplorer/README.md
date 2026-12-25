# Studio Explorer

UI icons use the shared sprite. Explorer centres each drawing and fits its
longest side to 75% of the icon box, preserving its proportions. Set the box
size and `--icon-stroke` on the component. Use `fitInlineIcon` for standalone
SVG controls outside the sprite. The brand logo and user content keep their own sizing.

Open **StudioExplorer.html** beside GameStudio.sln after building, or open the
[checked-in copy](StudioExplorer.html) directly in desktop Chrome or Edge.
Choose **Browse** and select Workspace or the folder containing it. Explorer
checks for the games folder and either agents.xml or both resource and logs.
A new workspace needs no games or demos. All access is read-only.

Open **Developer options** and select the folder containing StudioExplorer.html.
Explorer looks for source/GameStudio.Content/Data first. For a checkout, it checks
GameStudio.sln and the code used to build prompts and read projects. For an
installation, it checks the release in Data/version.json. Run Game Studio once
after installing or updating to prepare Data. Both layouts must supply the
[required documents](defaults.json) and a readable game template. A green wrench
identifies live templates. Hover to see the folder name and relative Data path.
Otherwise the build's included documents supply Prompt and Reference.

The green wrench is an indicator only. The unplug button immediately closes
the workspace, clears preview drafts and forgets both folder choices. Choose
folders again on the opening screen. If the browser asks for read access again,
use Reconnect. To switch to included templates when a saved live folder is
unavailable, disconnect that folder on the opening screen.

Standalone Explorer opens Project on the Game template Overview whenever
it connects, including after a reload. The address stays at StudioExplorer.html.
Back, Forward, pinned tabs and reading positions last for the current connection.
Integrated Explorer continues to use Studio's active workspace and content
store automatically. Demo prompts never send a request or edit a demo.

### Build and verify

Build this project from Visual Studio or run these commands at the checkout root
with the [Studio prerequisites](../../README.md#building-and-launching).

```powershell
dotnet build source/GameStudio.StudioExplorer

# Optional JavaScript checks require Node.js 20 or later.
node source/GameStudio.StudioExplorer/build.mjs --check
node --test (Get-ChildItem source/GameStudio.StudioExplorer/.Test/*.test.mjs).FullName
```

The pinned Microsoft.Build.NoTargets SDK gives Visual Studio a build project
without shipping another assembly. The normal build runs [GameStudio.Build](../GameStudio.Build/README.md). The app embeds and ships [StudioExplorer.html](StudioExplorer.html). The build also creates a local launch copy beside GameStudio.sln.
The generator reads the current sources on every build and replaces the page
only when bytes change. Reload open tabs after rebuilding.

This project owns the web interface, sample attachments and its tests.
[Diagnostics](diagnostics.js) presents captured records. The worker in
[explorer.html](explorer.html) reads headers during discovery and loads
patches only for a selected log.
[App](../GameStudio.App/README.md) hosts the page and controls access to the
open workspace. App references this project for build ordering. Explorer reads
the App logo and default patch format directly from source. [Content](../GameStudio.Content/README.md)
supplies artwork, highlighting, the game API and shell publishing code.
[Engine](../GameStudio.Engine/README.md) owns catalog decoding and request
composition. Building Explorer alone needs no built Studio binaries or workspace.
The standalone filename stays stable for existing bookmarks. Publishing App also ships the standalone HTML beside the application.
Reference has its own tabs, pins and reading positions across games.
Returning to a Reference document through browser history keeps the current
game selected. Refresh in Reference reads the shared documents independently.
Reference opens on an index of the available documents. Each entry summarises
the document and opens it in Read view.
In Reference, use Highlights to identify placeholders in templates and patch
rules. Hover over a highlighted key for its meaning. Choose Aider to read the complete
patch instructions. Switch between Aider and Aider Explicit at the same
scroll position. Shared rules highlights the common text by default.
Patch format starts off for both Aider versions and V4A. Task controls the
request identifiers independently.
Raw and Copy use the complete selected template. Search covers both versions.
Use Prompt on a game or
the game template to preview the assembled message and attachments. Both Aider
formats insert their encoding rules into the shared Aider rules. V4A uses its
own rules. The request composer fills in the routing ID in each example.

After an App build, run the cross-project check with PowerShell 7.3 or newer.
Pass a publish folder instead to check a release before distribution.

```powershell
./source/.Test/verify-build.ps1 source/GameStudio.App/bin/Release/net10.0-windows
```

It compares the embedded Explorer with the root file and independently
regenerates the Engine API and WebView bridge to check their embedded bytes.
The [native tests](../GameStudio.App/.Test/NativeUi/README.md) cover Studio hosting.
