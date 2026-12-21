## Test inputs and ownership

Run the shared checks against a clean checkout without a working game library.
Keep test code and synthetic examples here. Real games, captured accounts,
profile copies, benchmarks and their reports belong outside the public tree.
Never run a profile-copy check against a signed-in profile.

- The default startup, demo fixture, preview isolation and repair checks use the
  public starter. The repair fixture holds startup on an unresolved promise.
  The storage startup fixture explicitly starts the SDK before signalling ready.
- For optional library checks, set `GAMESTUDIO_TEST_WORKSPACE` for the test process
  to the absolute path of a separate disposable Workspace containing `games/`.
  Unset it afterwards. Requests for real games must fail if inputs are missing.
  Use this for `--native-engine-current` on Test.exe, real startup surfaces,
  allocation measurements and checkpoint editor checks. These exercise real
  documents and game-specific editor controls. Use only a sanitised test profile
  for the profile probe. The existing explicit checkpoint project path and
  `GAMESTUDIO_GAME_HTML` persistence override take precedence.
- With this option, the preview isolation probe can load the real shader.
  Follow the software rendering precautions below. Keep this input unset for
  routine runs. Retained game-specific probes are optional diagnostics.
- The isolated bridge lifetime test deliberately obstructs a disposable profile.
  A path long enough to trigger temporary profile fallback cannot exercise
  that failure. Use a shorter harness output path for this specific check.

## Windows long paths

From the solution root, run the Release Platform.Tests executable on a local
Windows volume with a Recycle Bin. It checks the real receipt and hashes all
files including a 245-character leaf. Test.exe --long-paths exercises the
browser-facing paths, cancellation, conflicts and profile identity. Run
NativeUi.exe --checkpoint-delete and NativeUi.exe --checkpoints-3d with the
ordinary process containment. These exercise deep paths internally.

For a full deep storage run in PowerShell, keep the output inside artifacts/check
and use a new empty directory. The Engine executable creates its own private
workspaces beneath this path.

~~~powershell
$deep = Join-Path (Resolve-Path .) ("artifacts/check/" + [IO.Path]::GetRandomFileName() + "/Unicode-" + [char]0x03a9 + ("x" * 86) + "/" + ("y" * 90))
dotnet build source/GameStudio.Engine/.Test/ProjectEngine.Tests.csproj -c Release -o $deep
if ($LASTEXITCODE -eq 0) { dotnet (Join-Path $deep "ProjectEngine.Tests.dll") }
~~~

## Studio publication timing

The layout-save performance fixture records the Data planner and writer
separately. Writer mode comes from the JavaScript reply. A delta reuses
unchanged entries. Full includes structural verification of the new HTML.

## Installed demo restoration

Run NativeUi.exe --demo-restore against an installed build with at least
one packaged demo to exercise the Game Studio menu. The fixture deletes
one supplied pair inside its own workspace, restores it and compares both
files byte for byte. With zero packaged demos it checks the hidden command
only. Content.Tests exercises delivery even without Release checkpoints.

## Bridge memory and renderer loss

The loss run also reads an uncached game through the production bridge,
requires a fresh read to fail during the outage and compares the recovered
catalog with the original. Distinct HTML comments prevent cache hits.


Use a fresh Release NativeUi build in artifacts/check with its process job enabled.
Each invocation uses a private workspace and profile under the executable folder.
The source games must be present in the development Workspace. Only game.html
is copied. Run from the checkout root on Windows.

~~~powershell
$folder = 'artifacts/check/bridge-investigation/native'
dotnet build source/GameStudio.App/.Test/NativeUi/NativeUi.csproj -c Release -o $folder
& "$folder/NativeUi.exe" --bridge-soak
& "$folder/NativeUi.exe" --bridge-retention
# Check reading, validation and Data formatting before, during and after renderer loss.
& "$folder/NativeUi.exe" --bridge-close
& "$folder/NativeUi.exe" --bridge-lifetime
& "$folder/NativeUi.exe" --bridge-loss
& "$folder/NativeUi.exe" --bridge-limit
& "$folder/NativeUi.exe" --bridge-alloc
~~~

The [fixture](Check/Game/BridgeSoakChecks.cs) uses the production bridge. The first
two commands prepare one real Data addition per game, then rebuild each
captured catalog using the full JavaScript writer and verify it on reopen.
Each cycle commits a new User revision to private storage.

* Soak runs 120 pairs, measures idle at 15 and 60 seconds, requests diagnostic
  JS collection, then resumes with five publications. Use the pre-collection
  samples to judge normal behaviour.
* Retention runs 60 pairs, requesting both JS and managed collections at
  baseline and every ten pairs. Compare post-collection values separately.
* Close launches the production main window with a private template game. It holds
  an actual User save reply, requests window close and checks that the game stays
  open until the exact planned file is written once and the service is released.
* Lifetime blocks profile creation in a new private directory until the retry
  budget is spent. It then starts a new service, opens two games through Studio,
  interrupts one save via the contained renderer loss check and verifies both
  games after recovery. Finally it stops the service during a held save and
  checks that the previous record is intact. Use a short local output path so
  the disposable WebView profile does not move outside the obstruction.
* Loss interrupts a required User plan before commit. Check the old save and
  backup, reject a disconnected write and inject the stale reply during a
  fresh request after recovery. Check shutdown during backoff.
* Limit exhausts automatic recovery and checks that neither User nor Data saves can write without a plan.
* Alloc runs 20 User writes and two Data additions per game and reports
  managed allocations. Timing includes the UI pump and fixture waits.

Output uses bytes and elapsed milliseconds. Browser and native are process
private bytes. Renderer is included in browser. Resident sums browser working
sets and can double-count shared pages. Managed and JS heap samples are
subsets of their processes. The final shutdown check waits up to 30 seconds
with the harness alive. Process containment remains the last resort.

## Engine comparison

