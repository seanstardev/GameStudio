# Game Studio

Game Studio is a Windows desktop editor for standalone HTML games. It uses
Avalonia for the native interface and WebView2 for hosted browser content.
Start in **Authoring** to work from a checkout.

## Building and launching

Install the .NET 10 SDK and WebView2 runtime. Use a Visual Studio version
that supports the SDK selected by [global.json](global.json). The first
restore needs access to NuGet. The solution, launcher and resource checks
use .NET alone for generation. Node.js 20 or later is only needed for
JavaScript tests and development tools that explicitly invoke it.

From the checkout root, run

```powershell
dotnet restore GameStudio.sln --locked-mode
dotnet build GameStudio.sln --no-restore
dotnet build GameStudio.sln -c Release --no-restore
.\source\GameStudio.App\start.bat
```

To verify Release resources, History dependency notices and compiler paths, run this in PowerShell 7 from the checkout root.

```powershell
pwsh -NoProfile -File source/.Test/verify-build.ps1 source/GameStudio.App/bin/Release/net10.0-windows -Release
```

Use the published directory instead to check a distribution. Debug builds keep
local source paths for debugging. Omit the switch when checking Debug resources.
Keep the LF rules in [.gitattributes](.gitattributes) when editing embedded
text or artwork. A change of line endings can change the generated HTML.
The [clean build check](source/GameStudio.Build/README.md#clean-build-check)
also tests regeneration from the Git index with Node and npm unavailable.

The launcher builds Release and passes `--authoring`. In Visual Studio, open
[GameStudio.sln](GameStudio.sln), select GameStudio.App as the startup project
and choose **Authoring**. The checkout includes five games in progress and
three shape demos. Studio also works with an empty workspace.
Create a game or import a supported HTML file. No existing games, sign-ins or
private test captures are required to build.

## Updating NuGet packages

Visual Studio and command-line restores use locked mode by default across
the solution. Projects that maintain a `packages.lock.json` should keep it
in Git. If an ordinary restore fails, check the first NuGet error and your
package sources. Leave locked mode enabled while troubleshooting.

For a deliberate update, edit the `PackageReference` version in the owning
project. From the repository root, allow NuGet to recalculate the lockfiles
for that restore only, then verify the result with the normal settings.

```powershell
dotnet restore GameStudio.sln --force-evaluate -p:RestoreLockedMode=false
git diff -- "*.csproj" "*packages.lock.json"
dotnet restore GameStudio.sln
dotnet build GameStudio.sln --no-restore
```

Stop if the update restore fails. Review changes in dependent projects too,
run the affected tests and commit the project and corresponding lockfile
changes together. Keep the shared setting in [Directory.Build.targets](source/Directory.Build.targets)
in place.

## Solution and runtime folders

- [App](source/GameStudio.App/README.md) owns the native UI, browser integration
  and user actions. See [native UI tests](source/GameStudio.App/.Test/NativeUi/README.md).
- [GameStudio.Build](source/GameStudio.Build/README.md) generates browser
  resources, artwork, the game API and build snapshots. It runs only on the developer machine.
- [Content](source/GameStudio.Content/README.md) owns supplied Data, the
  starter, agent instructions, shell build and demo packaging.
- [Studio Explorer](source/GameStudio.StudioExplorer/README.md) owns the
  standalone and embedded viewer, samples and browser checks.
- [Core](source/GameStudio.Core/README.md) owns portable response contracts.
- [Engine](source/GameStudio.Engine/README.md) owns game containers, patch
  validation, project storage and the [JavaScript library](source/GameStudio.Engine/Library).
- [History](source/GameStudio.History/README.md) implements XML and VCDiff
  transitions. [Platform](source/GameStudio.Platform/README.md) supplies native
  services such as moving a project to the system trash.

The extensionless `session` beside the executable selects an existing absolute
folder. A normal development build defaults it to `source/GameStudio.Content`
and retains a valid existing selection. Without a usable session the app uses
its executable folder. The current working directory does not choose a workspace.

**Authoring** reads the checkout's Data files directly. **Installed** manages
its own Data from the embedded manifest, including replacing files and removing
unexpected content in that directory. Use an isolated installation directory
for installed testing. Installed mode refuses the authoring project as its root.
Only the eight named `game.html` files in the root ignore rules are shared from
Workspace. Keep snapshots, History, checkpoints, saves, resources, prompts,
profiles and settings local. A game includes authored levels and embedded
documentation. Review the entire change for private material before sharing it.

Editing a shared game changes the tracked file. To experiment privately, import
a copy under a different name. Coordinate changes to the same game and close it
before pulling updates. If Studio detects a conflict with local History, use
Game recovery and back up your work before choosing which version to keep.

Keep sessions, logs and generated build artifacts local. Never distribute a whole development output directory.
A local build can embed game and thumbnail pairs from Release checkpoints.
Inspect the package manifest separately before sharing binaries.

## Studio Explorer

Open [StudioExplorer.html](StudioExplorer.html) in desktop Chrome or Edge.
Choose **Browse** and select the directory containing GameStudio.sln. A local
page shows its containing directory for copying. Explorer reads project files
from the selected checkout. The starter is available without a populated Workspace.
The Studio menu opens the integrated version.

Build GameStudio.StudioExplorer in Visual Studio or run
`dotnet build source/GameStudio.StudioExplorer` to regenerate just the page.
Building GameStudio.App also builds Explorer and embeds the same HTML. After changing inputs,
include the regenerated file and run the [resource checks](#building-and-launching).

## Studio UI Gallery

Run [view-gallery.cmd](view-gallery.cmd) to inspect native controls.
The [gallery guide](source/GameStudio.Gallery/README.md) covers examples and verification.

## Current project workflow

Game Studio stores the game in `game.html`. Project requests build the agent's
source document in memory from committed state. The shared
[request composer](source/GameStudio.Engine/Library/request-composer.mjs) and
[project source formatter](source/GameStudio.Engine/Library/project-source.mjs)
define the generated text. Review the [agent reference](source/GameStudio.Content/Data/Agent/agent-reference.txt)
for the editing contract. Aider is the default. Aider Explicit and V4A are also
available. Multipart uploads are disabled.

Studio stages discovered replies in memory. Review the result and choose Apply
to commit. Validation runs against current documents. Conflicting edits reject
the update as a unit. Keep routing, protected paths and the distinction between
file contents and Explorer annotations intact.

## XML/VCDiff history

Authored Data belongs to the game and participates in History. User progress
stays separate. The project's `state/base.html`, `state/applied/` and
`state/redo/` support reconstruction and Undo/Redo. Checkpoints may contain
private data. Use the Studio operations to restore them. Avoid copying runtime
folders into test fixtures.

## Third-party notices for examples

Willowmere includes generated Tailwind CSS 3.4.17 in host/utilities.css.
The [Tailwind Labs MIT licence](source/GameStudio.Content/ThirdParty/TailwindCSS-3.4.17-LICENSE.txt)
covers that stylesheet in both the [editable example](source/GameStudio.Content/Workspace/games/Willowmere/game.html)
and the [historical test fixture](source/GameStudio.Engine/.Test/Fixtures/Games/willowmere.html).
The notice comes from the [upstream release](https://github.com/tailwindlabs/tailwindcss/blob/v3.4.17/LICENSE).
Keep it with either example when distributing it separately from the repository.

## Maintained guides

For a focused verification run after the Release build, use

```powershell
dotnet run --project source/GameStudio.Engine/.Test/ProjectEngine.Tests.csproj -c Release --no-build -- --golden-patches
node source/GameStudio.App/.Test/check-provider-pages.mjs
```

The first command exercises the frozen patch corpus independently of the game
fixtures. The second runs offline browser checks with synthetic content.
Install Chrome or set `CHROME_BIN` to its executable. See the
[provider fixture guide](source/GameStudio.App/.Test/fixture/provider-pages/README.md)
for the boundary between routine tests and optional private evidence.
The optional `--native-engine-current` App test reads the five named games
and copies any available local History and Studio metadata into its private test directory. Use disposable
test workspaces and keep real browser accounts out of automated checks.
