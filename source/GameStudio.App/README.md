# Game Studio App

See the [repository overview](../../README.md) for prerequisites and startup.
Use the [native UI guide](.Test/NativeUi/README.md) for focused tests.
Dated sections describe specific changes. The latest feature sections supersede
earlier experiments.

## Source organisation

Start with [Program](Program.cs), [StudioRuntime](StudioRuntime.cs) and
[MainWindowView](MainWindowView.cs) for startup, composition and the main window.
Find screens by feature in [View](View/). A screen's UI subfolder holds its
own controls. [UI](UI/) contains reusable presentation code.

[BrowserView](View/Browser/BrowserView.cs) owns WebView2, page permissions,
script dispatch and controller cleanup. [ProviderResponseReader](Browser/ProviderResponseReader.cs)
coordinates agent replies through [IProviderResponsePage](Contract/Browser/IProviderResponsePage.cs).
Each [watch](Browser/ProviderResponseWatch.cs) keeps one request's evidence
and downloads separate. Navigation cancels work for the old document and
retains the listener. Closing the browser ends every watch.

For example, the [recovery screen](View/Recovery/GameRecoveryView.cs) presents
choices supplied by the [coordinator](Game/Recovery/GameRecoveryCoordinator.cs).
The [Explorer window](View/StudioExplorer/StudioExplorerView.cs) uses the
[Explorer catalogue](Project/Explorer/ExplorerCatalog.cs). The web interface
lives in [GameStudio.StudioExplorer](../GameStudio.StudioExplorer/README.md).
Find application state in [Model](Model/), interfaces in [Contract](Contract/),
payloads in [Dto](Dto/), proxies in [Proxy](Proxy/) and enums in [Enums](Enums/).
For example, [ratings](Model/Agent/AgentRatingsModel.cs) and the
[agent catalogue payload](Dto/Agent/AgentCatalogDto.cs) have separate roles.
[Agent](Agent/) owns the catalogue store and format helpers.
Private payloads such as [preview byte ranges](Resource/Preview/Dto/PreviewByteRangeDto.cs)
stay under the subsystem that uses them. Service tests live in [.Test/Check](.Test/Check/)
and native UI checks in [.Test/NativeUi/Check](.Test/NativeUi/Check/).

