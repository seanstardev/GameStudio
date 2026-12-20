"""Check the actually restored independent dependency graph for native payloads."""
import json
import sys
from pathlib import Path
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[3]
ENGINE = ROOT / "source/GameStudio.Engine"


def main():
    path = Path(sys.argv[1]) if len(sys.argv) > 1 else ENGINE / "obj/project.assets.json"
    assets = json.loads(path.read_text(encoding="utf-8-sig"))
    assert set(assets["targets"]) in ({".NETStandard,Version=v2.0"}, {"netstandard2.0"})
    for identity in assets["libraries"]:
        assert identity.split("/")[0].lower() not in {"acornima", "fracturedjson"}, identity
    folders = [Path(name) for name in assets["packageFolders"]]
    graph = []
    for identity, library in assets["libraries"].items():
        if library["type"] == "project":
            assert identity.split("/")[0] in {"GameStudio.Core", "GameStudio.History"}, identity
            continue
        location = next(folder / library["path"] for folder in folders if (folder / library["path"]).is_dir())
        archive = next(location.glob("*.nupkg"))
        with zipfile.ZipFile(archive) as package:
            native = [name for name in package.namelist() if "/native/" in name.lower()
                      or name.lower().endswith((".so", ".dylib", ".exe"))]
            assert not native, (identity, native)
            spec = ET.fromstring(package.read(next(name for name in package.namelist() if name.endswith(".nuspec"))))
            metadata = next(node for node in spec if node.tag.rsplit("}", 1)[-1] == "metadata")
            license_nodes = [node for node in metadata if node.tag.rsplit("}", 1)[-1] in ("license", "licenseUrl")]
            assert license_nodes, identity
            graph.append({"package": identity, "nativePayloads": native,
                          "licenseMetadata": [{"kind": node.tag.rsplit("}", 1)[-1], "text": node.text} for node in license_nodes]})
    output = ROOT / "artifacts/App/check/portable-engine-implementation/package-assets.json"
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(graph, indent=2) + "\n", encoding="utf-8")
    print("PASS " + str(len(graph)) + " resolved packages: netstandard2.0 graph, licence metadata present, no native/executable payloads.")


if __name__ == "__main__":
    main()
