"""Capture new native-source drift separately; never rewrite audit baseline files."""
import datetime
import difflib
import hashlib
import json
import os
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
AUDIT = ROOT / "artifacts/App/check/portable-engine-audit"


def current_path(name):
    # Audit identities and frozen snapshots deliberately keep their original names.
    for old, new in (("avalonia/", "source/GameStudio.App/"),
                     ("GameStudio.Core/", "source/GameStudio.Core/"),
                     ("studio/", "source/GameStudio.Content/Build/Shell/")):
        if name.startswith(old):
            return ROOT / (new + name[len(old):])
    raise RuntimeError("Unmapped audit source: " + name)


def main():
    known = {row["path"]: (row["sha256"], AUDIT / "baseline" / row["path"])
             for row in json.loads((AUDIT / "source-dispositions.json").read_text(encoding="utf-8"))}
    for manifest in sorted((AUDIT / "deltas").glob("*/delta.json")):
        for row in json.loads(manifest.read_text(encoding="utf-8"))["entries"]:
            known[row["path"]] = (row["currentSha256"], AUDIT / row["snapshot"])
    candidates = set(known)
    for directory, dirs, files in os.walk(ROOT / "source/GameStudio.App"):
        dirs[:] = [name for name in dirs if name not in ("artifacts", "bin", "obj", ".vs")]
        candidates.update("avalonia/" + (Path(directory) / name).relative_to(ROOT / "source/GameStudio.App").as_posix()
                          for name in files if name.endswith(".cs"))
    stamp = datetime.datetime.now(datetime.timezone.utc)
    folder = AUDIT / "deltas" / ("review-" + stamp.strftime("%Y%m%dT%H%M%S%fZ"))
    entries = []
    for name in sorted(candidates):
        current = current_path(name)
        if not current.is_file():
            raise RuntimeError("Missing audited source requires explicit review: " + name)
        content = current.read_bytes()
        digest = hashlib.sha256(content).hexdigest()
        previous, old = known.get(name, (None, None))
        if previous == digest:
            continue
        snapshot = folder / "files" / name
        snapshot.parent.mkdir(parents=True, exist_ok=True)
        snapshot.write_bytes(content)
        diff = folder / "diffs" / (name + ".diff")
        diff.parent.mkdir(parents=True, exist_ok=True)
        before = old.read_text(encoding="utf-8-sig").splitlines(keepends=True) if old else []
        after = content.decode("utf-8-sig").splitlines(keepends=True)
        diff.write_text("".join(difflib.unified_diff(before, after, fromfile=name + " previous", tofile=name + " current")), encoding="utf-8")
        entries.append({"path": name, "previousSha256": previous, "currentSha256": digest,
                        "snapshot": snapshot.relative_to(AUDIT).as_posix(), "diff": diff.relative_to(AUDIT).as_posix(),
                        "review": "Requires semantic review; capturing evidence is not approval or an engine migration."})
    if entries:
        (folder / "delta.json").write_text(json.dumps({"format": "gamestudio.project-engine.delta/v1",
            "capturedAtUtc": stamp.isoformat(), "entries": entries}, indent=2) + "\n", encoding="utf-8")
    print(str(folder.relative_to(ROOT)) + ": " + str(len(entries)) + " changed/new files captured.")


if __name__ == "__main__":
    main()
