# Independent engine implementation review

29 November 2026. This records the independent delivery, not Avalonia integration.
[README](README.md) owns current commands and acceptance status.

## Responsibility and invariant review

| Original responsibilities | New owner and executable coverage |
| --- | --- |
| Aider/V4A parsing, literal matching, paths, coordinates and rescue hints | Patch parsers, TextPatcher and PatchPlanner; GoldenPatchChecks, GoldenPlanChecks, MatchingChecks and ContainerChecks. 359 original input/outcome vectors cover seven frozen JS suites. Those original 77 tests passed during capture. |
| Catalog, required resources, manifest, executable bridge and offline modules | ContainerCodec and the JavaScript-backed ModuleValidator; ContainerChecks, GoldenModuleChecks and three emitted-game browser fixtures. Authored lines/UIDs survive rebuilding; Undo restores original bytes. |
| Serialised apply, source race checks, history, exact ranges and interrupted writes | ProjectSession, PreparedProjectChange, HistoryJournalStore and HistoryQuery; HistoryChecks, HistoryRangeChecks, HistoryClearChecks, InboxChecks, DiskEngineChecks and LifetimeChecks. |
| Editor/data records, revisions, no-op saves and mixed history | AuthoredDocumentStore and session preparation; AuthoringChecks, AuthoringParityChecks and HistoryRangeChecks. Both sides of source replacement and a failed final authored journal are covered. |
| Private player/settings data, initial handshake, quota and backups | PrivateRecordStore and RecordValidation; PrivateRecordChecks, QuotaChecks and DiskEngineChecks. Deferred handshake records remain explicitly readable. Private data never enters source exports or Undo. |
| Storage message shape, per-load identity, deduplication and uncertain receipts | StorageRequestPolicy and StorageProtocolSession; StorageProtocolChecks. The application still verifies the actual sender/frame before passing JSON to the engine. |
| Native metadata, binding IDs, preferences, receipts and legacy migration | StudioMetadataStore; MetadataChecks and DiskEngineChecks. Preserve unknown XML, prohibit DTDs, never silently reset unsupported/corrupt state. Verified current metadata wins over a stale legacy file. |
| Prepared corpus, inventory, individual documents, freshness and atomic publishing | SourceExport, SourceExportStore, SourceAttachmentFormatter and StandaloneGamePublisher; ExportChecks, WindowsFileChecks and PublicationChecks. Derived cache failure cannot roll back authoritative source. |
| Response routing, one-read candidate selection, grouped failures, repeats and invalid examples | Existing Core plus ResponseRouter/CandidatePolicy; RoutingChecks and CandidateChecks. Acquisition owns observation provenance. No cross-read fragment assembly or filename/MIME routing bypass. |
| Guarded storage and operation lifetime | IProjectStorage/IProjectMutation, FileProjectStorage and AtomicFileIO; StorageChecks, LinkGuardChecks, WindowsFileChecks, DiskEngineChecks and LifetimeChecks. Real Windows replacement, contention and symbolic links are exercised. |
| Operation diagnostics | Pull-based OperationDiagnostics; DiagnosticChecks and HistoryClearChecks. No arbitrary logging callback runs inside a transaction. Terminal results agree with confirmed/uncertain work. |

The old test files are retained as evidence. Runtime editor/SDK, DOM, frame,
WebView2, clipboard, provider, UI and workspace assertions keep their existing
owners. They are not translated into C# by pretending that a portable library can
exercise those surfaces. Their engine invariants have the coverage above; their
integration assertions remain obligations for the later cutover. The independent
suite does not certify the current native UI or resolve the audit's two unrelated
existing legacy-suite failures.

## Traceability

[verify-port.py](.Test/verify-port.py) verifies the frozen source hashes and writes
a separate implementation map under
`avalonia/artifacts/check/portable-engine-implementation/implementation-map.json`.
It links all 247 source records, 1,293 test/assertion records, 1,029 method records
and 184 comment records. Comment text is preserved in that map; retained original
locations remain available. Neither frozen dispositions nor their original
`Not implemented` fields are rewritten to manufacture completion.

