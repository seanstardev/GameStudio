# Studio Explorer

The public checkout supplies the starter and published demos. Standalone
Explorer also accepts the private authoring solution folder for browsing
working games, demos and logs. Use the integrated viewer for live references
and prompt simulation across both checkouts.

Build this project from Visual Studio or run these commands at the checkout root
with the [Studio prerequisites](../../README.md#building-and-launching).

```powershell
dotnet build source/GameStudio.StudioExplorer

# Optional JavaScript checks require Node.js 20 or later.
node source/GameStudio.StudioExplorer/build.mjs --check
node --test (Get-ChildItem source/GameStudio.StudioExplorer/.Test/*.test.mjs).FullName
```

The pinned Microsoft.Build.NoTargets SDK gives Visual Studio a build project
without shipping another assembly. The normal build runs [GameStudio.Build](../GameStudio.Build/README.md). The output is [StudioExplorer.html](../../StudioExplorer.html).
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
The standalone filename stays stable for existing bookmarks. Live reference
documents come from Studio or the selected repository.
Reference shows the original templates and patch rules. Use Prompt on a game or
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
