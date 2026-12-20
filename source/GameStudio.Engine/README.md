# GameStudio.Engine

Building Engine runs the [game API generator](../GameStudio.Content/Build/game-api.mjs)
against the current Content SDK sources and their storage imports. The generator
checks these sources on every build, including Visual Studio builds, and writes
changed bytes under obj. Engine embeds the result without loading Content.dll.

Independent .NET Standard 2.0 project engine, verified on Windows. It remains
buildable and testable without a UI dependency. Avalonia now composes it for hosted
validation, application, history, records, workspace and exports. Legacy
JavaScript is retained as test evidence, not a browser-only runtime backend. The native [App](../GameStudio.App/README.md) hosts the
[JavaScript library](Library). After building Release, run the reader, record and
publisher comparisons from the checkout root with Node.js.

```text
node --test source/GameStudio.Engine/.Test/Browser/game-reader.test.mjs source/GameStudio.Engine/.Test/Browser/record-plan.test.mjs source/GameStudio.Engine/.Test/Browser/game-publisher.test.mjs
```

These comparison suites require the relevant game fixtures.

From the repository root:

```text
dotnet restore source/GameStudio.Engine/GameStudio.Engine.sln
dotnet build source/GameStudio.Engine/GameStudio.Engine.sln -c Release --no-restore
dotnet run --project source/GameStudio.Engine/.Test/ProjectEngine.Tests.csproj -c Release --no-restore
```

The focused solution includes this library, its tests and the existing portable
Core dependency. It does not build or reference Avalonia. The pinned SDK predates
.slnx support, so the focused solution uses .sln.

ResourceLibraryStore owns named project/global bundles, bounded staging and safe
atomic publication independently of game history.
ResourcePreviewStore owns optional PNG preview sidecars, bounded reads, metadata
identity/reparse checks and atomic individual image replacement. ResourceLibraryStore
carries them through staging publication and permits their removal with a full
16-file bundle; they never become declared resource payloads.

## Lossless container compression

Studio writes line-oriented editable HTML. Published copies, baselines and
checkpoint images use the playable gzip/base64 envelope. GameArchive expands
the exact script bytes before History replay and restoration. Checkpoint
inventories verify stored bytes. SourceExport sends decoded document text.
`--save-plan` and the normal suite include CatalogEncodingChecks. Run the shared
browser decoder checks with:

```text
node --test source/GameStudio.Engine/.Test/Browser/catalog-codec.test.mjs
```

## Data JSON formatting

The Engine uses pinned fracturedjsonjs 5.1.0 (MIT) for
changed Data saves and touched Data JSON source patches. Stored source and agent
exports share the same compact, token-preserving 160-character profile. Opening,
no-op/User saves and unrelated patches do not reformat Data. Existing History and
checkpoint images remain exact. See [third-party notices](ThirdParty/README.md).

The normal suite and `--save-plan` include maintained DataJsonFormatterChecks for
lexical preservation, safe wrapping, original-line patch matching, diagnostic
mapping, unchanged-document protection and byte-exact Undo/Redo after reopen.

## Snapshot retention

ProjectSnapshotStore retains up to ten numbered studio/snap PNG archives per game,
excluding protected snap.png. Successful capture/promotion prunes older modified
dates under the same project mutation lease; numeric filenames break date ties.


## Persistent linear Redo

New hosted agent patches carry optional HistoryAgentDto attribution into their
atomic history journal. Existing unattributed/manual/editor changes remain valid
without it.

The engine now references
[GameStudio.History](../GameStudio.History/README.md), borrowing its existing writer
lease for verified XML/VCDiff transitions. Applied history is state/applied/diff-*.xml,
with Undo continuation in state/redo/ and a packed baseline at state/base.html.
Unapplied updates stay in memory. On restart, a visible provider reply may
be discovered again. Apply revalidates the current documents.
Existing stage.xml and
transition.xml are temporary publication/recovery evidence, not permanent cursors.
Explicit conversion utilities are off-grid tools, not startup compatibility paths. Native preview
reads patch text directly, while full image reconstruction is an explicit API.


## Current checkpoint

