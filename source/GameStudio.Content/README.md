# Game Studio content

This portable library owns supplied content, portable folder discovery and Data
installation. The assembly has no UI, browser, Core or Engine dependency.
The build reads Engine's JavaScript library and catalog codec and App's SVG.
[Studio Explorer](../GameStudio.StudioExplorer/README.md) owns its UI and samples.
[GameStudio.Build](../GameStudio.Build/README.md) assembles the shared resources. App selects its
policy explicitly through StudioRuntime's startup --authoring argument. No
argument selects installed policy; the library itself has no command-line parsing.

Data is the developer's authored source. Workspace is excluded from normal
project item discovery and recursive packaging. The explicit demo exporter reads
only game.html and snap.png from eligible Release checkpoints; all other runtime state stays private. Build owns
shell source, packaging/session tools and ignored Generated snapshots. Normal
bin/obj remain with each owning project.

Studio stores editable games under Workspace/games and demos under Workspace/demos.
Both policies use Workspace/games for editable games.

Authoring reads current Data at each operation without repairing or deleting it.
Missing authored files are errors. Installed mode reconciles Data against its
embedded manifest, verifies bytes again when consumed, and never cleans Workspace
or the selected parent folder. Both policies reject linked paths. An installed
build refuses a Content project root rather than overwriting developer source.

Every normal Content build regenerates Data/index.html from Build/Shell, then
validates and snapshots Data plus clean demo payloads for embedding. Generation failure fails the
build. The editor embeds GameStudio.App/Assets/game-studio.svg for its tab and
toolbar at generation time. Published games retain their own optional
host/favicon.svg. The game container's separate embedded loader remains with Engine.

GameStudio.Build discovers Workspace/games. For Release candidates it
builds ReleaseDemos.cs with the .NET 10 SDK in an isolated temporary directory.
The tool calls Engine's CheckpointStore without adding a runtime dependency
to Content. For each game, the highest numbered Release checkpoint supplies
Demo/<game>/game.html and its own snap.png. Live files, Alpha and Beta
checkpoints are never substituted. No eligible games means zero demos.
Data/Demo remains reserved. The Engine verifies checkpoint integrity, including
private state, but only the two demo files enter the package. Missing required
files, corruption, invalid containers, linked paths and changed selections fail
the build. No working copy is modified.
Run node --test source/GameStudio.Content/Build/demo-export.test.mjs from the repo root.
Compressed checkpoint bytes are kept intact. Readable legacy releases use
Engine archive compression for the distributed copy only. The trusted wrapper imports Engine's shared browser catalog
decoder during its build. Regenerate [Studio Explorer](../../README.md#studio-explorer) when changing the decoder.


Developer Workspace/demos contains the Square, Circle and Triangle HTML files.
Local thumbnails are optional and excluded from the checkout. The contained native --demo-fixtures check creates and
loads reproducible copies under its own output; installing those validated files
into the developer demos folder is explicit, never a build-time overwrite.
Installed Studio delivers the packaged demos into Workspace/demos on first use
and whenever the demo package changes. Workspace/settings.xml stores a single
DemoVersion covering the supplied paths and hashes of both files. An unchanged
package leaves manual deletions alone. Game Studio → Restore missing demos
installs missing folders only. Authoring never runs either operation.

An update checks game identity before replacing a changed pair in an existing
folder. The browser checks identity outside the installation lock. Studio
checks the game and screenshot again under the lock and skips replacement
if either has changed during validation. Studio stages game.html and snap.png together in Workspace/temp and
retains the previous directory until publication succeeds. An interrupted
swap is retried on the next delivery. Folders outside the package, conflicting
game IDs, extra files and independent games remain untouched. A renamed demo
uses its new package path. The old folder remains.

The shell game surface is a clipped, positioned viewport with an absolute iframe
filling its width and height. The authored starter centres a responsive creation
placeholder with a game-window-plus SVG motif and neutral copy shared by blank,
resource and import creation. Only Editor shows the native Create game hint;
Published and direct standalone omit it. Existing games retain their own embedded
layouts; changing the template only affects newly created games. Native
`--game-bounds` checks cover wide/narrow/short/small panes in both modes,
standalone presentation and oversized-child containment. Current evidence:
artifacts/check/starter-create-icon-20261206/.

Wrapper theme is supplied by the host startup packet and updated through
`gameStudioShell.setTheme`. The shell validates resolved palette snapshots and
uses CSS variables; inner game styles are independent.

From the repository root:

```text
dotnet build GameStudio.sln
dotnet run --project source/GameStudio.Content/.Test/Content.Tests.csproj
node source/GameStudio.Content/Build/Shell/build.mjs
```

Builds need the .NET 10 SDK and existing Node.js 20 or newer. Running an installed
application does not need Node.js. Prompt/reference edits in authoring Data take
effect on the next request without compilation; native code changes still need
a build and restart.

The extensionless session beside the executable contains one fully qualified
existing Game Studio folder. Missing, empty, invalid, relative or unreadable
values fall back to the executable directory. The selected root contains Data
and Workspace. Selection never transfers Workspace. Save errors propagate to App;
an unpersisted selection is not promised to survive restart.

Normal developer Debug/Release builds recreate a missing/invalid session pointing
to this Content project, while retaining a valid deliberate selection. Isolated
test output is never redirected to the real developer Workspace. Publishing
uses the same installed-by-default binary; no authoring source toggle is needed.
Local session files are not published. Installed mode still refuses to reconcile
an authoring project root; --authoring must be explicit for that root.


Playback buttons return keyboard focus to the hosted game immediately. A pointer
volume drag returns it on release; keyboard volume adjustment retains focus until
Enter/Escape. Delayed mode confirmation/reload must respect focus moved elsewhere.
The current behavior and verification are in
game modes.

The wrapper paints its existing loading animation from initial HTML, revealing
empty-workspace controls only after a confirmed no-game result. The cover ends
when the acquired game is launched; it must not hide the game’s own startup or
title screen while waiting for final readiness. Failures retain a Retry action.
This wrapper change does not rewrite game containers or the starter template.

## Shared artwork

Edit [artwork.json](Build/artwork.json) and the [Studio logo](../GameStudio.App/Assets/game-studio.svg). The desktop build generates StudioIcons.g.cs in the intermediate directory. The normal content build creates the index from the same paths, updates only the creation mark of the bundled starter if necessary and refreshes the offline review data when the docs are present. The desktop icon target derives the application icons from the logo. No extra icon command is required. Changes take effect on rebuild. A deployed index must be replaced with the rebuilt copy.

The gameMarks entry shares the controller, lower frame and stroke width between CreateGame and GameWindow. Do not edit generated paths. The starter remains a complete game without host commands or a forced favicon. The build does not rewrite workspace games, saved copies, agent identities or published games. The volume meter and loading indicators are specialised controls. The packaging fixture changes master paths and verifies propagation and stable repeat builds.

## Standalone opening screen

With no game selected the standalone index shows one central Open game button inside the dashed drop target. The original-file assurance appears below it. Opening a game moves the open action and status into the toolbar. File drops still work across the window. An invalid replacement leaves the current game in place. Hosted mode keeps file selection with the host.

When opening a file, the standalone shell uses the file name in its loading caption. A rejected first file offers Choose another file. An invalid replacement keeps the running game visible with a brief notice. Startup errors offer Retry and expandable Details. A hosted wrapper retains its declared host on retry. The game controls its own first paint after handoff.
