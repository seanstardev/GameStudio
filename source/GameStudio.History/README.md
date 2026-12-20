# GameStudio.History — XML/VCDiff history

Portable netstandard2.0 history backend, integrated into GameStudio.Engine and the
production solution on 2 December 2026. ProjectSession remains the sole admission
owner. EngineHistoryStorage borrows its existing mutation lease; it never opens a
second competing writer. Folder authority superseded permanent cursor storage on
3 December.

## Build and test

From this checkout root:

```text
dotnet build source/GameStudio.History/GameStudio.History.csproj -c Release -p:RestoreLockedMode=true
dotnet run --project source/GameStudio.History/.Test/History.Tests.csproj -c Release -- artifacts/check/xml-history-offgrid-20261202
```

Tests create unique disposable workspaces under the supplied evidence directory.
Historical JSON conversion and the associated replay harness are preserved with
the December cutover backups. Use that archived code on a separate copy when
investigating pre-cutover data. Current XML records retain their original metadata.

## Operation-owned Data save plans

`HistorySession.PrepareCommit` returns a disposable `HistoryCommitPlan` owning its
borrowed History lease. It supplies a verified overview and pins the current
game, baseline, immediate predecessor, pending retries and retiring Redo.
Studio uses `Commit` for one awaited publication. `Stage` verifies durable preparation;
`Complete` retains the plan through publication. The admitting Engine owner must
hold its mutation admission until completion, then dispose the plan before its
mutation lease. It must not retain a request cancellation token in the borrowed
storage adapter after commit admission.

Seekable History inputs are read into one size-checked array, accepting short
reads and checking for early EOF or extra bytes. Non-seekable streams use a
bounded growing buffer. Where the plan already holds the expected bytes,
verification streams fresh file contents through one buffer per pass.
The publication proof pairs each private target buffer with its SHA-256.
It shares the operation's read-only record buffers and keeps separate copies
for the manifest and stage writes that cross the storage boundary. Only a
fresh, exact disk match at the same unchanged path returns the pinned array.
Both current and target checks can then reuse its checksum by reference.
Changed, moved or independently read buffers are hashed normally.
Publication hashes private source buffers with up to four workers for at
least four records totalling 8 MiB or more. Lease IO and manifest ordering
stay serial. Recovery checks the exact path first and searches alternate
locations only when needed for an interrupted transition.
Fresh source, manifest, stage, baseline/game and final destination checks remain
mandatory for the involved records.
Use one `HistoryWorkingSet` only within a single owner's exclusive project
admission. Invalidate it before replacing project state. Independent callers
without that ownership should omit it. Cold recovery reads the full layout.

## Responsibilities and API

- `HistoryChangeDto.Create` accepts already validated before/after bytes and metadata,
  constructs both directional deltas and verifies them before returning an immutable
  record. This library never parses an agent patch to modify game source.
- `HistoryXml.Write/Read` stores and validates one self-contained XML record.
  `ReadMetadata` stops after the first metadata element without decoding payloads.
  Supplied streams remain caller-owned. Payload arrays/collections are copied.
- VCDiff restore preallocates its known output length up to 8 MiB, avoiding
  repeated buffer growth on ordinary game images. Larger declarations grow lazily;
  decoded size limits, complete-patch consumption and both image identities remain
  mandatory. No binary codec or saved-history format changed.
- `HistorySession` borrows `IHistoryStorage`. `Initialize`, `Commit`, inclusive
  `UndoThrough/RedoThrough`, `ReadPosition`, `List`, `ReadOverview`, `ReadChange`, `ReadImages`,
  `ReadImagesFromBaseline`, `Recover`, and read-only `ConfirmTransition`
  run under one exclusive storage lease. Expensive synchronous work belongs off
  the UI thread. Disposing each operation releases its lease; the session does
  not own/dispose a caller's storage implementation.
- `HistoryFileStorage.Create` requires a new/empty directory and creates a marker.
  Opening an ordinary project directory is refused. Create and reopen take an
  explicit game identity; each IHistoryLease exposes its trusted GameId. The
  portable library does not parse HTML or add a metadata sidecar. This file adapter is for
  off-grid copies only; production must use the existing engine writer/admission
  boundary rather than create an independent competing writer.
- `ReadImages` reconstructs a selected record's before/after HTML on demand from
  the current verified game and surviving chain, without moving the
  cursor or writing files. The overlay can use `ReadChange.SourceText` directly
  and avoid reconstructing game images unless they are actually needed.

Metadata records original source format/version separately from XML schema and
binary codec/version. Unknown historical grammar remains `unknown`; authored
saves use `none`. The engine adapter uses the parser's actual accepted
format, never the current outgoing format preference. Agent identity is a snapshot,
including user-created IDs, name, URL and icon source where available.

## Files and XML envelope

```text
.offgrid-history                test-workspace marker
.gamestudio-engine.lock          exclusive filesystem lease
state/base.html                 exact original HTML bytes
state/transition.xml             temporary recovery evidence, absent after completion
state/stage.xml               temporary finalized record for pending publication
state/applied/<change-id>.xml          applied change records
state/redo/<change-id>.xml     available undone continuation
```

Each `HistoryChange schemaVersion="1"` contains:

1. Metadata: game/change/parent IDs, summary, kind/document key, original grammar,
   agent snapshot, operation/path/description/UID list, dates/state and before/after
   byte lengths + SHA-256. Unknown original creation dates remain absent.
2. `OriginalPatch`: exact UTF-8 bytes, Base64, one authoritative text copy for
   per-file overlay parsing and clipboard copying. CRLF, whitespace, markers,
   Unicode and CDATA terminators survive without XML newline normalization.