- Workspace catalog, portable names, safe creation/opening/rename and owned open
  handles are implemented independently. See the
  [workspace API and lifetime contract](workspace-contract.md). The later hosted
  integration uses these APIs directly; the thin wrapper no longer manages workspaces.
- All three patch readers and shared text application are implemented; Explicit decodes
  JSON source-line arrays into Aider hunks with original response locations. V4A uses the
  pinned upstream grammar/application policy, and pinned Aider matching with Studio's atomic/path safeguards. Original parser,
  whole-container patch and module input/outcome cases are captured into test JSON
  and executed with the shared JavaScript library through the Node test bridge. Retained DOM,
  browser, native UI and transport assertions keep their actual owners; the
  [implementation review](implementation-review.md) records the engine coverage.
- Container catalog/manifest/loader rebuilding and Acorn module/import/offline
  validation are implemented. Private frozen starter/2D/3D containers retain all
  authored text/UIDs through rebuilding. Generated loader JavaScript remains a
  versioned resource; it is not translated into C#.
- Initial guarded local-file storage is implemented with expected-content checks,
  atomic replacement, asynchronous writer admission and explicit disposal drain.
  It is tested on Windows only so far.
- Source/authored commits and ranges use exact byte identities with directional
  binary patches. Metadata listings stream XML headers; no prior full-game images
  are loaded to list cards. History state is freshly admitted for each mutation.
  Validation reuse is separate from authoritative history admission.
  Startup finishes pending admitted work; normal mutations require coherent state.
- Explicit activity leases prevent Undo/Redo for an active game's activities and
  prevent activity admission during a prepared history change. The native host
  holds these leases before posting/listening through waiting and rejected states.
- Authored document revisions, no-op saves/deletes, history kind and private-data
  isolation have executable checks. Private User records have revision,
  payload, quota and bounded last-good backup services.
- XML bindings/preferences/applied receipts and legacy migration are implemented.
  Failed receipt persistence after a source commit reports committed-with-warning;
  history provides a second replay guard. Clearing history persists replay
  receipts first. Inbox imports use content-derived history IDs and archive only
  the exact original file. Recovery records retain its actual filename/text.
- Source corpus/inventory and cache regeneration use the validated catalog;
  manifest publication is last. Candidate policy groups one read's faults,
  source-keys its rejection cache, reports genuinely repeated observations,
  excludes only invalid instruction examples and never joins read fragments.
- Portable storage-request validation/session admission/uncertain-receipt policy
  and bounded operation-stage diagnostics are implemented. The application still
  owns trusted frame/source checks, postMessage, logging and UI dispatch. Engine
  diagnostics use a bounded pull buffer; transactions never await a log writer.
- Audit obligations have a separate implementation map and rationale record.
  Real-disk, fault/recovery, blocked-disposal, quota, symlink and generated-game
  browser acceptance pass. The [review](implementation-review.md) records ownership,
  deliberate corrections, retained integration obligations and capability limits.

The final independent suite passes **2,367 checks** in Debug and Release, including
the workspace extension. This count includes repeated diagnostic fields and golden vectors, not 2,367 distinct original
tests. Seven frozen JS suites (77 tests passing during capture) generated 359 unique
input/outcome vectors, including whole-container operations. Three rebuilt frozen
games start offline in Chromium and re-import through the engine. Both focused
solution builds pass with zero warnings/errors. Locked restore, assembly target/
dependency checks and the maintained whole-file style check pass (141 C# files,
zero findings/incomplete files). NuGet's vulnerability query reported no known
vulnerable packages for the resolved graph on 29 November. Manual boundary/lifetime
review is recorded separately; none of these checks proves every future integration.

Verification on 29 November covered Windows only.
The target/dependency design remains portable; Linux/macOS file locking and
replacement have not been exercised and must not be described as verified.
Cross-platform engine testing and a separate WebView2/native portability review
remain explicit deferred investigations.

## Deliberate implementation choices

- Container documentation still comes first. Equal-rank embedded entries use
  ordinal path ordering instead of host-locale collation, making new output order
  stable across operating systems. Original history images will be restored as
  exact bytes, never rebuilt to undo. Record/golden comparisons must distinguish
  this ordering correction from source changes.