The comparison queue has been retired. Build as under [Save isolation](#save-isolation).
The parity command exercises the production bridge and checks saved results,
conflicts, deletion, stopped-service behaviour and restart.

~~~powershell
$id = [guid]::NewGuid().ToString('N')
@('parity','close') | & "$folder/NativeUi.exe" --save-isolation $id
@('read','close') | & "$folder/NativeUi.exe" --save-isolation $id
~~~

The fixture exercises Data add, unchanged and delete.
User add, conflict, 64 KiB replacement, deletion and missing deletion use the
required JS planner. Parity writes 808 before stopping the service. Check
ISOLATION unavailable and then ISOLATION 808 in the second process.

## Metroidvania gameplay and failure recovery

Use the NativeUi build and arguments under [Save isolation](#save-isolation).
From the checkout root run

~~~powershell
node source/GameStudio.Engine/.Test/Browser/milestone.mjs "$folder/NativeUi.exe" "<browser.exe>" "<playwright-core/index.mjs>"
~~~

Requires the local Metroidvania game in the development Workspace. The runner
reads only its game.html and verifies the original bytes after each session.
The [probe](../../../GameStudio.Engine/.Test/Browser/milestone-probe.mjs)
instruments a disposable copy. It steps the simulation explicitly so idle
damage cannot cause another autosave during test setup. It places the player
at real shrines and checks the decoded checkpoint against the stored room,
coordinates and revision at startup. Check the hook locations, room names
and world schema if the game changes.

Each row restarts NativeUi and the browser. The order is Studio, index,
direct play. Both editors change a room name before a User save fails,
edit it again afterwards and save Data. Direct play has no authored edits.
The lost reply case waits for the actual 30-second Host timeout. Direct
play has no Host message to drop and acts as the unaffected control.
The private workspace and browser profile remain under the build output.

## Save isolation

Run the [three-owner test](../../../GameStudio.Engine/.Test/Browser/save-isolation.mjs)
from the repository root on Windows. Supply absolute paths to a local Chromium
browser and Playwright Core. Use a fresh NativeUi build with job containment.

~~~powershell
$folder = 'artifacts/check/save-isolation/native'
dotnet build source/GameStudio.App/.Test/NativeUi/NativeUi.csproj -o $folder
node source/GameStudio.Engine/.Test/Browser/save-isolation.mjs "$folder/NativeUi.exe" "<browser.exe>" "<playwright-core/index.mjs>"
~~~

The runner creates a new GUID for each run. It reuses that private workspace
and browser profile across process restarts. The NativeUi child accepts fixed
commands over stdin, pumps Avalonia while waiting and closes on EOF. It uses
the production BrowserView and native project engine. No live workspace,
signed-in browser profile or network connection is required.

The desktop fixture runs the same reset and reload operation as the User saves
overlay after confirmation. Index opens User saves and confirms Reset progress
and reload. The fixture waits for a new game document before checking isolation.
The test requires both browser pages to see both database names. Run Firefox
separately with its default local file restrictions.

# Apply completion focus

--apply-focus creates two private template games with an offline/disabled agent.
It drives the actual MainWindow busy callbacks and native modal cover, verifies
owner focus and iframe focus, overlapping operations, and completion from a
background game without changing selection. It awaits private session shutdown.
The fixture normally activates its own test window; the 12 December evidence used
an isolated non-input Windows desktop, leaving the user's desktop/app untouched.

The same focused harness with the pre-fix app assembly fails at the final-cover
focus assertion and passes with the fix. --apply-ui retains modal input/close,
geometry, overlapping-project and failure-cleanup checks. Evidence:
artifacts/check/apply-focus-20261212/ (including private-desktop runner/logs).
The broader --staged-updates private-desktop attempt stopped during unrelated
fault-attention checks before Apply, then timed out in pending-work teardown; it
is not counted as passing or used instead of the dedicated focus regression.

# Workspace branding

--workspace-button exercises the real MainWindow update/click handlers without
opening a native picker or starting WebViews. It checks steady enabled state
across handoff/project/restoration/selection/storage/resource work, rejected busy
clicks, and retained startup/chooser/shutdown disablement. All owners and resource
staging are private to the fixture output.

--workspace-brand-preview reuses the toolbar renderer at 1000/1500 DIP widths
to verify the decorative 32-DIP GS image, high-quality interpolation, placement
left of Workspace and matching vertical centre. It renders toolbar-1000.png and
toolbar-1500.png without starting MainWindow's normal workspace journey. The
broader legacy --toolbar-preview retains its independent attachment/action checks.

# Card arrivals and steady panel tabs

--card-arrivals runs the private native activity/history presentation checks
without the separate browser prompt-posting fixture. It verifies one-shot entry,
hidden-pane deferral, reduced-motion preference, timer cleanup, unchanged layout,
collapsed Data-save entry, steady panel headers, and retained result/fault auto
navigation. Existing activity/fault identity, expansion and history pin/Redo
checks run alongside it. Mid-arrival renders are card-arrival-activity.png and
card-arrival-collapsed-save.png; normal board/save renders are retained too.
--staged-updates retains actual game-tab/taskbar attention and guarded navigation
coverage, with Activities heading checks now requiring no flashing.

# Busy upload indicator

--busy-upload renders the disabled upload spinner in all seven themes and checks
actual rotation, exact disabled brush identity, unchanged width/caption position,
busy versus other disabled reasons, confirmation precedence, Create game, Plan,
mode changes and hidden/detached timer cleanup. It uses a private PostingBarView
without starting a game or provider WebView. Retained images are busy-upload-*.png.

# Agent settings header

--check-pages (also accepted as --read-code-cards) renders the real Activities
toolbar in horizontal and vertical views, verifies Check pages below Cancel all, equal compact
heights/widths and the shared History 112-DIP command column. It repeats docking
and undocking at 430/950 DIP to retain the vertical command order, and checks
phase/resource availability, batch routing, pending disablement across snapshot
refresh and absence of card-level read actions. History's layout is unchanged. It uses no provider WebView or clipboard. The separate
[provider-page suite](../fixture/provider-pages/README.md)
tests trusted Expand/Copy fixture handlers and read-only probes of saved samples.

--agent-settings-scroll uses a private 48-agent catalog at wide/narrow/wide sizes
to verify four complete rows, the same six-DIP rail as the main strip, keyboard
scrolling, automatic selection reveal, fixed filter/hint, offset clamping after
filtering, and captured reordering while scrolling to a newly visible last row.
It retains agent-settings-four-rows.png. No game WebView or live catalog is used.

--agent-disabled-filter checks default hidden disabled agents, native Space-key
interaction, immediate enable/disable visibility, preserved drafts and real filtered
dragging across hidden neighbors. It reopens settings to verify process-only state,
then renders checked/unchecked layouts at 410/930 DIP in all seven themes, checking
indicator/label centres and inline text baselines. It uses a private catalog and
no game WebView. Evidence: artifacts/check/disabled-agents-20261212/native/.

Agent settings header (12 December 2026): --agent-order verifies Add agent at
the left edge, the text-centred Agents heading and the shared round close X at
the right edge, with a common vertical centre at narrow and wide sizes. It
checks text-centre positions at 410, 950, 1492 and 1840 DIP widths, retains the
measured offsets and wide renders, checks removal of footer Cancel and retained
Save & close, and drives the header X
through the real close/reopen path to verify unsaved notes and ratings discard.
Retained renders: agent-order.png and agent-settings-wide.png beside the harness.

# Roslyn references

Run `NativeUi.exe --composed-alignment` from a fresh build under the checkout.
The alignment viewer uses the same source discovery. Rebuild NativeUi after
adding, removing or moving App files. Its build writes the App project's
evaluated Compile list to `app-sources.txt` beside the executable, before
generation adds intermediate files. The check compares that list with App
C# files on disk, descending into subfolders and skipping test, tool, output
and linked directories. A difference fails the run. Generated icon constants
come from the built App assembly.

The nested fixture checks same-named views, a Button subclass, an icon pairing
and a deliberately omitted source. It runs separately from the two reports.
When moving a view, compare `button-source-inventory.json` and
`button-source-pairings.json` in the old and new output directories by entry,
allowing for the changed checkout-relative paths and row order.

Source button discovery uses the Roslyn assemblies from the selected .NET SDK.
Resolve them through `NetCoreRoot` and `NETCoreSdkVersion`, not `MSBuildSDKsPath`:
Visual Studio sets the latter to its own MSBuild SDKs folder, whereas dotnet uses
the .NET SDK folder. Verify reference changes with both dotnet and Visual Studio
MSBuild, including design-time resolution. No separate Roslyn package is needed.

# WebView controller lifetime

`--game-tab-controls` checks conditional per-tab Stop/Retry, exact glyph/halo
centering, smooth stationary-glyph pulse and reduced motion, hidden/detached timer
cleanup, context-menu recovery during posting, pointer reorder without activation,
outside/Escape/capture/membership cancellation, deferred metadata refresh, normal
click selection, keyboard ordering and overflow edge scrolling.
It renders the compact recovery controls and drag preview offscreen.
`--game-tab-session` uses three private template projects and checks retained
controller/DOM/draft identity, persisted OpenGames order and active selection after
restarting, background Stop/Retry without activation, and Stop without starting an
unvisited game.
`--panel-toggle` verifies both Activities/History arrow directions at wide/narrow
widths: centered glyph, circular hit area and inherited hand cursor over the glyph
and all four inner rims. It enables the control before testing actual hit targets.

`--preview-warnings` uses the same isolated workspace but stops before the shader
case. It simulates WebView2 stall reports for the selected offline agent and
checks warning attribution, silence on agent events alone, switching and recovery.

`--game-preview-isolation` restores two healthy games and one stalled preview. It checks lazy hidden startup, distinct browser groups, retained DOM
on ordinary switching, healthy rendering alongside the stalled preview, native Stop/Retry,
source availability while stopped, stall detection, publication drain ownership,
and unchanged source and copy bytes. It also verifies private cache reclamation before
Retry, separate GPU helper IDs, recovery after a native stall report, Stop during a
posting handoff, a real five-second screenshot timeout with no late preview write,
an actual renderer crash and explicit recovery, and renders the native tab-strip
controls. The optional Sector Zero case requires a software-only test
build and checks the actual WebGL renderer before starting the bad shader. On an
elevated host, environment overrides can be ignored: the 10 December evidence
uses a private source mirror with one explicit AdditionalBrowserArguments line
for SwiftShader, leaving production source and the running app unchanged. Do not
execute the bad shader on hardware while another Studio session is running.

The `--hold-publication` layout-save case now requests native Stop while an actual
Willowmere Data save is durably acknowledged but held before publication. It
checks Stop remains pending, publication/restart recovery produce identical HTML,
then Stop closes the renderer, Retry preserves saved bytes, and subsequent saves
and exact Undo/Redo still work. It uses a copied project only.

`--broken-game-repair` opens a stalled game in a private project and
uses an offline composer. It verifies native workspace availability before game
readiness, source export and real document/prompt posting with screenshots enabled
but unavailable, omission feedback, no Send click, unchanged game bytes, and
selection while preview activation is deliberately blocked. This checks authoring
access; the separate isolation fixture tests browser-group containment. Run it
sequentially with other real WebView fixtures. `--game-startup` also verifies
native repair feedback and screenshot refusal for a reported startup failure.
`--broken-game-apply` uses a separate private starter project with a deliberately
blocked renderer and suspension queue. It verifies native validation, commit,
export, Undo and Redo complete independently, with one History record and the
application cover released. This synthetic case does not alter Sector Zero.
The real Willowmere layout-save harness's `--hold-publication` case remains the
regression for durable acknowledgement and retained admission until publication.

`--startup-game-surface` restores four private starter games and checks the active
controller, native viewport bounds, visibility, clipping and window overlap before
and after resize. `--startup-game-surface-real` uses read-only copies of Castle Town,
Willowmere, Sector Zero and Metroidvania. `--startup-game-surface-profile` also copies
the retained Studio browser profile and workspace settings into the private fixture.
Provider profiles and live games are never modified. These checks establish the
native surface state; they do not reproduce a remote chat's interactive preview.
`--startup-game-surface-probe <seconds> <game> [<game> ...]` restores copies of
exactly the supplied games, selecting the first. After 1–60 seconds of observation
it checks states again and captures the active WebView to startup-game-probe.png
beside the fixture executable. Run probes sequentially. It can distinguish an
active-game failure from interference by a background game's startup without
opening real provider pages or changing the live startup list.

`NativeUi.exe --webview-lifetime` uses private profiles and verifies visibility,
native resize, theme changes and repeated close after a real controller is closed.
It also terminates only the browser PID verified inside its own fixture job,
checks ProcessFailed invalidation and one diagnostic/banner per failure, proves
an unrelated profile still works, and exercises explicit reload recovery.
Agent startup checks inject RPC_E_DISCONNECTED before navigation. They verify
recovery, the two-retry limit, immediate propagation of other COM failures and
cancellation when the original browser is no longer current.
Unrelated COM and InvalidOperationException failures are not classified as normal
controller disposal. The parent Studio process and live profiles are untouched.
The pre-fix normal app assembly reproduces the reported IsVisible exception in
the same fixture. Evidence: artifacts/check/webview-controller-lifetime-20261210/.

# Isolated layout Save performance

`--layout-save-performance <source-project> <fresh-report-directory>` runs the real
3D or 2D editor Save button through a private full Studio window, SDK, wrapper and native
engine, retaining copied applied history. The fixture starts the dedicated
service and logs the required Data planner round trip separately from total
click-to-confirmation time. All source access is read-only; writers,
profiles, snapshots and reports stay under artifacts/check. It checks snapshot
coherence, persisted positions, one History entry per Save, exact Undo/Redo and
unchanged source hashes. The report records the three XML sizes in save order. For paired tests supply
the first run's private instrumented directory as the source for both builds.
The applied diff-layout-save-harness record identifies an already instrumented
copy, so the setup patch cannot repack the input before the first timed save.
These runs also Undo and Redo the three saves across the original layout.
The optional `--wait-for-debugger` waits up to 45 seconds
before capture/timing; results distinguish Debug builds from debugger attachment.
The alternative --hold-publication option pauses only the private fixture writer
before its first HTML replacement. It proves SDK success precedes publication,
native busy/application admission remain held, receipt acknowledgements bypass the
gate, source capture waits and a copied accepted transaction recovers to the exact
same real-game HTML with exact Undo/Redo. It is a correctness run, not a benchmark.
Unheld runs record the remaining publication wait after observing confirmation
separately from derived export/UI drain. No production pause switch is added.


# Native control state checks

`--app-fullscreen` verifies whole-app entry/Escape/toggle, restoration of a maximized
window, transient hint cleanup and the three prompt caption glyphs. It renders
prompt-icons.png. `--game-fullscreen` also verifies nested app/game fullscreen and
the game WebView's app-Escape event wiring; its source locator supports isolated
artifacts outputs. `--toolbar-preview` checks the new rightmost 32px round control
and 10px separation after Open game at narrow/wide widths. Physical provider Escape
input remains a manual acceptance check. Evidence: artifacts/check/app-fullscreen-icons/.

`NativeUi.exe --game-bounds` creates one private starter game and loads the real
generated wrapper. It checks iframe containment, canvas fit/aspect ratio and
absence of document scrolling in wide/narrow/short/small panes, in Editor and
Published modes. A final oversized-child check exercises the wrapper boundary.
Per-pane browser captures are saved beside the fixture executable. It does not
rewrite existing user games. Evidence: artifacts/check/game-bounds/.

History agent attribution: --native-history loads mixed attributed/legacy journals,
renders the outlined agent pill and card artwork from a private cached bitmap, and
retains existing Undo/Redo behaviour. --posting-listening verifies the actual
activity-to-commit agent identity. Engine HistoryChecks covers journal persistence,
detail snapshots, Undo/Redo/replay and reopen. Evidence:
artifacts/check/history-agent/ at the repository root.

Per-game camera persistence is covered by --per-game-browsers (independent toggle
state and switching without destination overwrite) and --camera-persistence (two
minimal private games, real close/restart and switching both ways). The broader
--workspace-startup fixture additionally checks XML choices and game readiness. The service
--studio-state suite covers defaults, reopen and concurrent metadata preservation.
Evidence: artifacts/check/per-game-camera/ at the repository root.

`NativeUi.exe --agent-save-activities` uses a private workspace, three games and
offline provider pages. It verifies No/Yes cancellation across games, unaffected
agents, metadata-only saves, changed-URL navigation, removal, acquired resources,
pending native input and catalog-write failure/retry. It renders the actual owned
confirmation to agent-activity-confirmation.png. Run native UI fixtures sequentially.
Evidence: artifacts/check/agent-save-activities/ at the repository root.

`NativeUi.exe --toolbar-notice` renders the real application toolbar warning and
checks unchanged panel bounds, toolbar-only clipping, slide/fade completion,
dismissal, long messages, resize and detach cleanup. It uses a private content
root and never opens provider/game browsers. The render is toolbar-warning.png
beside the fixture executable.

This Windows-only fixture references the current application project and constructs actual
Avalonia controls without showing an application window or opening provider pages.
It checks that short project operations produce no transient enabled-state changes
in AI navigation, settings/refresh/folder tools or the posting toolbar. Actual
posting still disables its controls and restores them afterward.

From the GameStudio checkout, using the existing SDK/dependencies:

```text
dotnet build avalonia/GameStudioAvalonia.csproj -c Release --no-restore -o avalonia/artifacts/check
dotnet run --project avalonia/.Test/NativeUi/NativeUi.csproj -c Release
```

The fixture uses a project reference to the app and its transitive packages, not
copied DLLs from artifacts/check. This prevents stale Avalonia/framework versions
from masking current API or runtime problems. No UI stack is installed separately. Test agent metadata and temporary files stay beside its own executable;
the temporary game is removed afterward. It never writes real project files.
Provider input, game/provider screenshots, Send and sign-in are not exercised. The ordinary
service checks remain in the parent Test.csproj and exclude this UI fixture.

Pass `-- --preview` to also render the actual Game button into joystick-button.png
beside the test executable. This optional mode briefly creates a non-activated,
offscreen fixture window, closes it after rendering, and opens no provider page.

The fixture also checks Recent/Saved prompt actions, the real Click Send keyframe
overshoot and 2.5-second hold, agent sleep context requests and busy admission,
per-game agent recall and newest running-activity priority with retained browser
identity, canceled/completed/other-game/stale-request exclusion, and no all-hidden
game frame.
It attaches only local test controls; provider WebViews remain unattached.

After building, run the NativeUi executable with --startup-sync and --startup in
separate processes for the old synchronous versus asynchronous cold local-server
stage. Each prints factory return time, maximum UI dispatch gap and heartbeat count.
This measures the server stage only; production startup diagnostics cover the
workspace-restore interval. It is not a provider-network or full game-ready benchmark.

Run the built executable with `--background-ai` for a neutral local WebView test.
It verifies that pending work remains logically visible and receives animation
frames while its native host is hidden, then returns to hidden on completion.
It also checks inactive-game suspension. This mode creates a private browser
profile beside the fixture, never visits a provider and never posts input.

Run `NativeUi.exe --persistence` after building the current native check output
and generated root shell. The fixture copies the current template and Willowmere
into a private workspace. It checks host-confirmed initial Editor, embedded Save,
one history entry, reload/Cancel/exact Undo/Redo, ordinary-save warning silence and
close waiting for a commit. It never writes real projects, private saves or settings.
`GAMESTUDIO_SHELL_HTML` and `GAMESTUDIO_GAME_HTML` can select explicit private inputs.
The game no longer has a local enter-edit function; the host owns mode requests.

Run `NativeUi.exe --workspace-startup` for representative end-to-end restoration.
The fixture creates two independent starter games by default. Optional real
inputs include available baseline and History metadata. It checks the black
handoff through the first workspace layout, loader visibility, progress, input delivery,
a client resize, editor readiness, switching and saved tabs with offline agents.
Add one of the following options to the same command.

- `--five-games` restores five games with the third selected. Check the visible
  strip, spinner animation, active draft and Play confirmation. Compare with
  RestoreGameTabsInBackground disabled in a separate build. Record workspace
  visibility, Editor, Play and all-tabs layout independently.
- Add `--switch-ready` to `--five-games` with background loading enabled to click
  the next available tab. Add `--tab-preview` to capture the strip separately
  from timing runs. Use `--close-after-switch` instead of `--switch-ready` to
  close before restoration finishes and verify the saved order and selection.
- `--close-during-load` closes during restoration and checks saved tabs.
- `--loader-preview` saves `workspace-loading.png` beside the executable.
  Capturing the window adds UI work. Use separate runs for measurements.

The loader report measures from the test window's Show call. The longer
workspace report also includes later game checks. The independent input
probe reports delays through the handover and flags waits of a second or more.
Run `--new-user`, `--recovery-ui`, `--recovery-resume` and `--recovery-blocked`
individually in an isolated test output directory to check landing and recovery.

The service suite also holds the file-operation lock deliberately while reading UI
status and changing busy admission, then confirms actual file requests still reject
a deleted file despite cached display state. These measurements are detached from
Visual Studio; an attached-debugger launch remains a separate verification boundary.

Run `NativeUi.exe --apply-ui` to verify the opaque owned wait surface covers the
client area, blocks native input, retains its spinner across simultaneous applies
and restores its owner on success/failure. It also checks the posting warning's
native popup lies inside the browser bottom without covering the toolbar and
closes on dismissal/expiry. These tests use private controls and a blank browser.
The standard UI suite checks live timed ZZ expiry and an expired persisted sleep
on restart; no real provider is opened. The diff-validation fixture also verifies
that apply acknowledgement follows native cover presentation while ordinary
editor saves do not display the cover.

Run `NativeUi.exe --tooltips` to verify string and rich tooltips remain visible
while their native popup windows return HTTRANSPARENT over a button. Ordinary
interactive popups retain hit testing. This sends only a native hit-test query;
it never moves the real pointer or clicks in another app.

The diff-validation fixture checks that native activity-retry accepts canceled
Restart and failed Retry while rejecting waiting/processing/applying/succeeded
activities. Service/reader tests cover cancellation cleanup and recovery of the
original packet after a response arrives. Browser.mjs checks the Restart/Cancel
transition and right-aligned Open game/New game layout using the isolated shell.

`NativeUi.exe --toolbar-preview` renders the native top toolbar at 1000px and
1500px into toolbar-1000.png / toolbar-1500.png beside the fixture. This manual
layout preview opens only an offscreen window, without initializing providers or
a workspace. Sound/fullscreen/reload share 140px button widths and a centred group.

The linked response fixture holds the script queue across selection changes,
listener stop and same-address reload. It checks that pending work settles before
the queue is released, then closes during a real native capture. Run `--agent-pages`
for actual game switching, `--resource-mode` for reserved downloads and
`--check-pages` for queue cancellation and presentation. Allow up to 60 seconds
for initial offline navigation on a cold profile. Response deadlines are separate.

Run `NativeUi.exe --linked-diffs` after the native check build for the actual linked
artifact reader. A private loopback server requires a URI-scoped browser cookie;
the fixture checks encoded/mixed-case filenames, HTTP caching, page-owned blob/data,
Restart and privacy-safe diagnostics. It never visits a provider, posts input or
writes a real game. Recent/Saved controls use the one-file prompts.xml schema.

The same fixture checks an ignored HTTP HTML response: actual status/MIME and
marker diagnosis reach IgnoredDownloads while page text and URL secrets stay out
of evidence. Service `--ignored-downloads` covers log publication, correlation,
deduplication and capture limits independently of native provider acquisition.

That fixture also checks unmarked PRE JSON through actual native candidate
transport and confirms the typed artifact counts survive native diagnostics.
Run `node avalonia/.Test/json-artifact-browser.mjs` from the repository root for
real Chromium DOM-semantic coverage: token spans, readonly textarea/textbox,
code roles, open shadow code and hidden/editable/button exclusions. It verifies
exact diffId filtering and feeds accepted candidates to the trusted canonical
validator, including a missing-find rejection followed by a valid copy. No real
provider or project file is modified. `node --test avalonia/.Test/diff-response.test.cjs`
covers streaming, baseline/prompt exclusions, quotas, independent viewers and
the textarea current-value/default-child regression.

The current --persistence fixture copies the installed root shell, template and
Willowmere HTML into its private workspace. It no longer copies external authoring
records or old history. It tests embedded Save without reload, reopen, Cancel,
exact Undo/Redo and waiting for storage completion on close. No real game is edited.

The persistence fixture also records every game authoring-status notification.
Preference/editor saves must never set changesAtRisk. It tests risk clearing while
busy stays true and risk replay after hidden-game resume. GAMESTUDIO_SHELL_HTML can
select an isolated generated shell preview before installing root index.html.

NativeUi.exe --authoring-risk runs the focused host-warning regression: preference
and editor saves stay quiet, genuine risk displays the host banner with no game
subscriber, risk clears independently of busy, and hidden/resumed state is retained.
It closes the private fixture without running the separate full history exercise.
--persistence continues to run the full Save/reload/Cancel/Undo/Redo/close workflow.

`--commit-visibility` holds an actual inactive project apply at native cover
admission. Its controller must be logically visible, resumed and muted while its
native tab stays hidden, then return to hidden with no awake scope. This regression
uses a private starter game, the current pinned native engine and a V4A change.
It verifies one durable history entry and complete cover/awake-state release.
`--apply-delay` uses the same current path while deliberately holding admission
for one second; it must complete without a visibility rescue or an old live-game
journal. The default control-state fixture also attaches a real native engine.

`--publishing` records native Save options using real Avalonia folder resolution:
Desktop initially, remembered directory, missing-folder fallback, HTML filters and
cancel. GAMESTUDIO_PUBLISH_GAME optionally exports an exact real-game snapshot into
the fixture output for standalone Chromium loading. It never opens an interactive
Save dialog or modifies a real game.

## SEARCH/REPLACE workflow checks

Use --diff-validation for native History acceptance and --linked-diffs for readonly native cross-origin/nested frames and patch
downloads. Both use private projects; no live providers or real game files are touched.
Current packet/cache behavior is covered by ../Check/Patch/EditWorkflowTests.cs in the service suite.


The `--source-reference` fixture also checks size/alphabetical source sorting with
filtering, an independent View event and both reference icons. It renders the
Project camera toggle on/off at 800px and 520px, checks it starts enabled and always
stays left of Project even when neighbouring actions wrap. It opens no external
editor and does not change the OS clipboard. The service suite tests preview
bytes/log paths/copy text. `node studio/.Test/feedback-ui-browser.mjs` exercises the
generated shell's activity actions and compact layouts in a private browser.


The default fixture checks Recent's stacked X/Save controls and independent recent
deletion. ScrollSpacingChecks renders overflowing TextBox/ListBox/ScrollViewer
templates on both axes and an actual Instructions menu with 20 prompts; it asserts
that content/actions stop before scrollbar bounds. Images are scrollbar-spacing.png
and prompt-scrollbar-menu.png. PromptLibraryTests covers independent deletion and
restart persistence, including a write-denial fixture that preserves prior bytes.

## Agent order and busy settings checks

--agent-order uses a private catalog and real routed pointer events across wrapped
button rows. It verifies insertion feedback, outside-drop cancellation, draft/selected
identity, persistent order, retained browser instances, always-enabled cog, blocked
connection edits and queued opening during attachment transfer. It captures
agent-order-drag.png and agent-order.png. Never use real profiles/games.


### Collapsed reader and composer layout checks

`node avalonia/.Test/collapsed-code-browser.mjs` runs private Chromium fixtures
against the production reader, including hidden semantic code, baseline/prompt/
editable exclusions, exact routing IDs, incomplete/oversized payloads and DOM
immutability. `--stdin-response` additionally accepts a local JSON fixture with
uid/response/patch to verify unchanged payload extraction without executing its
HTML/scripts or printing its body. `--capture-fixture <path>` additionally accepts
allowlisted inert code trees and expected bodies; it checks grouped text byte fidelity,
later identical-container observations and detection of a genuinely new correction. `NativeUi.exe --linked-diffs` covers the same
collapsed reader through native WebView2, including visible cross-origin frames.

`NativeUi.exe --composer-layout` checks AI controls above the browser, Settings
above Refresh on the left, the retained project prompt below posting controls,
composer split restoration, game switching, narrow-window bounds and settings
coverage, native fullscreen state, Escape restoration and retained browser identity.
It writes wide/narrow layout images for review.


--composer-layout drags both linked splitters, checks the 30% larger default and
the controls below the input. --agent-order checks provider icon controls, retained
icon instances across reorders, single-surface form selection and existing drop/
persistence guards. --toolbar-preview captures the fixed toolbar's bottom divider.
The default native suite exercises both prompt dropdowns, save/delete/recall and
scrollbar reservation. Fixtures use private catalogs/profiles and no live games.


`NativeUi.exe --prompt-replacement` uses a private WebView2 page to exercise real
Chromium edits in textarea, text input, rich contenteditable and open shadow DOM.
It verifies detection/attachment-only preservation, failed attachment admission,
exact replacement after file handoff, unrelated content/attachments, focused target
selection, ambiguous refusal and native Undo. No real agent page or user profile
is used. The [offline provider-page suite](../fixture/provider-pages/README.md)
checks nonmutating selection, current production handoff ordering and exact code
discovery. Run node source/GameStudio.App/.Test/check-provider-pages.mjs from the
checkout; --captures also replays the retained private Qwen samples and verifies
the earlier Meta/Z.ai originals. This supplements native transport checks.


The --agent-order fixture also verifies cog-only selection without dragging,
selected colors, the two-thirds/one-third configuration/rating split, separate tag container,
24 sharp-cornered rating cells with adjacent blank rank cells, Unknown reset, cumulative colors,
per-agent session retention and absence from XML. It captures agent-settings-wide.png.
The --composer-layout fixture checks the rounded camera toggle beside Project.


The prompt menu regression in the default fixture checks one/20-item Recent and
Saved menus, uniform 60px rows, two-line ellipsis/flattened previews, unchanged
recall, snug actions, height caps and arrow scrollbar cursors. It renders
prompt-menu-{False|True}-{1|20}.png. --agent-order checks the moving drag graphic,
empty origin slot, grab offset and disposal on release/capture loss; it also checks
Unknown reset, larger left-aligned ratings with the separate question-mark gap,
the wider text column and Disable's draft/main-bar behavior. Its private favicon
HTTP fixture verifies immediate cross-view cache hits, no refetch, URL changes,
cancellation and independent bitmap disposal, without visiting real providers.


--composer-layout checks the compact unboxed upload row,
upload icon and left alignment while retaining camera/Project order and splitters.

At narrow settings widths, ratings stack below the inputs so the squares and
characters remain legible. At normal widths the inputs retain two-thirds of the
body width. The lighter Unknown (?) cell follows the five rank cells with a separate wider gap.


--game-suspension uses a private intercepted HTTPS page in real WebView2. It checks
pre-navigation hiding/muting without suspension, native completion admission,
actual suspend/resume and stale-state exclusions. It also passes the documented
false outcome through the real controller's reporting path deterministically,
checking diagnostic deduplication and zero user-error events. It does not visit
providers or modify live projects. --background-ai retains its pending-agent and
inactive-game integration checks.

--agent-order also checks lift/drop pop admission and eventual cleanup, same-slot
no-op wording/order preservation, blank adjacent rating cells, the centered hint,
removed subtitle and settings divider. It renders the updated settings/drag views.

### Shared activity board

Run NativeUi.dll --activity-board against the current isolated native build.
It verifies shared card/data identity, both failure ordering layouts, Clear finished
eligibility/action routing, immutable accumulated errors, exact retained agent and
failure selection, text-only composer replacement, no Send/attachments/new activity,
stale failure rejection and native input-focus fallback. --composer-layout also
checks the Fullscreen/Settings stack, blank right placeholders and agent context
menu Refresh page/Availability structure.


### Shared disabled-control presentation

Run NativeUi.dll --disabled-style against the current isolated native output.
The fixture checks actual painted button/toggle/input colours, selected-state
retention, inherited disablement, one icon fade and restoration on re-enable.
It renders disabled-controls.png with common controls side by side for review.
No native interaction/admission policy changes; HTML/game styling is unaffected.


## Prompt pages and compact activity presentation

`--local-content` includes a pixel regression for game-only screenshots: a green
iframe is surrounded by a contrasting red shell header/footer. Captures at 520/
1000-DIP widths and 80/100/125-percent browser zoom must contain game pixels at their
edges/centre and match stored snap.png bytes. The Snap dropdown entry point is
checked too; hidden frame bounds must reject capture rather than include the shell.

`--prompt-replacement` also runs the shared document/text/screenshot request path
against a rich editor that removes images on input and moves after text insertion.
It verifies the final inline image, a fresh drop target, screenshot-off/text-only
requests, skipped images after text failure, explicit late-image recovery and
invalid metadata rejection before posting. No provider-specific selector is used.

`--history-save-cards` covers standalone collapsed Data cards and dimmed numbered
Redo cards, explicit linear pin ranges/counts, unpinning dependent steps, mutual
Undo/Redo selection, orientation/refresh retention, state-change reset and discarded
Redo cleanup. It renders horizontal, expanded and vertical History previews.
`--native-history` additionally exercises real confirmed/cancelled Undo and Redo,
one reload per batch, attributed titles and activity/close admission. The shared
fault status placement remains covered by `--activity-board`; its text-only
correction fixture follows the delivered activity heading and unknown-format hint.

`--prompt-tabs` checks four retained inputs, per-page drafts/caret, selected-editor
history/clear/recall, right-side joined outlines, larger headings, prototype posting
isolation and card/footer alignment with and without horizontal overflow. It renders
prompt-tabs.png. `--activity-board` also exercises literal Prompt-only transport in
a private intercepted WebView2 page: old text replacement, no template/files/Send/
new activity, unchanged project draft, prototype guards and focus-failure retention.
It checks shared logos/dividers, error rails/manual expansion, pop cleanup and
icon/action ordering. Composer checks retain game/editor/split/fullscreen guards.

`--linked-diffs` also verifies that an initial native snapshot completes beyond
14,000 nodes over multiple chunks before posting, retains completion diagnostics,
ignores the unchanged old response, admits a later identical code container, and
continues to detect corrections. VM fixtures separately force both node and time
yields. Service tests verify repeat-rejection feedback/decision logs and continued
listening. Copy and Post to agent use the shared correction text, preserving exact
coordinates and requesting a full patch using supplied sources.

`--activity-board` also verifies that successful correction-prompt insertion
collapses only the posted fault, preserves collapse across horizontal/vertical
layout changes, and leaves refused posts expanded. It checks compact vertical
fault rows and manual expansion. `--posting-listening` checks that a timed-out
post leaves the fault expanded while the same activity continues listening.


## Activity previews and detail modals

--activity-details verifies responsive scrollbar-free request/fault previews,
actual ellipsis output after resize, short/Unicode/multiline text, round i buttons
on activity/fault/rail, full selectable detail text, captured timestamps/state/IDs,
no log links, native owner coverage, rounded surfaces and Escape/X dismissal.
Private PNGs include activity-preview-board.png, activity-preview-small.png and
activity-details-board-ActivityFailureInfo.png. --activity-board includes these
checks in place of its superseded internal-scroll assertions, retaining existing
lifecycle/routing/posting tests.


## Additive native game workspace

`--game-workspace` checks actual native tab compression/no wrapping, overflow,
selected-tab visibility, exact action identity, disabled action admission, native
thumb dragging, fixed rail height on hover and shared activity scroller use.
It verifies dirty-dialog shaking/alignment, explicit cancellation, admitted-operation
protection, clean dismissal and nested game-area fullscreen restoration.

`--game-workspace-live` runs the real MainWindowView with private workspace,
settings and an exhausted offline test agent. It creates a game through the native
New dialog, switches retained browsers, renames through the native settings form,
opens an already retained session without duplication and drains shutdown. It
copies only the maintained template/index into its own GUID directory; it never
changes live games or visits real providers. Private fixtures/evidence are retained.
No arbitrary HTML import, ProjectEngine hookup or index control removal is implied.

PNGs: native-game-tabs-wide.png, native-game-tabs-compact.png,
native-game-settings-overlay.png and native-game-settings-real.png. Delivery
records: ../../artifacts/check/native-game-workspace-20261129/.


`--game-startup` restores two isolated projects with initial storage enabled. A
private trusted-shell hook delays its initial storage reply two seconds. The
fixture switches away while pending, checks startup prevents suspension, waits
33 seconds (past the unchanged SDK deadline), confirms final readiness released
the hold, then returns without timeout and drains shutdown. This test reproduced
the same acknowledgement failure before the fix. No live game/provider is changed.


## Agent profiles and settings actions

Run `--agent-tooltips` for actual native tooltip surface/pointer-transparency checks,
read-only rating geometry, empty/long metadata, live wake/count updates and lazy
main-button profile creation. The same focused run checks confirmed agent removal:
Cancel/default dismissal, activity admission, failed writes, immediate XML deletion,
independent drafts, retained surviving browsers and a valid empty catalog. All writes
use private fixture catalogs, never the installed agents.xml.

`--agent-order` covers selection, handle-only reordering, draft/persistence behaviour,
left/right settings actions, compact divided footer and narrow/wide layout renders.
It also checks the identity divider, equal action widths, Integration card placement,
equal-width Default (Aider)/Aider/V4A choices, initial Default selection and draft retention across selections.
`--agent-save-activities` saves a format preference while existing patch/resource
activities remain active and retain their captured format. `--posting-listening`
checks that an explicit per-agent V4A choice uploads V4A instructions despite the
Aider application default. `--resources` covers the shared destination-switch style;
its main-window fixture locates GameStudio.sln so isolated artifacts builds work.
`--rating-geometry` covers the shared saturated palette and equal settings rank cells.
`--agent-sleep` runs the existing actual availability menu/persistence/expiry checks
against the new profile content. `--publishing` retains its picker-option checks;
the storage recorder uses DispatchProxy because the current Avalonia interface
cannot be implemented directly by user code.

For example, after the Release build above:

```text
dotnet run --project avalonia/.Test/NativeUi/NativeUi.csproj -c Release --no-build -- --agent-tooltips
dotnet run --project avalonia/.Test/NativeUi/NativeUi.csproj -c Release --no-build -- --agent-order
dotnet run --project avalonia/.Test/NativeUi/NativeUi.csproj -c Release --no-build -- --rating-geometry
dotnet run --project avalonia/.Test/NativeUi/NativeUi.csproj -c Release --no-build -- --agent-sleep
```

`--prompt-tab-style` runs the prompt-only part of the broader `--prompt-tabs`
fixture: three visible modes, shared text/caret/history, busy admission, neutral outlines
and joined tab geometry at compact/wide sizes. It emits the existing prompt-join
PNGs without coupling this style check to the separate activity-card footer layout.
The default `--prompt-tabs` retains its original activity alignment assertions.

`--composer-spacing` checks the shared smaller lower-pane default, tighter webview/
upload gutter, exact left/right pane alignment, retained pixel splits, two-way
resize propagation, wrapped-control constraints and dynamically growing prompt
headings. It renders default, expanded and compact states using local controls;
no provider browser is opened.


## Current native History and lean wrapper

`--native-history` opens the embedded [Studio Explorer](../../../GameStudio.StudioExplorer/README.md).
It starts with an editable draft, uses Request changes for each patch format and
compares the chat and attachment bytes with Studio. It also checks editing,
snapshot attachments, Ask agent, game switching and the template preview.

`--native-history` exercises the integrated engine/native panels and actual WebView2:
range/pin/body-only hover, update-type labels, right-column docking/scroll anchors,
scoped mute/volume, HTML game-only fullscreen/reload and unchanged saved game bytes.
`--game-workspace-live` covers Native New/Open/settings; `--game-fullscreen` checks
retained iframe/sandbox and absence of both removed HTML sidebar forms.
The old history-info-browser/feedback-ui-browser scripts target the frozen
pre-retirement HTML sidebar as historical fixtures, not current app acceptance.

`--source-dropdown` checks source-menu sorting/filtering/reference upload, plus
real raw-pointer outside hit testing and first-click dismissal/activation. It is
the focused source/dropdown check; `--source-reference` additionally checks the camera composition and alignment
at normal and narrow widths. Geometry is compared in the shared posting-bar
coordinate space after the controls are attached and rendered.

`--panel-overlay` checks the actual native shell: the panel shares the main
window, covers game headings below the toolbar, preserves game width, excludes
the covered strip from the HWND region and restores it over repeated round trips.
It saves panel-overlay-trial.png. No panel popup is created.

### Thin-wrapper cutover

Current acceptance: --native-history, --game-workspace-live and --game-startup.
The last fixture delays the narrow storage-forwarding request to exercise inactive
startup. Native engine attachment now enables export readiness without a JS folder
connection. --diff-validation now runs the current native engine/history acceptance fixture.
The 3D checkpoint fixture uses Castle Town. The deletion fixture generates its own preview.


## Resource previews without a runtime server — 30 November 2026

--resource-transport exercises the current bundle-only interceptor directly and
through real WebView2: exact/foreign routes, single/suffix/open ranges, invalid
ranges, HEAD, cancellation, WAV and recorded WebM seeking, literal text, images,
opaque archives, HTML sandbox isolation and unfinished-stream disposal.
--preview-loading now delays actual WebView deferrals, not a local HTTP page.
--resources retains the real remote-acquisition/cookie/redirect tests using the
small test-only FixtureHttpServer TCP endpoint, plus current preview and resource
management checks. None requires ASP.NET. NoWebViews also references the current
app project and builds without ASP.NET; executing it still requires its documented
compile-time switch, which this slice does not change.


## Compact left layout

Run `NativeUi.exe --compact-left` for actual native-control layout at 400, 500,
600, 700 and 1400 DIPs. It checks the one/two-row agent cap, selected-agent visibility
through shrinking/growing, scrollbar visibility/direction/cursors, manual scrolling,
all attachment bounds and bottom gaps, normal Activity anchor stability and compact
camera alignment across all four request modes. The fixture renders PNGs beside
its isolated executable and uses no real game, provider session or user settings.
The resource fixture additionally verifies the complete minimum-size application
with fifteen agents in both lower-panel presentations.


## Dropdown heading consistency

`NativeUi.exe --dropdown-headings` renders Source, Resources, Recent prompts,
Saved prompts, Phrase book and Snapshots together in dropdown-headings.png. It
checks title styling, dividers, the singular Resource button and one rendered
icon/title pair per heading. The painted icon and initial capital must align
within half a pixel. The full word includes descenders and is logged separately.
The fixture runs without a provider, browser or workspace.

The workspace-startup fixture also prints native preparation stages, bounded
private game-startup detail and verifies that active game/agent controllers start
before later restored game preparation. It retains tab order, checks lazy inactive
agent pages, both actual game modes and per-game browser selection on switching.
It asserts both restored tab buttons are visible in saved order before activating
the background game, and that both names remain saved after closing. This catches
the active-first restoration case where backend sessions existed but only one
tab heading was published.

## Posting acknowledgement and continued listening

`NativeUi.exe --prompt-replacement` exercises actual native Chromium edits,
including a mixed two-text-file/PNG drop that preserves all attachment filenames
and the existing composer draft. It verifies browser delivery, not provider-side
acceptance of the attachments. The current fixture also exercises
consumed text and a new conversation route before the posting call returns.
It checks that progress ends on acknowledgement rather than polling a cleared editor.
`NativeUi.exe --posting-listening` uses one private offline provider page and game.
A single input event is deliberately delayed beyond a shortened transport deadline;
the same project activity survives initial posting and correction-post timeouts,
then accepts a corrected patch. Resource posting likewise retains its listener and
accepts a later delivery. It never opens a real provider or presses Send.

Build/run from the repository root with isolated output:

```text
dotnet build source/GameStudio.App/.Test/NativeUi/NativeUi.csproj --no-restore -o artifacts/check/posting-receipt/native
dotnet artifacts/check/posting-receipt/native/NativeUi.dll --prompt-replacement
dotnet artifacts/check/posting-receipt/native/NativeUi.dll --posting-listening
```

`--agent-recovery` closes a real offline agent controller twice. It checks one
automatic replacement, retained conversation URL, bounded failure feedback,
manual recovery and healthy Reload page behaviour.

`--agent-pages` uses two private games and offline intercepted HTTPS agent pages.
It covers successful navigation/SPA page persistence, owning-game callbacks,
application restart, configured-home reload, changed configuration, shutdown guards
and game iframe input after tab selection and window reactivation. It never uses the live workspace or provider accounts.

`--open-game-previews` renders the expanded chooser at wide/compact sizes, checks
preview/fallback images, title icon, labelled metadata, filtering and activating an
already-open game. Images are saved as open-game-wide.png and open-game-compact.png
in the fixture output. `--local-content` also checks that real screenshot capture
persists exact snap.png bytes without changing game.html.


## WebView process cleanup — 5 December 2026

--webview-first-paint checks the shared native BrowserView HWND before controller
creation. For each theme it exercises ordinary native painting and probes the
erase, paint and print-client paths against the active background, then changes
theme while creation is pending. It detects the stock STATIC #F0F0F0 fill that the
old erase-only/controller-property tests missed. Use --themes for controller/live
palette and wrapper/page-isolation checks; --preview-loading covers hosted previews.
The suite also reflects over production native-host types: introducing another
host requires a deliberate review and equivalent coverage for any new browser
implementation. New features should compose BrowserView and inherit this mechanism.
Evidence: artifacts/check/webview-first-paint-20261206/.

Every NativeUi invocation enters its own anonymous Windows Job Object before
Avalonia or WebView startup. Kill-on-close is enabled; breakaway and handle
inheritance are not. The handle intentionally stays open until process termination:
closing it earlier would also kill the harness itself. Windows closes it on normal
exit or forced termination, releasing remaining child WebViews even if managed
teardown did not run. Fixture-local controller/window disposal and owned drains
remain the normal cleanup path; this is the exit safety net.

Main catches fixture exceptions centrally, prints the real failure and returns a
nonzero exit code instead of leaving an unhandled-exception dialog holding browser
processes open. If job containment cannot be established, the run fails before
creating WebViews. No global process-name/profile scan or Studio-process cleanup
is performed. Other running harnesses and Studio are outside this run's job.
This is Windows-only test infrastructure, not production process management.

`NativeUi.exe --webview-cleanup` starts three private child fixtures: normal return,
intentional exception and forced self-termination. Each starts a real WebView,
records its environment process IDs and verifies their membership in its own
nested job. The parent checks that all observed processes exit and that expected
success/failure exit codes are preserved. It deliberately bypasses controller
teardown in the children to prove the safety net. The parent remains alive when
each child job closes. Run native fixtures sequentially and retain private profiles
inside isolated test output.

Windows semantics: [Job Objects](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects).
Evidence: artifacts/check/webview-test-cleanup-20261205/.


## Use a game creation

`NativeUi.exe --copy-game` drives the actual MainWindow New game overlay in a
private workspace. It verifies disabled open-game cards and their explanation,
closed-source selection/name suggestion, checked progress availability, no-progress
hiding, preservation of a manually entered name, reopening/closing a selected base,
creation busy state, independent-tab activation, unchecked progress and unchanged
source bytes/modified dates. It retains `use-a-game.png`. Run through the rebuilt
process-contained harness; the normal UI fixture uses no production profiles.
The `--new-game-view` fixture accepts an optional published HTML path after
the flag. It exercises inspection, confirmation, creation in an isolated
workspace, first-prompt state and normal chooser dismissal. It bypasses
the OS file picker and defaults to the supplied template.

The existing `--new-game-view` callback fixture still covers six-size
layout, Start fresh and error/retry; it intentionally supplies no clone callback.
Focused Engine checks: ProjectEngine.Tests --copy-game.

The 6 December two-step New game revision is covered by `--new-game-view` and
`--copy-game`: four cards first, compact naming next, name focus/selection,
Back preserving the draft/search/progress choice, no early creation, small naming
bounds, source eligibility changes and busy/error/retry behaviour. Evidence:
artifacts/check/new-game-two-steps-20261206/.

The 6 December fixed-heading regression in `--new-game-view` fills both middle
lists to overflow and checks that headings, descriptions, filters and the
original-game note stay fixed and visible while only the lists scroll. First
game/resource entries align. Six responsive sizes retain the page bounds and
pinned creation controls. Evidence: artifacts/check/new-game-fixed-headings-20261206/.
Evidence: artifacts/check/use-a-game-20261205/.


## Create game workflow — 6 December 2026

`--creation-composer` renders the real row/side/compact component at four sizes,
checks input text/focus/selection retention and View/mode changes. No WebView.
`--creation-workflow` uses private project/provider/resource fixtures to drive
actual resource preview acceptance, naming, publication, a blank port task, real
Chromium attachment drops, Apply/Undo/Redo and other-game isolation. Cleanup cancels
only owned requests and uses the process-contained harness even on failure.
Run native fixtures sequentially. `--new-game-view` and `--copy-game` remain focused
regression checks for the chooser and independent closed-game copying.
Evidence: artifacts/check/create-game-workflow-20261206/.


## Back actions and theme treatment

Run --back-colours and --cancel-colours across the seven themes. Safe exits use
neutral styling. Back returns to a previous step and Cancel abandons edits.
Check --panel-headings and --delete-game for rendered title alignment, then
--checkpoint-delete and --main-resources for nested confirmations.

## Icon and visible caption alignment — 6 December 2026

`--icon-alignment` uses no WebViews. Reflection discovers all 49 current shared
constant glyphs; transparent raster bounds are checked at five sizes and four
raster scales. Complete compound icons are included. Actual X/cog/Create game,
lock and HTML icon/caption combinations have separate pixel comparisons at the
native UI sizes, with a half-pixel centre tolerance for pixel parity. Captures:
icon-catalogue.png, caption-gallery.png and label-*.png. Add new real caption/size
pairings alongside new UI. Offscreen raster scaling is not physical DPI testing.

`--creation-composer` verifies the common rendered baseline as well as narrow
ellipsis, preserved input and the actual Create game tab/upload glyphs.
`--delete-game` verifies the live themed heading/actions and safe dialog flow in
a private workspace. Its failure path explicitly closes owned dialogs before
requesting the main-window drain. The process job still contains owned WebViews.
Evidence: artifacts/check/icon-alignment-20261206/.

The follow-up New/Create game audit also renders and checks both glyphs at
14/16/17/20/24/32/48 DIPs on both axes; new-game-icons.png retains the size sheet.
The 17-DIP upload and 20-DIP Create game tab use the same tested glyph.


## Composed alignment and maintained viewer — 6 December 2026

The initial standalone audit missed the native top band and Stop control. The current construction contract is in App README, including the
25-unit shared canvas, caption/heading roles and content-preserving template.

--panel-headings checks the real landing logo, agent editor with changing names,
Agents title, game settings and user saves title styles, and selected, busy and
idle game tabs. Keep the icon and capital within half a pixel and compare tab
baselines separately. Include names with and without descenders. Inspect the
display-headings, overlay-headings and game-headings images at native size.

--alignment-checks includes --icon-alignment, --panel-headings, --dropdown-headings
and --composed-alignment. The latter
uses the real MainWindow toolbar with its inherited font/template, then all shared
glyphs inside default/regular/compact buttons and display headings. It detects
caption bypasses and empty coverage. It also checks that literal strings retain
shared rendering and existing control content is not replaced with type names.

--alignment-viewer is persistent and uses that same gallery builder; launch it
through ../../.Tools/view-alignment.cmd. It has nine pages, themes, simulated
Normal/Hover/Pressed/Disabled states and a Run pixel checks child process/results
page. Everything is a private fixture; real toolbar commands are read-only.
--alignment-viewer-smoke checks the pages, actual prompt/agent rows, selectors,
check action and cleanup. Native checks remain serial and process-contained.

The existing --webview-cleanup suite checks owned browser PIDs after normal,
failing and terminated fixture processes exit. The Windows Job Object contains
test descendants; no broad process kill is used.
--main-resources-cleanup-failure throws deliberately while the real close warning
is open, then verifies the owned modal/main window close and project cleanup drains.
Temporary-folder retries must not pump the UI dispatcher after window shutdown;
they wait briefly for file locks and leave any still-locked profile for process exit.
Evidence: artifacts/check/composed-alignment-20261206/.

Agent-settings polish (6 December): --agent-order covers hidden tag UI, omission
and removal of legacy tag XML, preservation of unrelated XML and multiline draft
editing. --rating-geometry checks balanced outer card padding while preserving
equal physical cell widths. --agent-tooltips captures both three-line guidance
cards, ellipses and the gray Notes treatment. --activity-board
cover Cancel all availability and routing; --activity-routing checks exact selected
game cancellation against another game's listener using private fixture settings.
--native-history checks compact Undo/Redo heights alongside Cancel all, with
Checkpoints retaining its regular geometry. Evidence: artifacts/check/agent-settings-polish-20261206/.

## Runtime authoring policy — 6 December 2026

The harness explicitly configures authoring policy before constructing App owners;
--installed-bootstrap instead selects the installed default. Both modes use the
same App assembly, with no experimental-constant rewrite. --startup-policy runs
without native UI and covers default/explicit argument parsing, malformed/duplicate
arguments, startup-only policy, live authored bytes, authoring-root protection and
unsafe content paths. --installed-bootstrap covers native first-launch Data export
and owned shutdown. --root-switch covers metadata/profile pinning and rejected
folder-switch preservation. Use a freshly built contained harness as usual.

## Demo export and shape fixtures — 6 December 2026

--demo-fixtures validates all current authoring games through ContainerCodec and
ModuleValidator, builds Square/Circle/Triangle from the actual template using the
canonical writer, loads each in a real standalone WebView, and captures snap.png.
Its output stays under the fixture executable's shape-demos directory; it does not
install or overwrite developer demos automatically. The fixture closes its browser
before cleanup and remains protected by the process-containment harness. The
separate Node demo-export tests cover dynamic discovery, exact payload bytes,
private-state/placeholder exclusion, invalid/missing inputs and linked paths.

## Empty workspace presentation — 6 December 2026

--empty-workspace uses a private actual MainWindow with two offline agent entries.
It observes initial and remembered-game startup layout, absence of prompt/panels,
the whole workspace surface hidden with the top bar retained, zero placeholder
projects or agent pages, no agent artwork retries/wake timer, empty-state docking refusal,
normal opening, game/agent fullscreen control refresh, docked last-game closure,
actual native New-dialog cancellation and Open-dialog selection without a project owner,
horizontal reopening and normal shutdown drains. It creates two agent pages and
verifies all game/agent controllers are released after the last game closes.
It writes native-control render
captures for visual inspection; those captures do not include native WebView
pixels. Existing --composer-layout and --per-game-browsers
remain separate regression checks. No user games or profiles are used.


## Landing and shared creation — 7 December 2026

--landing exercises all four project/global-HTML-resource compositions, wide and
narrow renders, source selector, real mandatory in-window root, compact naming,
demo copy/open, baseline bytes, private-file exclusion, collision names, last-tab
return and nested Back. It also checks clean installed demo delivery, same-package
deleted-demo preservation and changed-package delivery. All writes are contained
under the fixture executable. --empty-workspace retains no-placeholder/controller
cleanup and remembered-session coverage with landing-aware toolbar expectations.
Retain --new-game-view, --copy-game, --creation-workflow, --root-switch and
--icon-alignment when changing these shared components. Evidence:
artifacts/check/landing-20261207/ in the checkout.


## Collapsed card details — 7 December 2026

--activity-details covers horizontal/vertical collapsed fault body pointer hits,
shared hover/pressed rendering, fault-specific overlay opening without expansion,
the four-field summary, subtitle removal and the cached logo pill. It retains
wide/narrow layouts, full text, Copy fault, scrolling, dismissal and disposal.
--history-save-cards opens the unchanged History details from horizontal/vertical
collapsed save bodies, checks lower-area pointer hits, action separation, pin and
expansion preservation, then runs Redo range/reflow coverage. --activity-board
retains existing posting/collapse/lifecycle regressions. Evidence:
artifacts/check/activity-card-details-20261207/ in the checkout.


# Response-reader code-body regressions

From the repository root, run the shared-script browser fixtures:

```text
node --experimental-websocket source/GameStudio.App/.Test/collapsed-code-browser.mjs
```

The flag enables the global WebSocket on Node 20 (tested with 20.18.0); runtimes
providing it by default do not need that flag. The fixture uses a private headless
Chrome profile and evaluates the actual DiffResponseReader script. Provider/game
HTML is not executed. The optional `--decorated-response <json-file>` accepts
`uid`, `response` and expected `patch` strings, inserting the response as inert
text into a decorated viewer for byte-preservation checks.

Run `NativeUi.exe --linked-diffs` against the current isolated build for the real
WebView2 path. It checks nested code beneath language/copy controls, an untouched
copy handler/label, plain and collapsed viewers, framed responses, download
transports and existing lifecycle/privacy guards. The code-body correction is
provider-independent; strict routing, whitespace and separate-artifact boundaries
remain part of acceptance.


The held-publication layout-save fixture captures its pending recovery copy while
publication is paused, tests native Stop waiting, then releases publication before
replaying recovery/Undo/Redo in the captured copy. It compares both final images
exactly. Running the entire recovery exercise inside the artificial 30-second
pause could expire the gate under slow disk/test load and invalidate the Stop
assertion. The pause and operation timeouts remain unchanged; no assertion is
removed. Engine diagnostics' small-batch regression belongs to the service fixture
`--save-follow-up`, while the real 2D/3D Save-button cases cover its actual bridge.


# Checkpoint deletion

--checkpoint-delete exercises real CheckpointsView card actions and the shared
CheckpointDeleteView confirmation stages against isolated copies. It verifies
Back/Escape defaults, exact checkpoint identity in wording, permanent-offer and
irreversible-choice stages, rendered button alignment, preview-start cancellation,
actual system recycling of fixture folders, next/empty selection and byte-exact
preservation of the live game/base without replacing its engine session. It runs
without initialising the live game WebView; its separate read-only preview starts
only for the cancellation test.
The Engine --checkpoints suite owns content/path/link guards, failure/partial
outcomes, mutation admission, folder numbering, copy/restore and exact Undo/Redo.
No providers, live games or user workspace are attached.


`--prompt-upload-caps` renders and exercises the actual tab-end posting controls
across seven themes and 960/560/360-DIP widths. It checks neutral upload ink, matching one-DIP heading/cap borders and divider
in normal/hover/pressed/disabled states, separate label/action routing, inactive refusal, right-rounded geometry,
busy ownership and control reparenting without changing drafts or screenshot choice.
`--busy-upload`, `--prompt-tabs`, `--prompt-themes`, `--compact-left`,
`--creation-composer` and `--source-reference` retain their complementary coverage.
The full `--alignment-checks` actual-view inventory includes the new split headings
and attachment row, plus prompt dropdowns in normal/hover/pressed/disabled states.
All fixtures use isolated controls/data; no real provider posting is performed.


`--agent-settings-overlay` exercises the real provider/settings composition in a
private two-pane window: full-owner modal bounds, one retained settings header,
resize gutters, visible fixed footer, busy Escape refusal, idle draft discard,
Save & close persistence and provider-shutdown disposal. It renders wide/narrow
screenshots. `--agent-order`, `--agent-tooltips`, `--composer-layout` and
`--agent-save-activities` cover retained editor behaviour and nested confirmation
ownership. All catalog writes and providers are private fixtures.


`--low-profile-scrollbars` checks actual prompt TextBox, two-axis read-only code
TextBox, ListBox, standalone ScrollViewer and opened ComboBox template scrollbars.
It covers seven themes, narrow/wide widths, normal/hover/pressed six-DIP geometry,
rounded shared thumbs, caret reveal, native track paging, thumb dragging, wheel
input and removal of prompt overflow. It emits low-profile theme PNGs. Existing
`--scroll-cursors`, `--agent-settings-scroll`, `--compact-left` and `--snapshots`
cover popups, retained custom rails and real native views. `--scroll-spacing`
runs the existing content/scrollbar separation and Recent/Saved menu-sizing checks
without the broader project/provider startup fixture. Full alignment also runs.


`--agent-add-row` checks Add agent at the far right of the Show disabled/drag
feedback row. It compares actual StudioCaptionView.RenderedBaseline positions
for all three labels in the shared row, and checkbox/Add baselines after narrow
reflow. Wide/narrow/resized-back cases and several feedback texts are rendered;
full live feedback stays available on hover. It also guards shared rounded button
styling against premature detached measurement. Existing `--agent-order`,
`--agent-settings-scroll` and `--alignment-checks` retain complementary coverage.


# Multipart Integration slider

--multipart-ui exercises the actual AgentManagerView with private fixtures: Full
file default, finite size/format counts from Engine, per-agent choices, labelled
notches, no-game state and latest-result handling. It renders
agent-settings-multipart.png and agent-settings-multipart-narrow.png. Use an
isolated --artifacts-path build and the normal containment contract above.
Multipart is disabled in Studio. These checks cover retained functionality only.


`--prompt-replacement` also exercises real multipart Chromium uploads with sixteen
and thirty-two staged project parts plus instruction.txt (17/33 documents). It
checks exact filename/order delivery through both native posting entry points,
screenshot-last sequencing, no automatic Send, rejection above the derived native
request bound and the existing screenshot-metadata guard. The resource parser's
separate sixteen-file cap is covered by Core ResourceChecks; Engine `--multipart`
checks canonical formatting/reconstruction. Evidence:
artifacts/check/multipart-upload-file-limit-20261213/.


## Direct Resource mode capture — 14 December 2026

--resource-mode uses a private browser origin and private resource library. It
checks actual WebView2 download staging, mode-off/patch/reserved ownership,
selected-text context menu placement, plain-text capture, editor Reset and edited
save destination. It renders resource-text-editor.png and resource-mode-toolbar.png.
Check size bounds and cleanup independently of layout.


## Two-column Resource picker — 14 December 2026

--resource-picker runs the existing picker verification against a private resource
fixture without starting browser/media previews. It covers per-scope row bounds,
late-entry search, scope grouping, stronger headings/divider, compact eye routing
and vertical centring, owner-width limits, empty libraries and filter-empty states.
It renders resource-picker-columns.png, resource-picker-columns-narrow.png,
resource-picker-filter-empty.png and resource-picker-empty.png beside the harness.


## Resource tab — 14 December 2026

Run `NativeUi.dll --resource-tab` from a freshly built isolated harness. It uses
private plain-text resource fixtures and real native pages to check singular tab
selection, scope identity (including a game named Global), ordering, card-open
identity, mutation refresh, docking, independent scroll, error/stale-read handling,
close drains and scan-limit reporting. It writes horizontal, vertical, narrow,
empty and theme renders. No provider login, live resource mutation or preview
browser is needed. `--resource-picker`, `--panel-toggle`, `--icon-alignment` and
`--alignment-checks` supply related regressions; each run has its own result.


## Inset prompt controls — 14 December 2026

`--inset-prompt-controls` checks the actual shared composer in Project/Prompt only,
exact three-part Post prompt label, left checkboxes and right-aligned captions, screenshot relocation,
draft/caret retention, handoff locks, route dispatch, busy upload spinner, seven
themes, narrow/wide renders and painted-ink alignment. The old `--prompt-tabs`,
`--prompt-tab-style`, `--prompt-upload-caps`, `--prompt-themes` and `--busy-upload`
entry points now run this current contract: the retired three-tab/cap geometry is
not an alternative UI to preserve. `--composer-spacing`, `--creation-composer` and
`--creation-workflow` retain distinct shared-splitter, responsive starting-point,
and actual provider-staging/Apply/Undo checks. Resource capture remains covered by
`--resource-mode`; the old marked Resource-request launch UI is retired.

## Markdown resources

Run `--markdown` to verify preview, source editing, undo, saving, reopening, extension handling and unchanged plain text behaviour. The fixture writes markdown.png alongside NativeUi. Run `--resource-mode` for capture and conflicting edits.
