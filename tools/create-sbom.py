#!/usr/bin/env python3
"""Create a deterministic SPDX inventory from locked NuGet restore graphs."""

from __future__ import annotations

import argparse
import base64
import hashlib
import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
LOCK_FILES = [
    ROOT / "src/MaiksB.Studio.Core/packages.lock.json",
    ROOT / "src/MaiksB.Studio.Infrastructure/packages.lock.json",
    ROOT / "src/MaiksB.Studio/packages.lock.json",
    ROOT / "src/MaiksB.Studio.Mcp/packages.lock.json",
    ROOT / "tests/MaiksB.Studio.Core.Tests/packages.lock.json",
    ROOT / "tests/MaiksB.Studio.Tests/packages.lock.json",
]
LICENSE_OVERRIDES = {
    ("Avalonia.Angle.Windows.Natives", "2.1.25547.20250602"): "BSD-3-Clause",
    ("xunit.abstractions", "2.0.3"): "Apache-2.0",
}


def spdx_id(name: str, version: str) -> str:
    safe = re.sub(r"[^A-Za-z0-9.-]+", "-", f"{name}-{version}").strip("-")
    return f"SPDXRef-Package-{safe}"


def license_expression(nuspec_path: Path, name: str, version: str) -> str:
    override = LICENSE_OVERRIDES.get((name, version))
    if override:
        return override
    root = ET.parse(nuspec_path).getroot()
    for element in root.iter():
        if element.tag.rsplit("}", 1)[-1] == "license":
            if element.attrib.get("type") == "expression" and element.text:
                return element.text.strip()
            if element.attrib.get("type") == "file" and element.text:
                text = (nuspec_path.parent / element.text.strip()).read_text(encoding="utf-8", errors="replace")
                if "Neither the name" in text and "endorse or promote" in text:
                    return "BSD-3-Clause"
                if "Permission is hereby granted" in text and "THE SOFTWARE IS PROVIDED" in text:
                    return "MIT"
    raise ValueError(f"No reviewed SPDX license mapping for {name} {version}")