- A project mutation lease uses a retained empty .gamestudio-engine.lock file.
  Cooperating engine instances hold an exclusive handle; the file is not unlinked
  on release, which would allow competing lock identities. This is coordination
  metadata, not a new history or snapshot format. No live project was touched.
- File operations have explicit expected hashes. Atomic replacement uses
  File.Replace for existing targets and File.Move for absent targets; it never
  deletes the original as a fallback. Unsupported storage semantics must fail.
- Lease disposal does not block a UI thread behind a write. Completion exposes
  the drain; already-admitted work finishes before the OS handle is released.
  Only genuine sharing/contention errors retry acquisition; a missing root does
  not become an endless retry.
- Disk reads and replacements have resource limits: 64 MiB game/export, 2 MiB
  private record, 32 MiB pending-update XML and 224 MiB directional-history XML
  (patch/codec logical bounds are enforced separately). The packed HTML baseline
  shares the game limit; no incoming file inbox or full-image XML baseline remains. Reads check both initial length and growth; no unchecked
  File.ReadAllBytes remains in disk storage. These bounds do not replace logical
  record, patch or XML validation.
- A prepared change holds admission until commit or disposal. Do not call another
  operation on that same session while retaining an unused preparation; finish or
  dispose it first. The caller may prepare its UI cover between preparation and
  commit. No engine transaction calls or awaits application UI code.
- Mutation results distinguish no replacement admitted, committed, unchanged,
  previously received and recovery required. Release failures after a verified
  commit are committed-with-warning, never a content rejection. Recovery journals
  conservatively retain uncertainty when a storage operation fails around the
  replacement boundary.
- System.Text.Json remains a package dependency. Studio uses the dedicated
  WebView for offline static validation without executing project code.
  [Redistribution notices](ThirdParty/README.md) accompany the source/output.
- CandidatePolicy is one retained game–agent policy instance, not one global cache.
  Each assessment has explicit read/activity identities and a complete immutable
  source image. Origins are supplied by acquisition, never guessed by the engine.
  BoundBody is only for a body already unwrapped from verified matching markers;
  a downloaded file's name, URL or MIME type never establishes that evidence.
  Recreated/changed DOM evidence remains the reader's responsibility. The engine
  cannot infer that an observation is new merely because another activity began.
- Prepared source commits retain the original patch in their XML record. There is
  no raw disk inbox, manual import API or original-file archive/adoption stage.
  Browser, download and clipboard discovery stage verified updates in memory.
  Apply revalidates current source before the normal serialized commit.

## Maintainer fixtures

Run the frozen patch tests without a private baseline or game files after a Release build.

```text
dotnet run --project source/GameStudio.Engine/.Test/ProjectEngine.Tests.csproj -c Release --no-build -- --golden-patches
```

The optional .Test/capture-patch-vectors.mjs tool requires the original audit
baseline. It writes candidates and logs under ignored OracleWork/Recorded.
Review changes before promoting any fixture. Keep source labels relative to
the original suite. Policy hashes cover complete rows, including those labels.

.Test/capture-runtime.mjs captures the audited game loader into the checked-in
runtime resource. SDK/runtime changes require an intentional resource refresh,
licence review and generated-game browser tests. Do not silently pick up changing
JavaScript source while developing the independent engine.

All tests use frozen/private files. Preserve the baseline traceability registers;
record replacement tests and comments separately as the port progresses. Before
cutover, inspect current Avalonia deltas against the frozen audit rather than
assuming that code remained unchanged during this work.

Additional verification from the repository root:

```text
dotnet restore source/GameStudio.Engine/GameStudio.Engine.sln --locked-mode
dotnet build source/GameStudio.Engine/GameStudio.Engine.sln -c Debug --no-restore
dotnet run --project source/GameStudio.Engine/.Test/ProjectEngine.Tests.csproj -c Debug --no-restore
node source/GameStudio.Engine/.Test/browser-acceptance.mjs
python source/GameStudio.Engine/.Test/verify-port.py
python source/GameStudio.Engine/.Test/verify-package-assets.py
```

