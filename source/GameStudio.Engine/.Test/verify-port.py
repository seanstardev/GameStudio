"""Verify the independent port's audit links without modifying the frozen audit.

Run from any directory. This verifies traceability and file integrity, not semantic
equivalence: that still needs the C# suite, browser acceptance and manual review.
"""
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
ENGINE = ROOT / "source/GameStudio.Engine"
AUDIT = ROOT / "artifacts/App/check/portable-engine-audit"
OUTPUT = ROOT / "artifacts/App/check/portable-engine-implementation"

# One row per moved or split source responsibility. Retained platform/UI members
# remain explicit in the source audit and the integration map; a file-level row
# does not assert that every member of a mixed owner should move.
OWNERS = {
    "studio/apply-diagnostics.js": ("Diagnostic/OperationDiagnostics.cs", "DiagnosticChecks"),
    "studio/authored-data.js": ("Authoring/AuthoredDocumentStore.cs", "AuthoringChecks AuthoringParityChecks"),
    "studio/bundle.js": ("Container/ContainerCodec.cs", "ContainerChecks GoldenPlanChecks"),
    "studio/desktop-folder.js": ("Shared/Contract/Storage/IProjectStorage.cs", "DiskEngineChecks"),
    "studio/diff-history-store.js": ("History/ProjectSession.cs ../GameStudio.History/Session/HistorySession.cs", "HistoryChecks HistoryRangeChecks InboxChecks AuthoringParityChecks"),
    "studio/game-loader.js": ("Container/Runtime/loader.js", "ContainerChecks"),
    "studio/lexer-factory.js": ("Container/Runtime/loader.js", "ContainerChecks"),
    "studio/history-range.js": ("History/HistoryQuery.cs", "HistoryRangeChecks HistoryChecks"),
    "studio/main.js": ("History/ProjectSession.cs Storage/StorageProtocolSession.cs", "HistoryChecks StorageProtocolChecks"),
    "studio/module-plan.js": ("Validation/ModuleValidator.cs Container/Runtime/loader.js", "ContainerChecks GoldenModuleChecks"),
    "studio/module-validation.js": ("Validation/ModuleValidator.cs", "GoldenModuleChecks ContainerChecks"),
    "studio/return-contract.js": ("Patch/PatchParser.cs Candidate/ResponseRouter.cs", "RoutingChecks InboxChecks"),
    "studio/search-replace.js": ("Patch/AiderParser.cs Patch/TextPatcher.cs Patch/PatchPlanner.cs", "GoldenPatchChecks GoldenPlanChecks MatchingChecks"),
    "studio/source-export.js": ("Export/SourceExport.cs Export/SourceExportStore.cs", "ExportChecks WindowsFileChecks"),
    "studio/storage-session.js": ("Storage/StorageRequestPolicy.cs Storage/StorageProtocolSession.cs", "StorageProtocolChecks"),
    "studio/storage-store.js": ("Storage/PrivateRecordStore.cs Authoring/AuthoredDocumentStore.cs", "PrivateRecordChecks QuotaChecks DiskEngineChecks"),
    "studio/storage-values.js": ("Authoring/RecordValidation.cs Storage/StorageRequestPolicy.cs", "PrivateRecordChecks StorageProtocolChecks"),
    "studio/studio-panel.js": ("History/HistoryQuery.cs Shared/Dto/History/HistoryDetailDto.cs", "HistoryChecks HistoryRangeChecks"),
    "studio/v4a.js": ("Patch/V4aParser.cs Patch/TextPatcher.cs Patch/PatchPlanner.cs", "GoldenPatchChecks GoldenPlanChecks MatchingChecks"),
    "studio/workspace.js": ("Storage/StorageProtocolSession.cs Workspace/ProjectNamePolicy.cs", "StorageProtocolChecks WorkspaceChecks"),
    "avalonia/ActivityFeedback.cs": ("Shared/Dto/Diagnostic/PatchDiagnosticDto.cs Shared/Dto/Candidate/CandidateFaultDto.cs", "CandidateChecks"),
    "avalonia/BrowserView.cs": ("Patch/PatchPlanner.cs History/ProjectSession.cs", "CandidateChecks DiskEngineChecks"),
    "avalonia/DiffClipboardParser.cs": ("Candidate/ResponseRouter.cs", "RoutingChecks"),
    "avalonia/DiffImportSession.cs": ("Candidate/CandidatePolicy.cs", "CandidateChecks"),
    "avalonia/DiffValidationDto.cs": ("Shared/Dto/Diagnostic/PatchDiagnosticDto.cs", "GoldenPatchChecks"),
    "avalonia/GamePublisher.cs": ("Export/StandaloneGamePublisher.cs Storage/AtomicFileIO.cs", "PublicationChecks"),
    "avalonia/MainWindowView.cs": ("History/ProjectSession.cs", "HistoryChecks"),
    "avalonia/ProjectFilesProxy.cs": ("Storage/FileProjectStorage.cs History/ProjectSession.cs", "StorageChecks DiskEngineChecks LinkGuardChecks"),
    "avalonia/ProjectReadingGuide.cs": ("Export/SourceExport.cs", "ExportChecks"),
    "avalonia/ProjectRequestModel.cs": ("History/ProjectActivityLease.cs", "HistoryChecks"),
    "avalonia/ProjectSessionView.cs": ("Metadata/StudioMetadataStore.cs", "MetadataChecks"),
    "avalonia/ProjectSourceDto.cs": ("Shared/Dto/Export/ProjectSourceSnapshotDto.cs", "DiskEngineChecks PublicationChecks"),
    "avalonia/ProjectSourceExport.cs": ("Export/SourceExport.cs Export/SourceExportStore.cs", "ExportChecks WindowsFileChecks"),
    "avalonia/ProjectStudioState.cs": ("Metadata/StudioMetadataStore.cs", "MetadataChecks"),
    "avalonia/ProjectTransfer.cs": ("Export/SourceAttachmentFormatter.cs", "ExportChecks"),
    "avalonia/ProjectWorkspace.cs": ("Workspace/ProjectWorkspace.cs Workspace/FileWorkspaceStorage.cs Workspace/WorkspaceRenamer.cs", "WorkspaceChecks WorkspaceFailureChecks"),
    "avalonia/SourceContextCatalog.cs": ("Container/ContainerCodec.cs Export/SourceExport.cs", "ExportChecks ContainerChecks"),
    "avalonia/SourceInventoryCache.cs": ("Export/SourceExportStore.cs", "ExportChecks WindowsFileChecks"),
    "avalonia/SourcePreviewFile.cs": ("Shared/Dto/Export/SourceAttachmentDto.cs", "ExportChecks"),
    "avalonia/StudioBridge.cs": ("Candidate/ResponseRouter.cs History/ProjectSession.cs", "RoutingChecks HistoryChecks"),
}