3. `LegacyExtras`: optional converted provenance encoded as UTF-8 JSON/Base64,
   preserving inbox fields and unknown legacy fields without retaining old full
   game images or the old duplicate patch/sourceText fields.
4. `Undo` and `Redo`: Base64 payloads, codec identity/version, byte length/hash.
   `vcdiff` uses RFC3284/SDCH checksum data; `literal` is reserved for empty-image
   transitions, which the upstream encoder cannot generate.

Base64 adds roughly one third to payload size. It is not arbitrary binary CDATA.
The head and Redo position derive from folders and record-owned parent/hash links.
There is no permanent cursor file; transient pending/stage evidence protects moves.
Hashes detect corruption; they are not authentication or a substitute for backups.

## Transaction and recovery

Commit stores a verified prepared record and finalized staged record, then publishes
a checksummed pending manifest pinning source/target layouts and old/new game hashes.
The planned layout is validated before game replacement. Destination copies are
verified before source paths are removed; the resulting graph/game are checked
before recovery evidence is deleted. The pending
record contains state metadata, not two full HTML copies. Cancellation is observed
before starting each durable operation; after pending publication the operation
finishes or retains explicit recoverable evidence rather than pretending rollback.

After restart `Recover` accepts only the pinned source/target files and game
identities. A game matching neither side is preserved with an explicit failure.
Recovery is idempotent. A range is fully preflighted before writes; each step has
its own pending transition, so an interruption preserves completed steps and a
recoverable current step. A prepared orphan left before pending publication is
not active history and may be retried only with the same record bytes.

A successfully committed new change after Undo deletes the abandoned Redo XML.
Rejected, duplicate, no-op and unadmitted changes preserve Redo exactly. Pending
recovery completes an admitted new branch and its deletions, even if interruption
occurs between deleting two old records. No permanent archive or clear boundary
exists. The original baseline is stored once, not once per change.
`ReadImagesFromBaseline` reconstructs surviving history without trusting the current
game; mutations still reject unexpected working bytes. The engine preserves semantic
replay receipts before deleting obsolete payloads; this library does not replace them.

## Safety and production boundary

Expected-current hashes, root confinement, link/junction rejection, exclusive
leases, bounded XML/Base64/output decoding, DTD prohibition, flushed temporary
files and atomic replacement protect the isolated file path. Recognizable leftover
atomic temporary files are ignored, not deleted or treated as committed records.
Windows file-system behaviour was exercised; Mac/Linux and actual power-loss
verification remain future work. Crash-stage fault tests are not a power-cut test.

The upstream decoder accepts some trailing padding while producing the exact
expected bytes. Source/result SHA-256 and payload identities remain authoritative;
we do not promise canonical rejection of every nonminimal VCDIFF encoding.

Production uses the engine adapter and native DTO mapping, retaining activity/admission,
semantic replay receipts and save acknowledgement ordering. Startup recovers only the
current state/transition.xml transaction. Old cursor/XML-baseline/folder migration
branches are removed from the production path. There is no ClearHistory API, clear floor, retained archive or
alternate history authority.
The file adapter remains restricted to marked isolated workspaces. Blocking async
adaptation runs on engine workers. Normal reads/mutations never silently recover
a running game frame.

[Dependency notices](ThirdParty/README.md).

## Optional checkpoint metadata preparation — 3 December 2026

HistoryMetadataDto now accepts immutable enrichment through WithCheckpointId.
The optional Metadata/checkpointId attribute is read by both full and header-only
readers and survives status rewrites. Existing public constructor signatures remain
unchanged. Unassigned records omit the attribute; normal production commits still
produce the existing representation. This is checkpoint metadata preparation;
checkpoint creation is separate from the implemented folder-authority cutover.

The previously deployed strict reader rejects this new attribute. Deploy and
restart with the compatible reader before any live enrichment; optional does not
mean older executables can read enriched files. Folder migration preserves record bytes.
Checkpoint identity must be assigned from the actual checkpoint migration, never
invented from a filename, timestamp or the compatibility probe identifier.

History.Tests includes optional-field roundtrips, original payload preservation,
exact reconstruction and status/reopen tests. Its --metadata-compat command accepts
a frozen previous GameStudio.History.dll and evidence directory to verify the
deployment constraint. --metadata-audit accepts the Workspace/games directory and an evidence
directory outside that tree. It reads live XML without source writes, preserves
observed originals and writes enriched probes only to isolated evidence. Its report
is a non-atomic observation while Studio runs, not a migration backup or a cutover
plan.


New native changes store original patch text once. No inbox filenames, raw-file
adoption or archive cleanup participates in current commits. Historical converted
extras remain opaque record provenance. ConfirmTransition checks an already
completed game/record/folder transition after an IO error without repairing or
deleting pending evidence. Incomplete work still requires startup recovery.

XML records and temporary recovery documents are structurally indented. Compact
canonical serialization remains the input to integrity/fingerprint calculations,
so presentation changes do not invalidate existing records. Original patch and
VCDiff payload bytes retain their existing Base64 encoding unchanged.


## Staged commit ownership

StageCommit performs the existing prepared-record/stage/transition writes and
read-only target-publication preflight without replacing game.html. The caller
must retain exclusive admission until Recover finishes publication. New HistoryStep
manifests and existing FolderPending manifests support startup recovery. Commit still
stages and publishes synchronously. StagedCommitChecks covers durable staging,
reopen/repeat recovery, the step schema, exact Undo/Redo and foreign-edit refusal;
full recovery fault-injection cases remain in the default test suite.