The package check optionally accepts a restored Engine project.assets.json path for isolated builds.
The Engine test executable uses Node for the JavaScript test bridge.
Browser acceptance requires Chromium and the Release test run's emitted fixtures.
The two Python checks are maintainer evidence tools: the first requires the retained
audit evidence and the second a completed package restore. Neither is required by
the library or its C# test executable. Evidence is retained under
`artifacts/App/check/portable-engine-implementation/`; captured native deltas
remain alongside the frozen audit. The unused-import analysis also ran without
findings; its workspace-reference warning is retained in the log rather than hidden.
The workspace addition's builds/tests/style/source hashes are recorded separately
in `artifacts/App/check/workspace-engine-implementation-20261129/`; earlier
delivery reports remain historical evidence rather than being overwritten.


## 30 November integration deltas

The post-audit V4A rejection-only whitespace/internal-blank-line diagnostics are
ported in V4aContextFeedback. SearchResponseLines and Hunk preserve actual response
coordinates, including added lines and repeated file operations. Since 1 December,
acceptance uses upstream V4A fallback matching first;
this separate rejection-only comparison still cannot apply or repair an edit. All 41 captured calls from the maintained
JS diagnostic suite replay in ContextFeedbackChecks, including omitted incomplete
or ambiguous evidence, CRLF, anchors/EOF, ordering and large comparisons; canonical
atomic rejection is checked separately. capture-context-feedback.mjs intentionally
refreshes those new vectors from the retained current JS tests, without replacing
the frozen original 359 vectors.

StorageProtocolSession replies now have a separate 9 MiB transport allowance for
the existing 8 MiB initial record batch plus metadata; individual untrusted record
payload limits remain 2 MiB. Regression cases cover accepted larger initial replies
and rejected oversized replies. PreparedProjectChange.HasChanges lets a host avoid
unloading a frame for a durable duplicate/no-op. These APIs remain portable.
Windows engine verification now passes 2,513 checks. Linux/macOS execution remains
explicit future work; native WebView2 checks do not establish their portability.


ResourceLibraryStore also owns saved-bundle RenameAsync/DeleteAsync. Both serialize
through the resource gate and recheck library containment, reparse boundaries and
request identity. Rename moves one directory without overwriting another; folder
names are authoritative on reload. Delete preflights bounded flat contents for
in-use files before removal. IsGlobal reports the actual library location, avoiding
confusion with a project named Global. These APIs never enter game history.


## Full V4A compatibility - 1 December 2026

V4A matching handles optional first hunks, structural padding, anchors/EOF, original-file replacement
spans, additions-only EOF appends, bare-CR handling and final-newline normalization.
Studio routing, protected paths, collision checks, bounds, validation and atomic
commit/history stay separate. Environment metadata cannot retarget a response.

All 47 audit cases are maintained regressions; 40 reviewed input-hashed policy
deltas preserve the original 359 vectors rather than rewriting history. Exporters
share one introduction, and cache freshness includes that introduction. Current
agent previews are regenerated; prior text remains archived.

## Shared validation reuse — 2 December 2026

Completed structural reads, canonical rebuilds and module/local/import validation
reuse bounded process-local results for exact inputs and policy/context. Dependency
changes invalidate resolution; changed JSON is checked again. Fresh source/revision
and recovery checks retain authority. Restart clears entries; missing/oversized/
evicted entries take the full path.


## Current folder history authority — 3 December 2026

Applied diff XML in state/applied/ and undone XML in state/redo/, with record-owned
parent/hash links, drive Undo/Redo. A successful new history change deletes abandoned
Redo after preserving replay receipts. Rejections, duplicates and no-op work preserve
Redo. Plain state/base.html is the exact starting HTML. Checksummed state/transition.xml
and state/stage.xml exist only for interrupted-operation recovery;
there is no permanent cursor, ClearHistory API, clear floor or retained/cleared archive.
The old JSON/cursor baseline and disk-inbox runtime routes are removed. The archived
cutover tools are separate from the production History library.


## Checkpoints