The map is a navigation/integrity check, not a semantic proof. Mixed-owner rows
deliberately identify both engine coverage and retained source. Consult the table
above and the audit's method ledger before deleting a mixed native/JS class.
Comments about browser overlays, frame reloads, clipboard station lifetime,
cookies, watches or UI teardown stay with those owners. They do not become engine
callbacks. Specific rationale changes are recorded in the map rather than copied
as misleading comments about removed browser APIs.

Native source changed during this work. The first separate delta captured 19
changed audited files and 11 new C# files. Its new source-attachment filename
policy was also extracted into SourceAttachmentFormatter and tested. A second
delta captured 17 subsequent changes: activity/details/card presentation, prompt
controls and themes, menu pass-through, source icon and their UI tests, plus
volatile IDE layout. These remain native presentation responsibilities, with no
new engine policy. Both delta manifests retain exact hashes, source snapshots and
diffs under the audit's `deltas/` directory. Recheck again immediately before
integration; this review cannot freeze another task's future edits.

## Deliberate corrections and retained safeguards

- The new engine uses ordinal path/name tie ordering and actual timestamp ordering,
  avoiding machine-locale ordering. Canonical UTC history ordering is preserved.
  Old images are restored byte for byte; they are never regenerated by Undo.
- Exact matching now uses a linear prefix matcher instead of repeatedly comparing
  large common prefixes. It still rejects ambiguity after proving two matches;
  it does not claim an exhaustive count. Hint budgets affect hints only.
- Failed new-file writes use exclusively created private temporary files rather
  than public empty placeholders. Cleanup only removes the operation's own temp.
  Atomic replacement never deletes the original as a fallback.
- Explicit inbox journals retain the actual pending filename and exact original
  text. Legacy records still resolve their historical filename. A reused download
  filename cannot cause recovery to delete a different later package.
- Durable source commits do not create a redundant intermediate inbox file. The
  applying journal retains the response before game replacement; explicit imports
  retain their original file until confirmed commit/archive.
- History clear persists all replay receipts before deleting any journal. A
  first deletion with an uncertain result is reported as uncertain, even if no
  deletion was yet confirmed. Release failure after a confirmed clear is a
  committed warning. No clear operation changes the game or private records.
- Dispose initiates asynchronous release; Completion/CloseAsync drain admitted
  work. A blocked write cannot freeze a caller by making Dispose wait for it.
  Cancellation applies before durable admission; it is not a rollback mechanism.
- Metadata-only history projections do not expose mutable journals. Listing still
  reads existing journal files one at a time; this delivery does not invent an
  archive index, a new snapshot format or new branch/merge behaviour.
- Native uploads now use in-memory project snapshots.
  This supersedes the original derived directory publication design.
- Private JSON normalises equivalent numbers and JavaScript numeric object keys
  before no-op comparison. Source text is never normalised to force a match.
- Portable document path checks still apply to upload preparation.
  Never silently rename embedded paths or weaken exact matching.
- Production code has no native imports, UI dependency or executable JavaScript
  validator. The pinned loader/lexer is a browser runtime asset, not a validator
  that executes game/provider code on the host.

## Ownership, lifetime and boundary review

ProjectSession is the project transaction owner. Its relatively large orchestration
class keeps one admission state machine visible: prepare, commit, range recovery,
release and close. It delegates coherent domain work to the journal, metadata,
patch, authored and storage services. It is not a handwritten partial class or a
collection of arbitrary callbacks. Those services are ordinary library domain
services, not nested application implementation delegates; their composition and
borrowed-storage lifetime are explicit.

Use **one ProjectSession per project** in the application. Activity leases count
on that session; the filesystem writer lock does not coordinate activity counts
between unrelated sessions/processes. Keep a lease for a rejected-but-listening
activity until it genuinely ends. Starting an activity during a prepared history
operation is prohibited, as is history mutation while its session has activities.

IProjectStorage is borrowed and must remain pinned to its authorised project root.
The container UID is an additional sanity check, not a globally unique project
identifier: templates/clones may share it. Never adapt the old retargetable file
proxy by allowing an existing engine session to switch roots. Close/drain the old
session and compose a new one for another project.