Moving source preserves
the existing C# namespace. Update linked test inputs and run the
[native discovery check](.Test/NativeUi/README.md#roslyn-references) after moves.

## Landing and shared game journeys

With no tabs open after restoration, MainWindowView hosts LandingPageView below
the accessible Workspace/theme/fullscreen toolbar. It cannot be dismissed and
creates no placeholder browser. New/Open toolbar actions are disabled on landing.
OpenGameListView shares search/list/error presentation with Open game;
NewGameCreationView and GameWorkspaceDialogs share choices, naming, inspection,
import and creation between landing and New. Keep changes shared and flag major
effects on other consumers before implementation.
DemoProjectStore uses the ordinary ProjectProvisioner. Content delivers clean
demos; AppSettings retains DemoVersion in settings.xml. No in-app demo deletion
is offered. Test with the contained --landing fixture.

## Adding a WebView

Compose BrowserView for every new browser surface; never create a raw WebView2
control/controller in a feature. The sealed shared host owns first native paint,
creation-time theme colour, live updates and cleanup. Follow the
[native WebView tests](.Test/NativeUi/README.md).
The first-paint regression guards new native-host types as well as testing pixels.
Run --webview-first-paint, --themes, --webview-cleanup and the new feature's loading
check. Review initial display, theme changes and close/failure cleanup; do not
recolour authored content or add a feature-local background workaround.

## Card bodies and Activity details

CardDetailsButtonFactory owns the shared body-only hover/pressed styling. Collapsed
fault, Data/save and Redo bodies open inspection independently of expand/pin/remove.
ActivityDetailsView supplies a horizontal Game/Status/Started/Elapsed caption and
shared agent logo pill through ReadOnlyDetailsView's existing extension points.
History details retain their existing metadata layout.

## Agent attribution in game-update history

Undone History changes appear as dim, expandable cards before applied history,
collapsed initially. Their horizontal rails show the Redo vector and the required
step number; Data retains its text caption. CollapsedCardStatusView shares icon
placement/spacing with fault rails, without turning standalone History cards into
fault subcards. Expanded Redos retain the agent/change icon and add a Redo vector.
Redo requires explicit pinning and displays Redo (N) for the contiguous selected
range. Pinning later changes includes all prerequisites; unpinning an earlier one
removes its dependants. Undo and Redo selections are mutually exclusive and remain
transient. Admission, confirmation, preflight and one-reload batch commits remain
unchanged.

Game-update history now records the originating activity's agent snapshot with
new journals. Details use an outlined agent logo/name pill, and cards show cached
agent artwork when available. Older unattributed entries keep their change-type
icon; the current selection is never used to guess a historical author.

## Saving agent settings during activities

Agent settings ask before canceling an affected agent's activities when disabling,
changing its URL or removing it. No keeps the draft and work; Yes drains only that
agent across open games. Acquired resources and unrelated work are preserved. See [the native regression fixture](.Test/NativeUi/README.md).

## Portable folders and supplied content

Installed mode reads the session beside the executable. It contains a fully
qualified existing Game Studio folder; invalid/missing values fall back beside
the executable. Settings/catalog/profiles are constructed only after resolution.
An installed root contains Data and Workspace. Folder switching drains the old
owners and opens the destination's own Workspace; it never transfers state.

Workspace owns settings.xml, agents.xml, browser-data, projects, resources,
lowercase logs and temp (handoff/resource-staging/previews). GameStudioFolder is
removed from settings. Theme, availability, game tabs and per-game agent metadata
remain durable. The initial migration preserves full profiles and sign-ins rather
than copying selected cookies. Original copies remain until live acceptance.

The --authoring startup argument reads developer Data freshly and never restores
it from embedded bytes. No argument installs/verifies Data through the portable
Content library. Policy is fixed once before startup content IO, logging and UI.
Builds leave the session file alone. An optional local Authoring profile can
pass --authoring followed by the absolute private root and live Data directory.
Studio uses Workspace under that root without redirecting Installed sessions.
The single --authoring argument uses the portable session. A private content
checkout supplies its live Data path through the local authoring-data file.
Self-contained test folders keep Data beside Workspace.
See [Content ownership and commands](../GameStudio.Content/README.md).

Three optional local Visual Studio test profiles bypass the session selector. They run installed
content in disposable directories beside the executable with workspace switching
disabled. **New user** resets `StudioTests/NewUser/Content` on every launch.
**Workspace changes** resets `StudioTests/Recovery/Content` and seeds the recovery
cases. **Workspace changes (resume)** uses that same workspace, seeding it only
if absent. Each build output has its own pair. Close the previous instance
before resetting or resuming. Do not store personal work in these directories.

## Game screenshot capture

Game screenshot capture is clipped to the game iframe, excluding the index.html
toolbar. Requests, Snap history and new checkpoint images share that crop. Native
bitmap dimensions determine scaling; hidden or changing bounds fail closed.


## Top toolbar

By default the native progress bar stays below the toolbar until Studio has
prepared all returning game sessions and the selected agent controller.
The selected game page and
agent website can still be loading. If no games open, the landing page
takes over. Empty sessions skip browser creation. Agent artwork and the
wake timer stop when returning to empty. Closing a game closes its pages.
Closing the last real game undocks to horizontal; opening a game restores normal
controls. The entire outer game-area container and its splitter are hidden while
empty or awaiting the first game, so no game placeholder or tab/frame outline is rendered.
Fullscreen chrome remains hidden through control refreshes.

Global warning/error notices slide/fade over this toolbar in 180 ms, rather than
occupying a separate application row. A clipped Canvas keeps them out of layout
measurement, so showing/dismissing a notice cannot resize the game or agent views.
The existing close button and seven-second expiry remain. Long text is ellipsized
with the complete message available on hover. Animation stops on clear/detach.

Workspace and its ellipsised path occupy the left, followed by the
persistent colour theme selector, 130 DIPs wide
to match the neighbouring game-action buttons. Delete game, New game and Open game
are anchored at the far right. Delete game has a red X and uses the confirmed, guarded
Recycle Bin/Trash flow; New/Open retain their existing busy guards.
Verified at 1000- and 1500-DIP widths using the existing native toolbar preview;
renders/build/style evidence is under artifacts/check/workspace-toolbar/.
GameTabsView owns the action instances while MainWindow hosts them in this toolbar;
the game tab control itself contains only headings. The old app-wide mute,
fullscreen and Reload studio buttons are removed. Per-game controls remain in the
trusted wrapper; games retain the existing initially-muted startup behaviour.

Game and Snap attachment buttons are 32 DIPs high, matching Open/New game,
and vertically centred in the upload row, including when their group wraps.
Below 510 DIPs the row hides the decorative upload glyph and uses narrower
horizontal padding so the Snap and Resource chevrons fit in compact panes.
Change request is 68 DIPs tall, Prompt only is 46 and Save and Clear are each 30.

Custom dialog and settings headings show an existing related SVG immediately to
the left of the title, vertically centred with a 12-DIP gap. New/Open game reuse
their toolbar artwork; Game settings and Agents reuse the settings cog. Resource
previews/activity use asset tiles, resource Rename/Delete and agent removal use
their action artwork, and history details use the change-kind icon. Shared detail
overlays receive TitleIcon before presentation. Titles without related artwork
remain text; do not invent an unrelated icon or change a window's OS title text.

## Development switches

[DevelopmentSwitches.cs](Development/DevelopmentSwitches.cs) is the single compile-time control
point for experimental/debug features. Change its constants, rebuild and restart.
There are no settings.xml, environment or runtime UI overrides, and feature owners
must not retain duplicate enable flags. Current switches include
DisableWebViewsForTesting, RequireUsablePromptCandidates, OverlayRightPanels,
SourceUploadVisible, ManualActivityVisible and RestoreGameTabsInBackground.
RestoreGameTabsInBackground defaults to false. Set it to true and rebuild
to try opening the selected game first while the other sessions prepare.
Inactive browser pages remain lazy in either mode. Startup content policy is selected
separately by --authoring. Diff format is a saved per-agent preference, independent of these
experimental switches: Default (Aider), V4A, Aider or opt-in Aider Explicit. AgentDiffFormats owns resolution;
the default preserves the previously enabled Aider selection. New requests capture
the resolved format and read its instruction fragment freshly. Both incoming readers
remain enabled; Core's portable fallback does not choose native instructions.
The pointer-candidate
experiment defaults on; normal browser loading remains on.

When enabled, the prompt experiment checks candidate editors for an exposed point
before counting automatic choices. Candidates are probed without focusing or scrolling
them. A hidden title input that cannot receive a pointer hit is excluded; two usable
editors still require the user to choose. Deliberate focus takes precedence. Turning
the constant off restores the prior candidate-selection behaviour, while retaining
the existing final drop-point check and attachment safety guards. Diagnostics record
the switch state, candidate totals and exclusion reasons. This is shared targeting,
not a provider-specific selector or proof of upload acceptance.

## Performance isolation test switch

DevelopmentSwitches.DisableWebViewsForTesting is currently **false**: normal browser
loading is restored. Set it to true for a browser-free performance test. When
enabled, the switch prevents every provider and Studio/game WebView2 environment/
controller from being created. Browser placeholders remain blank; native settings, ratings,
prompt editors and layout remain available. Initialization waiting completes
immediately rather than leaving startup stuck. No browser profiles are created
by disabled controls. Existing browser-backed actions cannot work in this mode.
Set the constant to false, rebuild and restart to restore normal browsers.
This is temporary performance investigation, not a persisted setting. The
.Test/NoWebViews fixture is specifically for a build with the switch set to true.

## Ownership and startup

The native application owns the desktop layout, provider browsers, posting, diff
listeners, clipboard fallback, activity presentation and trusted filesystem services.
ProjectEngine owns canonical patch validation/rebuilding, game persistence and
History journals. Native Avalonia owns History presentation. The trusted HTML
wrapper owns game presentation and scoped storage transport. Games receive only
their documented mode/storage/lifecycle APIs.
There is no Activity UI or activity bridge in index.html.
The wrapper is served by WebView2 interception at a private HTTPS origin, with only
the exact index.html GET/HEAD route admitted. StudioServer and its loopback listener
are removed.
Resource previews also use bundle-only WebView2 interception at a private HTTPS
origin; the application has no local HTTP server or ASP.NET runtime requirement.

Game fullscreen expands that host WebView but displays only its sandboxed game
iframe, with the temporary Escape hint and required commit cover.
Native History card bodies open details; pin buttons select ranges. The old HTML
History/Logs side panel is retired. Per-game activity locks and native ownership
are implemented. See [History and checkpoints](../../README.md#xmlvcdiff-history).

Studio Change requests resolve the saved per-agent preference through AgentDiffFormats;
Default remains Aider. Core PatchFormat.Default is only the portable fallback.
ProjectTransfer composes Data/Agent/Prompt/project-prompt.txt with only the selected
Data/Agent/Patch/ syntax fragment. The outgoing attachment remains instruction-prompt.txt. Both files are read freshly when posting; the
generated attachment contains no inactive-format instructions. Both inbound
readers remain available for existing responses. See the edit workflow for ownership.

GameStudio.Core targets .NET Standard 2.0 and owns exact response-wrapper extraction
and transport normalization. Canonical V4A and SEARCH/REPLACE matching, game rebuilding and atomic history
run in GameStudio.Engine. The trusted shell presents the game and transports its messages. See [Core scope](../GameStudio.Core/README.md)
and the [request workflow](../../README.md#current-project-workflow).

Use the installed .NET 10 SDK and WebView2 Runtime. Run this project's start.bat (Release), or build the root
GameStudio.sln in Debug/Release. Workspace owns native metadata, browser-data/ and
temp/handoff/. Only the extensionless session selector lives beside the executable.
Start muted, with equal browser/right-workspace widths. Inactive games hide, mute
and suspend best-effort; bounded validation/storage scopes wake only their retained
shell. Ordinary game switching neither reloads nor reparents retained browser pages.

Each game owns its fixed files/session, one shared prompt editor, prompt library, source
inventory, activity model and application gate. AI pages belong to their game session; login profiles remain shared. Opening,
closing and renaming games use guarded native operations; committing journals and
prompt writes drain before disposal.

## Prompt and posting

The project action uses the New game icon and reads **Create game** for blank creation or **Port game** for a bound starting point. Existing games use the joystick and **Request changes**.

The 211-DIP column starts level with the menus and stacks the project action,
Ask agent, Save prompt and Clear prompt. Space separates the two pairs. Recent prompts,
Saved prompts and Phrase book sit above the editor. Game, Snap, Resource
and Auto detect sit below the attachment strip. At compact widths all three
menu labels collapse together. Keep the icons centred, retain the upward
chevrons while they fit and preserve tooltips and accessible names.
Game stages current source for reference. Prompt only supports files without
text. Change request generates fresh instructions and project files
once and names any additional references. The old capture preference has no
effect on either action.

Routine game storage requests leave Change request visually steady. A click during
storage waits for that operation to complete and checks that the game and agent
are still current before preparing the upload. An active handoff locks both
actions while leaving the draft editable.
The user reviews the prepared input and presses Send in the provider.
Insert text before the first inline image and recheck the target for the
remaining attachments. Keep the failure and unchanged-draft clearing
rules in the [request workflow](../../README.md#current-project-workflow).

New-game instruction selection remains independent of this button caption.
The creation workflow handles the
empty-template and bound-prototype routes, actual HTML/ZIP attachments, protected
starting points and reversible creation context. Prompt only bypasses creation
material while keeping the starting point available for Change request.

The Resource request entry point is retired. Existing Resource activity/cleanup
and historical prompt metadata remain readable; direct download/selection capture,
saved-resource management and the Resource tab follow the resource workflow below.
Plan requests were already retired. Retained enum values are not visible modes.
Source and manual Activity keep their DevelopmentSwitches visibility and existing
attachment/listener paths. The attachment toolbar's controls wrap normally;
its measured height still feeds the shared lower-pane size limits.

Change request fills the rail. Prompt only centres beneath it at its natural
content width with 16 DIPs of padding on each side. Both posting buttons use
square top corners and 8-DIP bottom corners during creation and editing.
Change request uses a green vertical gradient and Prompt only uses blue across
all themes. A centred spotlight fades from the top edge into the face, with a
soft shadow along the bottom. Hover brightens each fill and pressing darkens it. Disabled actions
use the current theme's muted colours.

The actions preserve existing admission rules: a running change request can disable
the Project route without disabling a legal Prompt-only message. When the selected
route is disabled because its agent is busy, only its trailing upload slot becomes
the shared disabled-colour spinner. The action icon and caption remain
in place. Confirmation feedback, detachment and hidden-page timer cleanup retain
their existing owners.

Attachment targeting still requires the same exposed editor and supported native
transport; it does not infer provider acceptance from successful DOM detection.
The generic sole-multiline-editor policy and exact code-body discovery are covered
by [provider-page regressions](.Test/fixture/provider-pages/README.md).
The toolbar stages attachments without touching the agent page.

Recent prompts, Saved prompts and Phrase book open upwards above the input.
Save and Clear are on the right. Recent and Saved show two lines of text,
the original handoff time when known and the attachment strip when present.
Recall replaces both text and attachments immediately, preserving line breaks.
Recent keeps the newest 20 distinct entries. Saved entries remain until removed.
Each menu manages its own membership.

The atomic per-game `studio/prompts.xml` remains version 1. Prompt elements
can carry an ISO 8601 UTC `sentAtUtc`, a request type and Attachment children.
Unknown types default to Prompt only. Historical Resource and Plan entries
keep their type icons. Saving a draft records Prompt only unless it contains
a recalled Change request. Saving from Recent keeps the recorded route.

Studio records the time of successful handoff to the agent input.
Only the user presses Send. Saving
from Recent copies that entry's original timestamp. Reposting updates its Recent
date without changing an already Saved copy. Legacy entries or unsent saved drafts
show Date unknown; no migration or guessed timestamp is required. Literal prompt
text remains unchanged, and older text-only readers ignore the optional attributes.
Atomic write failures retain in-memory entries. Writes are awaited during close/rename.

Closing the application checks activities across every open game, including inactive
games and rejected patches that are still listening. If any are active, a Yes/No
confirmation appears. No (also dialog X/Escape) keeps the app and listeners alive;
Yes follows normal shutdown, cancelling listeners and draining committing history
writes. Repeated close attempts do not open duplicate dialogs.

The close warnings separate activity counts, discarded work and retained updates/
finishing saves into short paragraphs. Project close, agent changes/removal,
resource/game deletion and checkpoint restoration use the same concise wording
approach. Keep destructive scope, checkpoint counts/names and irreversible warnings
explicit. Agent removal does not expose its XML filename; checkpoint restoration
omits internal baseline mechanics. Existing defaults, cancellation, save drains
and error details are unchanged. Verification: artifacts/check/dialog-readability-20261205/.


Source reads current prepared exports, never an activity snapshot. The menu offers
size/alphabetical ordering, filtering and independent upload/View actions. The shared
reference is already included automatically in Project uploads; there is no separate
reference-upload button. View opens a raw-source text copy from OS temp. Hash-checked prepared
exports regenerate when stale before upload; no stale/tampered fallback is allowed.

## Agents and activity

Change request and Prompt only keep their leading icons when disabled. A busy
spinner replaces the trailing upload icon during a handoff or when an agent is
occupied. The caption and spinner use the same light, theme-aware foreground.
The alignment wrapper stays opaque so the upload icon and spinner dim just once.
These colours are local to the two prompt actions. Confirmation ticks cannot
mask an active busy icon. Mode changes, hiding and detachment stop unused animation timers.

Agent settings includes Show disabled agents, anchored left of its reorder hint.
Its button list uses the same ThinScrollView vertical six-DIP rail as the main
agent strip, with up to four complete measured rows before scrolling. Smaller
lists use only their actual height. The filter and hint stay outside that viewport.
Selecting an off-screen agent reveals it; scrolling alone does not change selection.
Reorder graphics share the scrolled content coordinates, and scrolling during a
captured drag refreshes the ghost and destination without another pointer move.
The hint stays centred across the entire row through balanced side columns,
including during drag feedback. When side-by-side content cannot fit, the hint
uses its own full-width centred row and the checkbox remains anchored left.
It starts unchecked each process; reopening settings retains the in-process value.
It never enters agents.xml or settings.xml, and Save/Cancel do not persist or reset
this view preference. Hidden entries remain in the catalog; filtered dragging maps
visible targets back to full catalog indices. Disabling/enabling updates visibility
immediately without replacing the current editor or losing its draft. The initial
editor chooses the first visible agent; an all-disabled catalog stays unselected
until disabled entries are revealed and explicitly selected.

Use StudioCheckBoxUI for new themed native checkboxes. It retains CheckBox keyboard,
pointer and accessibility behavior, uses shared live theme brushes for its rounded
16-DIP indicator and hover/pressed/checked/focus states, and renders string content
through StudioButtonContentTemplate/StudioCaptionView. Prefer SharedBaseline
captions with matching font size for inline checkbox/hint rows; centre their layout
containers, never add per-label pixel translations. The entire indicator/label row
is clickable. Existing checkbox consumers are not automatically restyled.

```csharp
var option = new StudioCheckBoxUI { Content = "Show disabled agents" };
```

The agent manager stores its catalogue in Workspace/agents.xml.
Provider buttons retain their real browsers across reorder/rename. Their settings
manager appears in the shared owned overlay, with handle-only reordering, a
centered title, round discard X and green Save & close. The underlying pane layout
is retained. The settings view owns its fixed header/footer and internal slim
scrolling; the outer dialog covers both panes and follows owner bounds.
Main agent tooltips show lazy profile cards with ratings, usage and live availability.
Settings has left Enable/Disable and right confirmed Remove agent; removal is
committed immediately while other settings remain a draft.
Details, usage guidance, notes and all four personal ratings now persist in agents.xml; Cancel discards unsaved draft edits. Shared bounded favicon artwork
is reused across main buttons, settings and activity cards; offline uses a vector.

The browser-area Settings cog is vertically centred at the left and Fullscreen
at the right; the two blank placeholder buttons are removed. Normal agent context menus offer Reload page and an
Availability submenu for exhaustion reminders. Fullscreen restores on Escape.

The two Activity pane orientations share immutable activity data,
the same card/failure controls and the same guarded action controller. Main cards
have 224px primary content footprints and stretch to the pane bottom, aligned with
the prompt footer. Failures extend left, newest first. Older failures default to
expandable narrow rails. Vertical failures precede the activity heading.
New errors pop once; hidden/disposed views stop animation. Agent logos follow status
icons; a divider separates heading/message, and faults retain a divider above their
full-width Post to agent button with its filled left arrow. Every X is top right,
including collapsed faults; Copy error and log links are absent from card actions.
Successful correction-prompt posting collapses the specific fault subcard, with
its expansion state retained across refreshes and layout changes. Refused,
failed and timed-out posts leave it expanded. Vertical faults can also collapse
to compact expandable rows. Posting still leaves Send to the user.
Check Activity cards for sizing, failure identity and actions.

Stable game–agent routing UIDs are independent of per-post activity IDs. Rejected
patches continue listening with spinner/error. X cancels and removes the task;
The Activity button always takes a fresh snapshot. Successful activities disappear after commit.
Clear finished cancels rejected listeners and removes terminal activities, preserving
ordinary waiting/applying work. Fingerprints prevent
browser/download/clipboard replay, including after Undo. No source snapshot/version
gate or partial application is introduced. V4A follows the upstream compatibility contract; Aider uses pinned upstream first-match/fallback rules,
with Studio's exact target authority and atomic commits.
Browser, download and clipboard discovery run separately from patch validation.

## Verification and delivery

Build the root solution, then use [native UI checks](.Test/NativeUi/README.md), native
service tests in .Test and browser-script tests in .Test/*.test.cjs as appropriate.
Review the complete changed classes for ownership, boundaries,
async cleanup and rendered layout. Private WebView2 fixtures never automate login
or Send. Real provider behavior still requires a live smoke test.

While the app runs, use isolated artifacts/check/ output. Source edits, builds and
installation of verified unlocked outputs are allowed; never force-stop/restart
the app or force replacement of locked images. Loaded native code needs restart;
preserve project/history/settings/catalog/prompt bytes. Trusted HTML updates load
when the wrapper is reopened/reloaded; the former top Reload studio button is no
longer present. Native changes require rebuilding/restarting. Electron remains
outside this native work.


Reload page is available only for the selected agent tab, with selection checked
again at execution. It never selects another agent as part of reloading.

Posting failures use a prominent, taller browser notice with pop-in/out motion.
The control and native popup host are click-through. It keeps Click anywhere to
close text; any left click in a Studio window clears it immediately. Timeout uses
the exit animation. An application-filtered native mouse listener exists only
while the notice is visible and never consumes input. Focus-required errors do not
also appear above activity cards.

At the default prompt height, the tab strip uses the page's actual arranged height
so the bottom selected tab meets its outline without a pixel gap. Taller layouts
retain the capped header strip. Clear prompt uses a 14px vector box centred with
its text, rather than the smaller 12px icon box.

## Agent icon loading

Decoded agent icons are reused from a bounded session cache across native views.
Automatic discovery skips images the app cannot decode and tries the next icon
source. Failed loads retry after three seconds, then once a minute while the
view remains alive; disposing the view cancels its requests and retry delay.
The globe means no usable icon is currently available, not ongoing loading.

Recent prompt menus separate the newest bottom entry from older entries with a
subtle divider. Remove and save actions stay at the top right of each item.
The attachment strip adds height only to entries containing attachments.

## Activity previews and details

Check responsive ellipsis,
hoverable message-body detail actions, captured full-message modals and native verification.


## Multi-game state review

When a game tab changes, check that the prompt, activity and active browser page
belong to the same project. Repeat with two open games using the same provider.

## Per-game state and agent pages

Open game uses larger preview cards with separate labelled dates and game size.
Agent-attachment captures update snap.png in the owning project; until the first
capture, the chooser shows the joystick vector. Preview storage is outside game
source/history.


With background restoration enabled, the last selected game opens first,
falling back to the first healthy returning game. The tab strip preserves the saved order. A pending
tab has a dimmed name and a trailing themed spinner, with no preview or
activity actions. Ready tabs allow selection, game interaction and prompting.
After the first reveal, other sessions wait for a preview outcome or up to
five seconds, whichever comes first. Closing Studio cancels the wait.
Opening, creating, closing, renaming and moving tabs wait for the list to settle.
A selection during restoration is saved with the full returning list. Closing
Studio cancels remaining work and drains the settings writes. Recovery still
groups affected games after the restore pass.

Each game retains its own page for every agent it uses. Returning restores its
last selected agent; restart opens each visited agent's last successfully loaded
page for that game. Reload page returns to the configured Website URL. Clicking a
game tab or returning to the Studio window focuses the selected game iframe for
keyboard play when the game is visible and available. Busy indicators
are game-specific, while login profiles and availability remain shared.
Native studio/studio-state.xml under the game project stores per-game selection, stable
listener IDs and applied-patch receipts; preserve it through Undo and game renames.

Use explicit Snap attachments for either upload action.

### Shared dropdown interaction — 30 November 2026

StudioDropdownView keeps the whole native window interactive while a menu is open.
Controls outside the popup retain hover; the first outside pointer press dismisses
it without consuming the event, so the requested button, card or dropdown activates
on that same click. Inside-menu controls, including nested selectors, remain usable.
The opener retains its normal toggle behaviour. Enabled dropdown selectors use a
hand cursor. Every native scrollbar track, thumb, arrow button and nested template
part uses the arrow cursor in normal, hover and pressed states, including popup
menus and permanently thin card/tab rails. StudioStyles applies scrollbar cursor
exceptions after the generic button-hand style. Studio's HTML wrapper and Resource
preview chrome also explicitly use the default arrow for scrollbar pseudo-elements.

The source menu is titled Source. Its heading, full-width filter and right-aligned
sort control use consistent 10-DIP spacing; fixed divider lines bracket the scrolling
document list. Filtering and sorting stay outside that list. The redundant standalone
reference upload was removed on 4 December; normal Project uploads retain the reference appendix.

### File handoff feedback and action styling — 30 November

An attachment action immediately shows a labelled, rounded, non-intercepting spinner surface
inside the bottom centre of the agent WebView. Studio awaits the composition batch's
Rendered signal before input lookup,
source/screenshot preparation and response baselining, and remains through the
Chromium layout/drop and associated prompt work. Success, failure and timeout
release that action’s preparation state. Direct file transport shows the same
spinner and waits for its rendered frame before making its native calls. The
continuation is queued at Background priority, rather than running file work from
the render loop. There is no guessed sleep or busy wait. This confirms transport receipt only;
it does not claim that the provider finished uploading or accepted every attachment.
Switching away or detaching hides the indicator. Posting guards still prevent a
second file handoff on the same browser.

Posting feedback now has a fixed-width labelled surface: Preparing attachments,
Attaching files to chat, or Inserting prompt into chat. It only opens for a real
preparation/post on the presented agent page. The owning navigation version prevents
old-page feedback reopening on visibility changes; navigation, detach and browser
close release it. Background response scans/agent work never request upload feedback.
The reported idle flashing was not reproduced from the screenshot alone; regression
coverage verifies these lifecycle boundaries rather than attributing all flashing
to an established root cause.

Fault replies and other Studio text posts use the same bottom-centre indicator
once a valid editor target is available. It closes when Chromium acknowledges
Input.insertText. Studio does not poll for the inserted text afterwards: the user
may already have sent it, and the provider may clear/remount the editor or change
the conversation route. This confirms local native input only, never Send or
receipt by the remote model. Focus/origin/controller guards still precede insertion.

The existing 20-second native-command deadline reports an unacknowledged command,
not a frozen website. A timeout preserves the draft and blocks duplicate native
commands until the original finishes; no automatic repeat occurs. Once the initial
watch is armed, Project and Resource register/start their activities before posting.
Subsequent file/text posting failures leave those activities listening; they do not
mark them failed or stop their watches. Cancel/completion/close retain normal ownership.
File preparation retains its indicator ownership across the associated text post.
Concurrent text/file posts cannot interleave on the same browser. Native fixtures
cover delayed rendering, consumed text/route changes, posting timeouts followed by
same-activity correction, multiline edits, attachment ordering and native Undo.
Evidence: artifacts/check/posting-receipt/.

Delivery verification: the native composer and posting/listening browser fixtures
pass, alongside 493 service checks. Whole-file C# checks cover eleven files with
zero findings, exclusions or incomplete results. Manual review covers activity
ownership transfer, completion/cancellation races, pre-insertion controller/origin
guards, bounded transport waits and no duplicate insertion. Live provider timing
still needs verification against live providers.

ActionButtonStyle owns dedicated Dusty Rose Cancel/No, amber Undo, green Save/primary settings actions and
blue Redo: matching borders, radius, padding, centred content and coloured
hover/pressed states, retaining the shared disabled appearance. Coloured actions
have a fixed 32-DIP height and 5-DIP vertical padding, including confirmation
contents, matching regular action buttons. The top folder and
Open/New buttons share a 32-DIP height. The wrapper volume meter keeps keyboard
operation but has no surrounding focus rectangle.

### Right-panel overlay trial

DevelopmentSwitches.OverlayRightPanels defaults to true. The up-chevron overlays
Activities/History vertically over the whole game tab control below the top
toolbar, with unchanged underlying game width. It stays in the main window; no
popup, separate panel window or shadow is used. False restores the retained
third-column layout. The down-chevron returns the same controls to the bottom.
No second set of card state or browser controllers is created. The composer divider
and existing default dimensions remain unchanged.

The agent button strip uses WrapPanel.LineSpacing for gaps between rows, with no
trailing button margins: visible top and bottom padding are both 8 DIP.

The former request-cap/joined-camera presentation is superseded by the 14 December
inset controls. Game/Snap attachments retain the same 32-DIP height as
the other upload controls. The posting row minimum is 32 DIP, and the default lower
area minimum drops by the saved 4 DIP to 244. Prompt-header minimums and the resize
handle remain unchanged.


Resource collection now uses the live resource-request.txt template, shared
Activities, bounded binary acquisition, isolated playable/media previews and
project/global resource libraries.

Close confirmation includes waiting and ready-to-save resources. Taskbar close
restores a minimized Studio owner and raises its owned confirmation after the
native close callback completes; repeated close raises the existing dialog.
Keeping Studio open preserves listeners and unsaved resource files.


## Persistent linear History — 30 November 2026

Native History now requires an explicit unpinned Undo range and confirmation;
selected dim cards keep fully bright clickable empty pin buttons. Clicking again repins that
card and older selected cards; repinning the newest clears Undo. There is no
separate Reset pins action. Captions are
Undo/Redo without default counts. Redo survives restart in each project's
`state/redo/`. A successful new commit invalidates Redo. Manual disk-inbox intake is retired. Snapshots and private
player-save behaviour are unchanged. Evidence: `artifacts/check/history-redo-20261130/`.


## Minimum window and saved resource management — 30 November 2026

MainWindowView enforces a 1280 × 900 DIP minimum. The default is 1500 × 900
and startup is centred on the screen, avoiding the previous taller 950-DIP default
and a cascaded position that could put its bottom below the available desktop.
The native resource fixture verifies provider, prompt, game and lower-panel bounds
with fifteen agent buttons in both bottom and right docking layouts, and records
renders under artifacts/check/resource-management-20261130/.

Saved resource management and read-only location presentation follow
the resource workflow. MainWindow resolves agent
artwork and owns rename/delete orchestration; ResourceActionDialog supplies the
owned confirmation/name form, while ProjectEngine owns guarded filesystem changes.
Resource browsers and their response streams drain before any move or delete.


## Compact agent navigation and posting — 30 November 2026

AgentButtonStripView caps the agent list at one or two complete rows. When more
rows exist, ThinScrollView places its permanently six-DIP vertical rail to the
right, with the same track/thumb treatment as horizontal game tabs and cards.
The selected agent is brought into view after selection or viewport resize;
ordinary manual scrolling does not repeatedly snap back to it. Settings/fullscreen
stay centred outside the scroller. Navigation keeps equal eight-DIP top/bottom margins.

PostingActionsLayoutView retains Activity's reserved normal-width position across
request modes. As soon as the full attachment row no longer fits, Activity moves
below the remaining Auto detect tools, aligned at the right edge.
Wrapped attachment rows have six-DIP gaps; Activity has an eight-DIP gap beneath
the tools, and all controls retain six-DIP bottom breathing room. The left upload
symbol is inset four DIPs farther than before. Very narrow available attachment
columns place that group on its own row rather than cutting off its buttons.
The existing pane resize/minimum-height logic accommodates the toolbar's measured
height; no fixed-height clipping is used to hide extra controls.

Evidence and staged builds: artifacts/check/compact-left-20261130/. The running
application must be rebuilt/restarted to load native changes; it was not stopped.
See [the compact fixture](.Test/NativeUi/README.md#compact-left-layout).


## Activities tab status — 3 December 2026

Activities tab captions include the shared busy spinner whenever that game's
activity model has active entries, including while History is selected. The
timer stops for inactive/detached panels and when the last active entry finishes.
This status is separate from the gold attention border and NEW result badge.
Ready updates wait for an explicit Apply action.

## Shared dropdown headings - 16 December 2026

Source, Resource, Recent prompts, Saved prompts, Phrase book and Snaps use
StudioDropdownHeadingView. Its 16-DIP icon and 15-DIP semibold title share the
overlay title baseline setting (SharedBaseline on StudioCaptionView). This keeps
the capitals level with the icon even when letters extend below the baseline.
Keep the eight-DIP gaps and one-DIP theme-aware divider. Run NativeUi
`--dropdown-headings` to check visible alignment in all six menu bodies.

## Startup preparation follow-up — 30 November 2026

The saved active game's game/agent controllers start before later background tabs
finish preparation. Startup avoids the redundant history refresh after engine open,
preserves tab order, validation/recovery and lazy inactive agent pages, and logs
bounded cumulative preparation stages plus local wrapper/native response timings.


Resource dropdown items use the ResourceTiles vector for HTML and other generic
resources, matching the Resource toolbar button rather than showing a code/terminal
icon. Existing image thumbnails and audio/video/image type icons are retained.

## Pending-update and repeated-patch notices — 2 December 2026

The pending-update reload warning is removed from native and wrapper UI. Busy/risk
transport and source/save/history admission still operate. Identical rejected
patches against the same source are temporarily log-only, before fault grouping
or posting, controlled solely by DevelopmentSwitches.SuppressIdenticalRejectedPatchFaults.
New invalid edits/current-source changes still validate normally; applied-patch
replay protection is unchanged.

## Ready updates and explicit Apply — 3 December 2026

Ready browser replies wait for explicit Apply. Discarding a ready or blocked
update requires confirmation. Unapplied updates are held in memory and are lost
on restart. A visible reply may be discovered again. Apply revalidates the
current game before committing.

XML writers emit indented structural XML. Settings/catalog/prompt reads discard
insignificant layout whitespace before rewriting, so repeated saves keep tidy
nesting. Existing integrity/fingerprint calculations and Base64 payload values
remain independent of presentation whitespace.

### Fault correction format instructions — 4 December

ActivityCorrectionComposer supplies the same correction for Copy and Post, reading
the complete live selected Agent/Patch syntax (shared Aider-family rules plus
the literal/Explicit encoding, or the V4A fragment) on a worker and replacing
its routing placeholder with the original binding. It uses the original packet's
format, not current settings or received syntax. Detailed Copy fault includes this
same correction plus captured request/technical context. Missing or incomplete
selected instructions fail visibly before changing clipboard/composer contents.
Resource errors are separate and receive no Project patch instructions.

Ready XML retains outgoingFormat through restoration. Older records stay explicitly
unknown; invalid values reject without removing evidence. Restoration still does
not reconnect an agent or resume listening. Historical captured-fault viewer records
remain unchanged.

### New game starting points — 5 December

ResourcePreviewSnapshots now captures the resource WebView after successful loads,
before file changes/Save and normal dismissal, and drains before teardown. The
portable ResourcePreviewStore persists optional .snap.png and .icon.png beside
.resource.json; library publication copies them, while uploads/preview serving
continue to use only declared payload files. ResourceThumbnailView lazily reuses
those images in Resources and New game, with two global decode slots and row-owned
bitmap disposal. Capture/encoding/IO failures are diagnostic and preserve payload
save/close behaviour.

NewGameCreationView owns the wide, responsive four-panel presentation. MainWindowView
supplies real immutable project metadata and global resource metadata;
GameWorkspaceDialogs owns the modal lifetime and decoded-preview disposal.
The descriptions read “Create a separate game based on an existing game” and
“Build an HTML game from your proof of concept”, keeping the focus on the starting
point rather than the resource library's storage scope.
OpenGameItemView's compact variant reuses existing game previews and facts without
altering the normal Open game cards. Start fresh invokes the existing creation
callback. Use a game now creates an independent copy of a closed source, with
conditional checked-by-default saved progress, current-tab eligibility and the
shared progress/error surface. Resource and imported HTML now preview/accept before naming and create an independent protected local starting point.

Checkpoint-based creation retains its existing dedicated naming/progress view.
New game panel frames fill the available height using flexible grid rows, with
no page-level scrollbar. Use a game and Use a resource keep their headings,
descriptions, filters and footer text fixed; only their item lists use the existing
vertical ThinScrollView with its six-DIP rail. Their first items align beneath
the filters, with the original-game note fixed below its list. Start fresh and
Import HTML retain their content scrollers. The shared
HTML icon combines a portrait folded-file SVG with a solid contrasting `</>` badge;
the badge conceals the page edges behind it to keep its strokes separate.

NativeUi --new-game-view covers responsive bounds and creation/error/busy behaviour;
evidence is under artifacts/check/new-game-view-20261205/.

As of 6 December, the four-card starting-point view appears first, with Cancel.
Choosing Start fresh or an eligible game opens a compact naming view with the
starting point, name field, optional saved-progress choice and Back/Create game.
Back preserves the draft and selection; reselecting the same inspected game
also preserves its saved-progress choice. No creation occurs until Create game.
Inspection and creation retain their spinner/error/admission safeguards. The
dialog changes its card width and content sizing with the step; no second modal
is introduced. Resource/import use the existing verified provisioner with an owned resource seed.

### Posting progress text encoding — 4 December

The preparation, attachment and prompt-insertion captions in BrowserView contained
an already-corrupt Windows-1252 interpretation of UTF-8 ellipses. Their stored
code points were U+00E2 U+20AC U+00A6 instead of U+2026; Avalonia displayed the
literal source correctly. The source is valid UTF-8 even when its text is wrong,
so a strict decoder alone cannot detect this failure. The exact earlier editing
operation that introduced the conversion is not retained; do not attribute it to
a font, agent response or specific tool without evidence.

All three captions now use the C# Unicode escape for the intended ellipsis.
Test --text-encoding checks strict UTF-8 and common corrupt sequences across
first-party source/content and the optional local viewer, while preserving valid
Unicode. It also runs in the default service suite. Generated output, private
Workspace, vendor/third-party and frozen oracle/legacy directories are excluded.
The native --prompt-replacement fixture checks the actual preparation, attachment
and prompt-insertion captions alongside their existing handoff/lifetime checks.
No runtime sanitiser rewrites user text, game source or diagnostics.

### Acknowledging Activities fault attention — 4 December

Automatic fault reveal still shows the amber Activities-heading pulse. Previously
only clicking that heading acknowledged it, so using a fault card or Post to agent
left it flashing. Pointer presses and keyboard input anywhere inside the active,
selected Activities pane now acknowledge amber attention in the routed tunnel,
including events handled by card controls. This clears notification state only:
faults and listening continue. Refresh/game activation does not restart it; a new
fault can rearm it. Green ready attention and active-count spinner are unchanged.
The focused NativeUi --staged-updates fixture covers these input and lifecycle cases.


Snap captures and attaches a fresh game image. Its separate up-chevron opens
saved snapshots without taking a new one. That chevron and the Resource trigger
stay pressed until their respective popups close. Selecting an older snap
stages it without changing the working preview. The large preview permits only
archive deletion.
Resource Save/Close uses the native Saving preview… popup outside captured content.


### Create game requests — 6 December 2026

Check
creation eligibility, real attachments and protection. CreationComposerView keeps
one TextBox during measured tall/short full-width row reflow. ProjectTransfer composes live
create-game-prompt.txt or port-game-prompt.txt into the common Project task and
attaches real HTML or a payload-only ZIP. NativeProjectEngine derives mode from
Creation metadata and applied regular history. Data-only history does not complete
creation. StartingPointBadgeView is shared by composer, list and preview; Engine
also refuses deletion. Resource previews retain their existing capture/spinner/drain.

Focused checks: NativeUi --creation-composer and --creation-workflow, service Test
--creation, and ProjectEngine.Tests --creation. Evidence is isolated under
artifacts/check/create-game-workflow-20261206/; no live game HTML is edited.


### Back navigation and theme colour — 6 December 2026

Back is a return action with the existing left-arrow SVG and a muted, theme-aware
blue-grey treatment. ActionButtonStyle owns its shared fill/border/hover/pressed
colours; StudioTheme transforms those brushes live across all seven themes.
It is visually quieter than primary Blue/Green and distinct from Dusty Rose Cancel/No and Amber warning actions. Existing New game and starting-point Back buttons use it too.

ReadOnlyDetailsView.CreateBackButton uses the same readiness/dismissal guard as
its native close path, with disabled feedback during preparation and committing
operations. It is available on saved-resource and snapshot previews, activity/fault
details, history/path details and checkpoint browsing. Snapshot Delete and existing
Copy/Post actions retain their placement. Resource previews keep Back beside their
management actions. Checkpoints retain both footer groups: compact Back joins
New checkpoint in the left group; that pair stacks in narrow panes so its labels
fit, with Back at the bottom. The existing right actions stay together.
Back hides while the checkpoint creation form is editing, where Cancel is the
appropriate action. Closing still drains preview capture/playback.

Open game has a pinned Back footer outside its scrolling list, disabled while
opening a game. The shared GameDialog footer facility is opt-in; existing editing
and destructive-confirmation dialogs retain their existing labels/layouts.
Source View opens an external application and has no Studio Back footer.


### Shared Cancel/No colour — 6 December 2026

ActionButtonStyle.Cancel owns the dismissal/negative-choice palette, currently
Dusty Rose: #65434C fill, #B98D99 border, #7C5360 hover, #4D323B pressed and #F5F5F5
text/icon ink. The label's X stroke and hover/pressed foreground resources use
the same contrasting light ink. The semantic palette stays the same across
themes. Change this single style to try another palette.

All current Cancel and No/keep buttons explicitly use it: agent settings/removal/
activity confirmation, application/project close, checkpoint
creation/restore refusal, Undo/Redo confirmation, pending
update refusal, Phrase book editing, resource rename/delete and save preview.
Existing defaults, cancellation callbacks, confirmations and busy gates remain.
Restore/Delete/Undo/primary actions retain their separate styles. Game deletion uses Back for its non-destructive return action.

NativeUi --cancel-colours renders Dusty Rose and three clearly labelled alternatives
(Misty Rose, Soft Lilac, Warm Stone), with normal/hover/pressed fills and a contextual
Back/Cancel/Save row. Only Dusty Rose is production; alternative palette literals
live in the render fixture. Render artifacts: artifacts/check/cancel-colours-20261206/.


Game deletion's Recycle Bin/Trash confirmation and permanent-delete actions use
ActionButtonStyle.Danger. Its saturated red fill (#A62B32), brighter red border and coherent hover/pressed
fills distinguish it from Dusty Rose Cancel/No. These destructive actions use a
bin SVG. The safe return action is Back with the shared Back colour/arrow, including
permanent-delete and failure stages. Amber remains a separate warning/action palette, not the
game-deletion confirmation colour.


### Regular action-button geometry — 6 December 2026

ActionButtonStyle.Regular owns the 32-DIP regular action height, minimum/maximum,
layout rounding, centred contents and vertical alignment. All semantic action
colours call it. Uncoloured ordinary actions opt in too: close confirmations,
agent add/remove/tag actions, Phrase book Save/Add, patch-copy actions, History
Checkpoints, settings Publish and New game import. Checkpoint action helpers use
the same geometry. Disabled actions retain the identical geometry.

Do not impose this size on every Button: compact prompt tools (including Clear
prompt), mini View pills, icon-only tools, tabs, segmented choices and selectable
cards keep their deliberate layouts. New regular actions must use Regular or a
semantic ActionButtonStyle rather than a local height/padding recipe.

ActionButtonStyle.Compact owns the 26-DIP Activities Cancel all and History
Undo/Redo geometry. Apply it after semantic colours (which supply regular sizing).
Checkpoints remains a regular action. Cancel all targets only cancelable active
rows in the selected game, retains ready-update discard confirmation and never
interrupts an already-applying commit. Completed-only and empty games disable it.

Global agent tags are retained behind DevelopmentSwitches.GlobalAgentTagsEnabled,
currently false. The manager card and profile chips are hidden; catalog loading
ignores old tag nodes and writes omit/remove them. Usage, Notes and Disabled reason
use two-line-height wrapped fields. Usage and Notes show up to three lines in
matching tooltip cards, with muted gray styling for Notes.


### Game deletion entry — 6 December 2026

Delete game is the only footer action in Game settings. It uses the regular-height
Danger style with the bin SVG and sits at the right. The standard
round header X is visible. X/backdrop/Escape retain dirty/busy dismissal guards. The upper-right toolbar retains only New/Open game beside the
theme selector. Settings disables deletion for its captured busy reason; native
admission and confirmation-time guards recheck authoritative state. While its
confirmation is open, settings remains attached but busy. Back preserves the
settings view and name draft; successful deletion closes it. Existing recycling,
explicit permanent confirmation, target identity and unrelated-game protections
are unchanged. See the current deletion contract.


### Game Studio logo

[The Night SVG](Assets/game-studio.svg) supplies the executable icon,
offline editor, toolbar, landing page and native windows. StudioBranding
applies the live palette where available. The [asset guide](Assets/README.md)
covers automatic generation and the SVG format.

Create game uses StudioIcons.CreateGame's game-window-plus path in the native
Project tab while creation is active. Its tab-end upload cap keeps the Upload
arrow, with a game-creation accessible name. The
same geometry is embedded in the starter's neutral creation screen and compared
by the browser fixture. Change request keeps the existing tab glyph. Header/upload
builders take the creation state explicitly; resource and prompt-only labels
remain their existing modes.


## Icon and caption construction

Use the shared constructors below. A bare SVG catalogue is not an audit of the
app: inherited fonts, button templates, available content height and popup/dialog
composition must also be checked in the actual controls.

StudioIcons.Create keeps the editable paths in 24-unit coordinates, centres their
complete stroked outlines and places the artwork inside one centred 25-unit canvas.
The single extra band is shared by all layers, including the HTML badge and filled
checkpoint detail. Heading icons use odd DIP sizes (25 at the standard 22-DIP
heading) to preserve the pixel layout. No caller should compensate with a local
one-pixel translation or asymmetric padding. Standalone SVG assets still need
centred viewboxes. Preserve provider-owned artwork and existing game HTML.

StudioCaptionView has two typography roles. Ordinary UI captions use the font's
cap height and a device-pixel baseline, so letters such as p/g do not move the
whole button label. Single-line measurement encloses the line box in whole device
pixels; the cap metric and baseline are quantised against the containing
top-level surface, retaining alignment when a row has a fractional origin.
All single-line headings use the shared cap baseline automatically through
IsHeading. StudioIcons.Title and OverlayTitle use the same calculation. The
initial capital stays aligned with the icon when the title includes descenders.
Linked starting-point captions use SharedBaseline with compatible sizes/line
heights and the normal font metric. Do not set IsHeading on those linked rows.

Open-game titles share one baseline across selected and idle tabs. Keep layout
rounding off on the game tab body so the open bottom border on a selected tab
does not round the title, cog and close icon down together. Run NativeUi
--game-tab-controls for selected, idle and busy game headers and --resource-tab
for both Game and Global layouts. These checks measure painted ink against the
inside of each heading, including the open edge.

StudioIcons.Label uses StudioIconCaptionView to arrange the icon against the
caption's rendered cap-height centre, reusing the same quantised font metric as
StudioCaptionView's baseline calculation. This preserves the caption baseline
while correcting fractional icon/lettering drift in compact buttons. The icon
centre is snapped to the containing surface's device-pixel grid so larger font
metrics do not leave strokes straddling a half pixel. It applies
to horizontal icon/caption rows; empty captions and vertical stacks retain normal
layout. Do not substitute a local pixel offset.

RenderTextLayout retains TextBlock shaping, ellipsis, colours and automation.
Wrapped text uses normal TextBlock rendering. There is no raster readback, polling
or screenshot measurement in the production caption renderer. Measurement and
pixel comparisons belong to the native test harness.

```csharp
var save = new Button { Content = StudioIcons.Label("Save", StudioIcons.Save) };
ActionButtonStyle.Green(save); // Includes the regular 32-DIP action height.

var back = ActionButtonStyle.CreateBack("ExampleBack");
var heading = StudioIcons.Title("Game settings", StudioIcons.Gear);
var caption = new StudioCaptionView { Text = "Starting point", FontSize = 12 };
```

StudioIcons.CloseButton owns round icon-only close actions. Compact prompt tools
retain their own sizes. StudioButtonContentTemplate renders plain Button strings
(including ToggleButton and CheckBox captions) through the same component while
preserving Button.Content and returning
existing Control content unchanged. Never substitute a string-only template:
that turns complete control trees into type names. The composed test verifies
both literal captions and control-content identity. Regular action styling must
not add a second string-to-control conversion.

Add paths as StudioIcons constants. --alignment-checks runs both maintained
suites: --icon-alignment discovers every constant and checks complete painted
artwork at nine sizes/four raster scales, including the small 11/12/15-DIP controls.
--composed-alignment checks the real main toolbar, Activities/History actions,
Recent prompts/Saved prompts/Phrase book and Snap/Resource/Source triggers and
their open menus (upload menus use empty private fixtures). It also
discovers native Button subclasses and StudioIcons.Label pairings from current
App source, writes a source inventory and checks the caption/icon variants in
default and regular families. Compact rendering uses the actual compact controls
and the complete glyph catalogue at the real compact font size. The source
viewer also allows manual exploration of compact variants. Literal Button
captions are included.
Dynamic glyphs resolve through method parameters and constant return paths where
possible; unresolved glyphs expand to the complete catalogue. Dynamic text uses a
representative caption. These source cases supplement actual-view checks; they
do not establish that every rich or data-bound business view has been rendered.

Measurements render the containing top-level surface, retaining the actual
parent layout and pixel origin. Saved component previews crop that same rendered
surface; isolating a subtree can change text alignment as well as pixel position.
Black/white ink masks distinguish caption/icon
coverage from backgrounds. Compact samples call ActionButtonStyle.Compact,
including its actual 11-DIP font. Hover, pressed and disabled states are checked
on the actual panel/prompt controls; dropdown arrows and popup font inheritance
are included. --button-controls runs this focused actual-control subset.
It rejects empty coverage, captions bypassing the shared renderer, control content
replaced by a template, and misaligned painted results. The half-physical-pixel
comparison accounts for odd/even raster extents; do not loosen it to hide failures.

Inspect the affected real views too. --creation-composer covers the common
name/pill/View baseline and narrow ellipsis; real dialog, agent, resource, history,
activity, snapshot and checkpoint fixtures exercise their composed controls.
Raster rescaling is not physical-monitor DPI acceptance. Retain the viewer below
to inspect real controls and alternate themes/states.

## Alignment viewer

For a centred page/section heading with a leading icon, anchor the text itself to
the row centre; reserve an equal icon slot and gap on the right. AgentManagerView
shows both fixed and auto-width balanced grids. Ordinary buttons, tabs and badges
continue centring their complete icon/label group. Left-aligned dialog headings
keep their existing layout. Do not use a text/icon translation to compensate.

Run [.Tools/view-alignment.cmd](.Tools/view-alignment.cmd), or the accompanying
[PowerShell launcher](.Tools/view-alignment.ps1). It builds the current source into
artifacts/check/alignment-viewer/native, leaving normal app binaries untouched,
then opens the maintained native viewer. Close an existing viewer before asking
the launcher to rebuild its locked binaries; it never force-stops Studio or the IDE.

The viewer contains the actual toolbar, default/regular/compact button families,
headings (including Stop), all icon sizes, the responsive Create game prompt and
agent settings, source-discovered regular/compact catalogues and interactive
prompt and upload dropdowns. Theme and interaction-state selectors allow manual inspection.
Run pixel checks executes both alignment suites in a contained child process and
shows their output on Results. The same gallery constructor feeds the viewer and
tests, and new constant icons appear automatically. Popup menus retain their opener
font family. Viewer audits report clipped/offscreen rows rather than claiming
painted coverage for them; the source catalogue is paginated for full coverage.

All example projects/resources/catalogs are private fixtures under the viewer
output. Toolbar commands are covered for read-only inspection; there is no live
workspace/session or provider chat attached. Closing cleans up the fixture and any
owned check process. --alignment-viewer-smoke renders the twelve pages, checks the
composed rows, switches themes/states and exercises Run pixel checks.


Native text inputs (including the multiline app prompt), lists, dropdowns,
code/details and other scroll viewers inherit the same low-profile scrollbar
style in both orientations. StudioStyles owns six-DIP sizing/four-DIP content gaps;
ThinScrollView owns the shared rounded artwork. Native template scrollers retain
Avalonia paging/wheel/drag/value handling.