CheckpointStore is the Engine-owned disk checkpoint capability. CheckpointTransaction
publishes its staged, checksummed replacement plan under the existing game writer
lease. Native startup recovers before opening a writable session; ProjectSession
refuses unresolved checkpoint intent. There is no permanent cursor/index/sequence
file.
Run ProjectEngine.Tests with --checkpoints for the focused capture/restore/recovery
matrix; those cases also run in the full engine suite.

For repeatable save profiling, build the Release test executable into a fresh
artifacts/check directory, then run it with
`--checkpoint-profile <saved-checkpoint-folder> <fresh-output-directory> 3`.
It copies the selected checkpoint's game, baseline, applied history, user records
and snapshot into a new isolated game for each run. The source is read-only.
Results include input hashes, per-phase wall times, temporary allocations and
first-chance missing-path exceptions. Keep before/after inputs identical; do not
benchmark by saving checkpoints in a live game. CheckpointStore.DrainDiagnostics
exposes bounded phase observations without awaiting a logger inside the transaction.

## Guarded game recycling

Workspace deletion uses an injected IWorkspaceRecycleBin host capability. Engine
owns validation/admission, while [Platform](../GameStudio.Platform/README.md) owns
native OS operations. See [workspace contracts](workspace-contract.md#guarded-recycling--4-december-2026)
for the deletion flow.

A separate DeletePermanentlyAsync path uses the same guards and reports partial
failure honestly. It is an explicit host-confirmed alternative after recycling
fails, never a silent behavior of the native Trash adapters.


## Durable authored acceptance

WriteAuthoredAsync waits for complete HTML and History publication on both save
and delete. The existing transaction files support interrupted-write recovery.
Unresolved publication errors block further session work until reopening. No save.xml, new XML schema or game SDK API is
introduced.

Focused tests: ProjectEngine.Tests --authored-receipt. For an actual isolated
process-termination/reopen rehearsal, build the test executable under artifacts/check
and run .Test/verify-accepted-save-crash.ps1 with -TestExecutable, -SourceProject
and a fresh -EvidenceDirectory. SourceProject must be a frozen artifact copy of
Virtual Village or Willowmere. The driver verifies ownership before terminating
only its paused test child; it never targets a live Studio/IDE process. Recovery
uses ProjectWorkspace.OpenAsync, checks the staged revision and exact
Undo/Redo, then opens again to verify no duplicate History. Test transport receipts
are written only under the supplied artifact evidence folder.


ProjectSnapshotStore maintains root snap.png and numeric studio/snap/ PNG history
through normal storage admission. Dates come from file modified times; timestamp
updates use IProjectTimestampMutation under that same lease. Promotion refreshes
the selected image and the former current preview so the latter is the newest archive. Archived snaps
can be deleted or promoted with expected-content checks; current snap.png is
protected from deletion. No XML index is written.


ProjectCopyStore inspects and copies closed projects under an exclusive source
lease. It reads exact current HTML/User/resource/preview inputs without opening
an editing session or replaying Redo/pending work. ProjectCreationSeed and
ProjectProvisioner own verified independent staging/publication and fresh history.

Focused Engine verification: ProjectEngine.Tests --copy-game.


## Create game origin and prototype publication — 6 December 2026

ProjectCreationStore publishes fresh native games with validated Creation metadata
through ProjectProvisioner/ProjectCreationSeed. Prototype files and generated local
resource metadata are staged, hash-verified and published in the same project
operation; failure cleanup only removes matching owned files. ResourceLibraryStore
imports bounded UTF-8 HTML into owned staging and enforces bound local-resource
delete protection. Normal copied/checkpoint-created games omit creation origin.

ProjectCreationDto distinguishes creation origin/binding, current applied regular
history and a checkpoint-relative baselineCreated flag. CheckpointStore captures
and restores that context transactionally. Data history is independent. Focused
checks: ProjectEngine.Tests --creation and --copy-game.


## Aider Explicit — 12 December 2026

Review the
opt-in format header, logical-line arrays, original response location maps, shared
composition, unchanged matching/safety and isolated verification. No agent is enabled
automatically. Source exports and game APIs are unchanged.