TEST_OWNERS = {
    "apply-diagnostics.test.mjs": "DiagnosticChecks",
    "boundary.test.mjs": "ContainerChecks StorageChecks LinkGuardChecks",
    "coordinate-contract.test.mjs": "GoldenPatchChecks",
    "edit-diagnostics.test.mjs": "GoldenPatchChecks ContainerChecks",
    "embedded-authoring.test.mjs": "AuthoringChecks AuthoringParityChecks HistoryRangeChecks",
    "history-range.test.mjs": "HistoryRangeChecks HistoryChecks",
    "history.test.mjs": "HistoryChecks InboxChecks HistoryRangeChecks MetadataChecks",
    "module-contract.test.mjs": "GoldenModuleChecks ContainerChecks",
    "rescue-feedback.test.mjs": "GoldenPatchChecks MatchingChecks",
    "search-replace.test.mjs": "GoldenPatchChecks GoldenPlanChecks ContainerChecks",
    "source-export.test.mjs": "ExportChecks AuthoringChecks",
    "source-feedback.test.mjs": "GoldenPatchChecks",
    "storage.test.mjs": "PrivateRecordChecks StorageProtocolChecks QuotaChecks AuthoringChecks",
    "v4a.test.mjs": "GoldenPatchChecks GoldenPlanChecks ContainerChecks InboxChecks",
    "ActivityFeedbackTests.cs": "CandidateChecks",
    "bridge.test.cjs": "RoutingChecks StorageProtocolChecks",
    "EditWorkflowTests.cs": "ExportChecks InboxChecks RoutingChecks",
    "HandoffTests.cs": "LifetimeChecks DiskEngineChecks",
    "PersistentListeningTests.cs": "CandidateChecks RoutingChecks",
    "ProjectStudioStateTests.cs": "MetadataChecks",
    "PublishingTests.cs": "PublicationChecks",
    "SourceCachePublicationTests.cs": "WindowsFileChecks ExportChecks",
    "SourceExportTests.cs": "ExportChecks",
    "StorageTests.cs": "PrivateRecordChecks StorageChecks",
    "WorkspaceTests.cs": "WorkspaceChecks WorkspaceFailureChecks LinkGuardChecks DiskEngineChecks",
    "HistoryCacheTests.cs": "HistoryChecks PrivateRecordChecks",
}