def generate(packages_root: Path, output: Path, root: Path = ROOT, lock_files: list[Path] | None = None) -> None:
    if lock_files is None:
        lock_files = [root / "src/MaiksB.Studio.Core/packages.lock.json",
                      root / "src/MaiksB.Studio.Infrastructure/packages.lock.json",
                      root / "src/MaiksB.Studio/packages.lock.json",
                      root / "src/MaiksB.Studio.Mcp/packages.lock.json",
                      root / "tests/MaiksB.Studio.Core.Tests/packages.lock.json",
                      root / "tests/MaiksB.Studio.Tests/packages.lock.json"]
    nodes: dict[tuple[str, str], dict[str, object]] = {}
    edges: set[tuple[tuple[str, str], tuple[str, str], str]] = set()
    projects: list[tuple[str, Path, set[tuple[tuple[str, str], str]]]] = []
    input_hash = hashlib.sha256()

    for lock_file in lock_files:
        raw = lock_file.read_bytes()
        input_hash.update(lock_file.relative_to(root).as_posix().encode())
        input_hash.update(b"\0")
        input_hash.update(raw)
        lock = json.loads(raw)
        assets_path = lock_file.parent / "obj/project.assets.json"
        assets_raw = assets_path.read_bytes()
        assets = json.loads(assets_raw)
        project_name = lock_file.parent.name
        project_packages: set[tuple[tuple[str, str], str]] = set()
        direct_by_tfm = {tfm: set(framework.get("dependencies", {}))
                         for tfm, framework in assets["project"]["frameworks"].items()}
        for target, locked_packages in sorted(lock["dependencies"].items()):
            if target not in assets["targets"]:
                raise ValueError(f"Missing exact restore target {target} in {assets_path}")
            target_assets = assets["targets"][target]
            # NuGet lock files store the TFM graph once and RID-specific deltas separately.
            effective_locked = dict(lock["dependencies"].get(target.split("/", 1)[0], {}))
            effective_locked.update(locked_packages)
            resolved_for_target = {}
            for name, item in sorted(effective_locked.items()):
                if "resolved" not in item:
                    continue
                version = item["resolved"]
                key = (name, version)
                asset_key = next((candidate for candidate, data in target_assets.items()
                                  if data.get("type") == "package" and candidate.rsplit("/", 1)[0].lower() == name.lower()), None)
                if asset_key != f"{name}/{version}" and (asset_key is None or asset_key.rsplit("/", 1)[1] != version):
                    raise ValueError(f"Locked package {name}/{version} has no exact assets entry for {target}")
                resolved_for_target[name.lower()] = key
                node = nodes.setdefault(key, {"hashes": set(), "targets": set()})
                node["targets"].add(target)
                content_hash = item.get("contentHash")
                if content_hash:
                    node["hashes"].add(content_hash)
            tfm = target.split("/", 1)[0]
            for direct_name in direct_by_tfm.get(tfm, set()):
                direct = resolved_for_target.get(direct_name.lower())
                if direct is None:
                    raise ValueError(f"Direct dependency {direct_name} has no locked resolution for {target}")
                project_packages.add((direct, target))
            for package_key, package_data in sorted(target_assets.items()):
                if package_data.get("type") != "package":
                    continue
                source_name, source_version = package_key.rsplit("/", 1)
                source = resolved_for_target.get(source_name.lower())
                if source != (source_name, source_version):
                    raise ValueError(f"Asset package {package_key} has no matching locked resolution for {target}")
                for dep_name, dep_version in package_data.get("dependencies", {}).items():
                    dest = resolved_for_target.get(dep_name.lower())
                    if dest is None:
                        raise ValueError(f"Cannot map target-scoped edge {package_key} -> {dep_name}/{dep_version} in {target}")
                    edges.add((source, dest, target))
        projects.append((project_name, lock_file.parent, project_packages))

    packages = []
    for (name, version), node in sorted(nodes.items(), key=lambda pair: (pair[0][0].lower(), pair[0][1])):
        folder = packages_root / name.lower() / version.lower()
        nuspecs = sorted(folder.glob("*.nuspec"))
        if not nuspecs:
            raise FileNotFoundError(f"Missing NuGet nuspec for {name} {version}: {folder}")
        content_hashes = sorted(node["hashes"])
        checksums = []
        if content_hashes:
            checksums.append({"algorithm": "SHA512", "checksumValue": base64.b64decode(content_hashes[0]).hex()})
        purl = f"pkg:nuget/{name}@{version}"
        packages.append({
            "name": name,
            "SPDXID": spdx_id(name, version),
            "versionInfo": version,
            "downloadLocation": f"https://api.nuget.org/v3-flatcontainer/{name.lower()}/{version.lower()}/{name.lower()}.{version.lower()}.nupkg",
            "filesAnalyzed": False,
            "licenseConcluded": "NOASSERTION",
            "licenseDeclared": license_expression(nuspecs[0], name, version),
            "copyrightText": "NOASSERTION",
            "checksums": checksums,
            "externalRefs": [{"referenceCategory": "PACKAGE-MANAGER", "referenceType": "purl", "referenceLocator": purl}],
            "primaryPackagePurpose": "LIBRARY",
            "comment": "Resolved target frameworks: " + ", ".join(sorted(node["targets"])),
        })

    relationships = []
    for project_name, project_path, project_packages in projects:
        project_id = spdx_id(project_name, "0.1.0")
        packages.append({
            "name": project_name,
            "SPDXID": project_id,
            "versionInfo": "0.1.0",
            "downloadLocation": "NOASSERTION",
            "filesAnalyzed": False,
            "licenseConcluded": "NOASSERTION",
            "licenseDeclared": "MIT",
            "copyrightText": "NOASSERTION",
            "primaryPackagePurpose": "APPLICATION",
            "comment": f"Project source: {project_path.relative_to(root).as_posix()}",
        })
        relationships.append({"spdxElementId": "SPDXRef-DOCUMENT", "relationshipType": "DESCRIBES", "relatedSpdxElement": project_id})
        for key, target in sorted(project_packages):
            relationships.append({"spdxElementId": project_id, "relationshipType": "DEPENDS_ON", "relatedSpdxElement": spdx_id(*key), "comment": f"Resolved for {target}"})
    for source, target_package, target in sorted(edges):
        relationships.append({"spdxElementId": spdx_id(*source), "relationshipType": "DEPENDS_ON", "relatedSpdxElement": spdx_id(*target_package), "comment": f"Resolved for {target}"})

    namespace_hash = input_hash.hexdigest()
    document = {
        "spdxVersion": "SPDX-2.3",
        "dataLicense": "CC0-1.0",
        "SPDXID": "SPDXRef-DOCUMENT",
        "name": "MaiksB-Studio-NuGet-SBOM",
        "documentNamespace": f"https://spdx.org/spdxdocs/maiksb-studio-{namespace_hash}",
        "creationInfo": {"creators": ["Tool: tools/create-sbom.py"], "created": "2026-12-05T00:00:00Z"},
        "packages": sorted(packages, key=lambda package: package["SPDXID"]),
        "relationships": sorted(relationships, key=lambda relation: (relation["spdxElementId"], relation["relationshipType"], relation["relatedSpdxElement"], relation.get("comment", ""))),
    }
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(document, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(f"Wrote {output} with {len(nodes)} NuGet packages and {len(projects)} projects")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--packages", type=Path, required=True, help="NuGet global packages folder")
    parser.add_argument("--output", type=Path, required=True, help="SPDX JSON output file")
    args = parser.parse_args()
    generate(args.packages, args.output)
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (FileNotFoundError, KeyError, ValueError, ET.ParseError) as error:
        print(f"SBOM generation failed: {error}", file=sys.stderr)
        raise SystemExit(1)
