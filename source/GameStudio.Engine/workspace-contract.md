# Independent workspace operations

Implemented independently on 29 November 2026. That delivery included portable
workspace operations and regression tests. The later
hosted integration now composes those APIs
in Avalonia; the library itself remains independent of native controls.

The workspace root is explicitly authorised by the caller. It contains games/;
it need not contain index.html, agent configuration or an application executable.
Project names use one portable policy and case-insensitive uniqueness. Listing is
metadata-only and reports reserved staging, invalid entries and links separately.
Opening and creation fully validate the game without executing it. Creation copies
the supplied validated starter bytes exactly into game.html and state/base.html
before publication; no external-file picker/import UI
or new project/snapshot format is introduced.

Workspace management uses a cooperating workspace lock. Opened project handles
hold shared lifetime leases in retained coordination files outside the movable
project directory. Rename requires exclusive lifetime admission for source and
destination, so callers must close/drain those handles first. A workspace-opened
handle owns its ProjectSession and scoped storage; closed handles reject later
reads, saves and commits. Activity/browser/prompt orchestration stays with the app.
New mutation admission stops as soon as close starts. An admitted save can still
perform its verification reads while draining; after CloseAsync finishes, the old
storage cannot access a renamed/recreated folder at the same name.
The scope forwards streaming reads without materialising whole resources. Returned
streams retain their workspace use until disposed; close drains those handles as
well as admitted mutations. Nonstreaming adapters retain the read-only buffered
fallback. Missing and failed opens release their scope use.

Engine record, metadata, export and history writers associated with an opened
project must use that handle's storage. App-owned prompt files, watchers and other
writers outside IProjectStorage must be flushed/stopped by the application before
close/rename; the engine cannot track arbitrary OS writers.
Opening unrelated raw FileProjectStorage instances bypasses this workspace lifetime
contract; such owners must be drained by the integrating application. Do not run
the old native workspace manager and new workspace manager concurrently against
the same live root during cutover. Existing
per-project writer admission remains unchanged. Coordination files are not game
or history data and are not deleted on unlock.
The retained empty files are `.gamestudio-workspace.lock` and
`.gamestudio-project-<name-hash>.lock` beside games/. They intentionally live
outside the renamed directory. This is coordination metadata, not a new project,
history, snapshot or settings schema.

Creation stages under a reserved .new-game-* name and verifies content before the
final directory move. Cancellation is honoured before publication; after a move
is admitted, confirm its outcome rather than claim cancellation rolled it back.
Only positively owned creation files/empty directories may be cleaned. Unknown
contents and interrupted rename folders are retained and reported, never swept.
Cleanup compares both the staged game and HTML baseline against their verified
input hash before deleting either; changed or
unverified game content is retained even when the directory has no extra files.

Rename preserves the complete directory. Case-only rename uses reserved staging;
failure attempts a verified rollback when safe. Failure after a confirmed final
move is committed-with-warning. Uncertain/failed rollback retains recovery names.
RecoveryLocationsVerified distinguishes confirmed existing names from possible
locations which could not be inspected after an IO failure. A directory move never overwrites an existing destination. Neither operation
automatically opens a browser/tab or modifies remembered application settings.

## Public entry points

| API | Contract |
| --- | --- |
| `new ProjectWorkspace(authorisedRoot)` | Explicit workspace capability; no browser, server or settings dependency. Construction normalises the path; filesystem checks happen in the operations. |
| `ListAsync` | Metadata-only Projects plus OtherEntries. Staging, links, invalid/missing game entries and case-ambiguous names are not safe project-menu choices. IO failures are reported rather than fabricated metadata. |
| `CreateAsync(name, starterHtml, cancellation)` | Owns a copy of the supplied UTF-8 bytes, fully validates, stages, verifies and publishes. Existing directories/files and case aliases are not overwritten. It does not open a session/tab. |
| `OpenAsync(name, cancellation)` | Resolves actual casing, validates full container/modules, holds a shared lifetime lease, verifies source remained unchanged, returns WorkspaceProject. Partial opening is cleaned before its error returns. |
| `RenameAsync(name, destination, expectedSourceHash, cancellation)` | Requires closed/drained workspace handles. Optional hash protects the current game bytes, not an invented whole-project version. Moves the complete directory; no content rewrite. |
| `WorkspaceProject.Session` | Owned single-project engine session. The application reuses its existing open handle rather than creating duplicate sessions for a tab. |
| `WorkspaceProject.Storage` | Borrowed scoped capability for metadata/private records/exports associated with that handle. Do not retain it as a way to reopen a closed project. |
| `WorkspaceProject.CloseAsync` / `Completion` | Stop admission, drain source/history and admitted external storage, then release lifetime admission. Dispose starts the same close without blocking the caller. |