Immutable DTOs own their collections/bytes. Required retained dependencies and
public input collections have runtime null guards in addition to nullable checks.
Public source/document services offer worker-based asynchronous preparation;
callers must also keep explicit synchronous parser/planner/query APIs off their UI
thread when supplying large input. History listing dispatches to a worker even if
a custom storage adapter completes synchronously. File enumeration and streaming
hashes check cancellation as they progress.

Expected hashes and cooperating writer leases protect admitted changes. They do
not establish an OS-wide compare-and-swap against hostile/noncooperating writers.
Reparse guards reject existing links and recheck paths before replacement; this
does not claim a fully adversarial directory-swap-proof filesystem sandbox.
Unsupported atomic replacement fails instead of silently using a weaker fallback.
Flush and process-crash recovery tests are not proof of power-loss durability on
every filesystem. Actual Linux/macOS semantics remain future verification.

StandaloneGamePublisher receives an explicitly authorised directory and a captured
source snapshot. The app still chooses that directory, protects working projects,
shell/settings paths and remembers user preferences. Publisher FIFO coordinates
one publisher instance, not every external process writing that directory.

## Integration restart

The subsequent independent workspace extension is implemented and reviewed in
the [workspace contract](workspace-contract.md). It adds ProjectWorkspace and
scoped open-project lifetimes, portable name/catalog policy, exact-byte staging,
non-overwriting publication and whole-directory rename/rollback. WorkspaceChecks
and WorkspaceFailureChecks retain the native filesystem invariants and add
failure, cancellation, changed-staging, ambiguous-name and stale-handle coverage.
The legacy native implementation and HTML presentation still run unchanged.
An additional 11-file native delta was captured during the workspace extension.
It includes the newer rejected-patch evidence DTO/log writer and acquisition
wiring/tests, plus UI/IDE changes. Preserve that exact received/validated input
evidence and its bounds during cutover; its logging storage remains app-owned,
not an extra engine history/archive. The integration map links its current guide.

No library reference was added to Avalonia or the root solution. No old JS engine,
bridge or tests were removed. No live project, history, settings or app binaries
were changed. Integration is a separate approved stage, not an unfinished hidden
part of this independent delivery.

During cutover, compose the pinned storage/session, private/metadata/export services
and retained game-agent policies in Avalonia. Consume typed results directly;
remove shell validation/import calls only after their callers move. The app now
prepares snapshots on demand without a post-commit export. It also owns the single final game reload after a range and real frame/source
checks before storage admission. Then remove obsolete generic file/history bridges
and develop native History beside Activities. Re-run the retained runtime/native
tests against that actual integration, including its failure presentation.

Cross-platform engine execution and WebView2/native portability are explicit
deferred investigations.
Verification for this delivery covers Windows only.


## Later hosted integration — 30 November 2026

The independent delivery above remains its historical baseline. The app now
composes the engine; see [native integration](../GameStudio.App/README.md). Post-audit V4A diagnostics map to
PatchHunkDto.SearchResponseLines, PatchDiagnosticDto.Hunk, V4aContextFeedback and
ContextFeedbackChecks (41 current-JS input/outcome calls, plus parser/atomic checks).
The original registers/vector files stay frozen. StorageProtocolChecks additionally
verify separate initial-reply/record bounds. The app owns acquisition, native
transport, covers, cancellation, activity leases and bounded diagnostic draining;
no UI callback was put inside an engine transaction.


## V4A upstream matching - 1 December 2026

The matching rules allow Codex upstream whitespace fallback, including removed lines and anchors,
first match at the strongest level, selected Unicode normalization and final-empty
retry.
Aider, guarded paths, canonical validation and atomic commits are unchanged.


## Full V4A alignment - 1 December 2026

The subsequent approved audit findings supersede the earlier exact-only/sequential
application description for V4A. V4aParser owns structural/implicit hunk parsing;
V4aFileUpdater calculates immutable original-file replacement spans and preserves
actual context rows while finalizing line endings. Aider remains unchanged.
Public context DTOs copy collections; environment metadata is explicitly separate
from routing.