COMMENT_OVERRIDES = {
    "PE-C0018": "CreateNew private temporaries replace File System Access placeholders; never delete an existing journal on failed write.",
    "PE-C0019": "Same placeholder correction as PE-C0018; owned temporary cleanup only.",
    "PE-C0042": "Typed pre-admission/recovery/committed-warning results replace JS exception-message queue policy; app still chooses activity presentation.",
    "PE-C0043": "Explicit prepare/commit separates host presentation from durable IO; no callback into UI/logging under admission.",
    "PE-C0044": "One final frame/reload belongs to future app orchestration after the whole range; engine never creates a frame.",
    "PE-C0056": "Shared reference is an explicit immutable input, replacing a JS build placeholder.",
    "PE-C0057": "Native file-by-file publisher writes export manifest last; corpus remains unavailable until full preparation succeeds. Browser-only publishing stays JS until cutover.",
    "PE-C0144": "PrivateRecordStore does not read/invalidate journals. Small-index optimisation is not claimed for legacy history files.",
    "PE-C0148": "Disposable cache is compared with newly derived authoritative bytes; cached paths never establish authority.",
}


def read(name):
    return json.loads((AUDIT / (name + "-dispositions.json")).read_text(encoding="utf-8"))


def checks(names):
    result = []
    for name in names.split():
        if name == "InboxChecks":
            # Disk inbox polling retired; current intake/staging spans Engine and App.
            result.extend([".Test/Check/Patch/CandidateChecks.cs", "../GameStudio.App/.Test/Check/Patch/StagedUpdateTests.cs",
                           "../GameStudio.App/.Test/NativeUi/Check/Patch/StagedUpdateChecks.cs"])
        else:
            match, = (ENGINE / ".Test/Check").glob("*/" + name + ".cs")
            result.append(match.relative_to(ENGINE).as_posix())
    for name in result:
        assert (ENGINE / name).is_file(), name
    return list(dict.fromkeys(result))


def owner(source):
    if source not in OWNERS:
        return {"ownership": "retained", "locations": [source], "coverage": []}
    locations, names = OWNERS[source]
    for location in locations.split():
        assert (ENGINE / location).is_file(), location
    return {"ownership": "engine portion moved; host/runtime portion retained where applicable",
            "locations": [(ENGINE / item).resolve().relative_to(ROOT).as_posix() for item in locations.split()],
            "coverage": checks(names)}


def main():
    sources, tests, methods, comments = [read(name) for name in ("source", "test", "method", "comment")]
    for row in sources:
        baseline = AUDIT / "baseline" / row["path"]
        assert hashlib.sha256(baseline.read_bytes()).hexdigest() == row["sha256"], row["path"]
    delta_count = 0
    for manifest in sorted((AUDIT / "deltas").glob("*/delta.json")):
        for row in json.loads(manifest.read_text(encoding="utf-8"))["entries"]:
            assert hashlib.sha256((AUDIT / row["snapshot"]).read_bytes()).hexdigest() == row["currentSha256"], row["path"]
            delta_count += 1
    registers = {
        "sources": [{"source": row["path"], "baselineSha256": row["sha256"], **owner(row["path"])} for row in sources],
        "tests": [], "methods": [], "comments": [],
    }
    for row in tests:
        names = TEST_OWNERS.get(Path(row["source"]).name)
        registers["tests"].append({"auditId": row["auditId"], "source": row["source"], "line": row["line"],
            "coverage": checks(names) if names else [],
            "retained": row["source"],
            "scope": "Engine invariants mapped; UI, transport, DOM and helper assertions stay with their original owner." if names
            else "Retained unchanged Core, host, instruction, browser or SDK test; no deletion authorised."})
    for row in methods:
        registers["methods"].append({"source": row["source"], "line": row["line"], "name": row["name"], **owner(row["source"])})
    for row in comments:
        detail = owner(row["source"])
        rationale = COMMENT_OVERRIDES.get(row["auditId"],
            "Preserve with the mapped engine responsibility; retain host/runtime-specific rationale in original owner."
            if row["source"] in OWNERS else "Retain with original owner; this port does not remove or rewrite it.")
        registers["comments"].append({"auditId": row["auditId"], "source": row["source"], "line": row["line"],
            "text": row["text"], "rationale": rationale, **detail})
    assert len(registers["sources"]) == 247 and len(registers["tests"]) == 1293
    assert len(registers["methods"]) == 1029 and len(registers["comments"]) == 184
    assert all(row["path"] in OWNERS for row in sources if row["test"] is False and row["disposition"] in
               {"Port", "Split", "Split and port", "Port and consolidate", "Split and port store", "Replace", "Split and port policy"})
    OUTPUT.mkdir(parents=True, exist_ok=True)
    (OUTPUT / "implementation-map.json").write_text(json.dumps(registers, indent=2) + "\n", encoding="utf-8")
    print("PASS frozen audit integrity; 247 source, 1293 test, 1029 method and 184 comment obligations linked.")
    print("PASS " + str(delta_count) + " separately retained native delta snapshots have their recorded hashes.")
    print("Links are traceability evidence; semantic coverage requires the independent suite and implementation review.")


if __name__ == "__main__":
    main()