High-level operations dispatch filesystem/validation work off the caller's thread.
IWorkspaceStorage/IWorkspaceMutation/IWorkspaceLease are explicit adapter contracts
for authorised, pinned, cooperating storage; they are separate from IProjectStorage.
The low-level synchronous ProjectStorage factory is for composition on a worker,
not UI-thread inventory parsing. Supplied identity providers must be safe for worker
use and return fresh compact GUIDs for operation staging.

Create/Rename return WorkspaceMutationResultDto; exceptional post-admission outcomes
carry the same DTO in WorkspaceMutationException. Distinguish NotApplied,
Committed, CommittedWithWarning, RecoveryRequired and Unchanged. Never turn a
confirmed publication followed by a release/read failure into “nothing created”.
An OpenAsync failure is a separate read/lifetime failure: it cannot undo a
previous successful CreateAsync. The native UI must report those two steps honestly.

`.none`, `.new-game-*` and `.rename-*` are reserved names. Existing matching folders
are reported for inspection, not deleted or treated as ordinary projects. There
is no automatic sweep or recovery/rename of unfamiliar interrupted work. Retained
recovery names allow a deliberate operator decision rather than guessing intent.

## Verification and manual review

WorkspaceChecks and WorkspaceFailureChecks cover portable naming, exact bytes,
metadata-only discovery, excluded staging, file/case collisions, concurrent
creation, malformed game/module rejection, partial-open/release cleanup, ordinary
and case-only rename, expected source hash, complete directory preservation,
rollback and failed rollback, cancellation before publication, uncertain reads,
committed warnings, symlink guards and stale handles after a name is reused.
The full frozen starter/2D/3D games are also created/opened without byte changes or
invented history. Close tests deliberately block both a source commit and a private
save, prove immediate caller return, then verify drain and lifetime exclusion.

Failures are injected around real private-directory operations; no disk was filled
and no user project was edited. These tests distinguish confirmed outcomes from
unknown outcomes; they do not simulate actual power loss. Shared FileStream leases
were exercised across distinct workspace instances on Windows. Linux/macOS and
separate-process execution are not claimed by those instance tests.

Manual review: public inputs/retained dependencies reject null, DTOs own their
collections, capabilities are released on failure, primary and release errors are
retained together, and IO/logging/UI callbacks do not run inside the domain pipeline.
The lifetime adapter permits completion reads for admitted saves while rejecting
new mutations, preventing close from manufacturing a false private-save failure.
Operation-owned staging cleanup is confined, reparse-checked and nonrecursive;
unexpected data is retained. Explicitly confirmed permanent project deletion has
the separate contract below. Atomic directory moves do not fall back to copy/delete or overwrite.
The facade/domain services and file adapters have distinct responsibilities;
there are no handwritten partials or native/UI references.

Evidence and final commands are recorded in the [README](README.md) and
`avalonia/artifacts/check/workspace-engine-implementation-20261129/`.
The complete independent suite passes 2,367 checks in each configuration; the
whole-file practice check covers 141 C# files with no findings/incomplete files.

Windows verification is sufficient for this delivery. Linux/macOS filesystem
execution and native-browser portability remain explicit future TODOs. Cooperating
leases and path/reparse checks do not claim protection against arbitrary hostile
filesystem changes or power-loss durability on all filesystems.

## Guarded recycling — 4 December 2026

DeleteAsync(name, expectedSourceHash, expectedCheckpointCount, cancellation)
requires the target handles closed/drained, exclusive project/workspace admission,
matching source/count and a link-free confined tree. FileWorkspaceStorage accepts
an explicit IWorkspaceRecycleBin host capability; no provider means refusal.
Engine has no native imports or UI dependency. See [native adapters](../GameStudio.Platform/README.md).

DeletePermanentlyAsync has the same source/checkpoint/admission requirements, but
does not require or invoke a recycling provider. The native UI exposes it only
after a recycling failure and a new explicit permanent-delete confirmation. The
file adapter verifies the complete tree before removal and rechecks confinement
and reparses at each file/directory removal. This is deliberately destructive;
partial failure reports RecoveryRequired with remaining locations, not rollback.
Cancellation stops before admission; an admitted permanent removal drains without
mid-operation cancellation. No shared or neighbouring project files are included.


## Opening after an interrupted accepted save

ProjectSession performs normal staged History recovery before the workspace
returns an opened handle. Its verified recovered source identity is propagated
to WorkspaceProject.InitialSourceHash. A legitimate recovery update is therefore
not mistaken for a foreign edit between the workspace's initial and final reads.
Without recovery, the exact original-byte check remains. After recovery, the final
source must match the recovered History identity and is fully validated before
exposure. Foreign changes and failed recovery still reject opening and drain the
partial handle/scopes/leases. The accepted-save process-crash tests reopen through
this workspace API, not only through a raw ProjectSession.
