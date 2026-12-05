#!/usr/bin/env python3
"""Create a deterministic SPDX 2.3 inventory from NuGet lock files."""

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
    ROOT / "src/MaiksB.Studio/packages.lock.json",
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


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--packages", type=Path, required=True, help="NuGet global packages folder")
    parser.add_argument("--output", type=Path, required=True, help="SPDX JSON output file")
    args = parser.parse_args()

    nodes: dict[tuple[str, str], dict[str, object]] = {}
    edges: set[tuple[tuple[str, str], tuple[str, str]]] = set()
    projects: list[tuple[str, Path, set[tuple[str, str]]]] = []
    input_hash = hashlib.sha256()

    for lock_file in LOCK_FILES:
        raw = lock_file.read_bytes()
        input_hash.update(lock_file.relative_to(ROOT).as_posix().encode())
        input_hash.update(b"\0")
        input_hash.update(raw)
        lock = json.loads(raw)
        project_packages: set[tuple[str, str]] = set()
        for target, packages in sorted(lock["dependencies"].items()):
            for name, item in sorted(packages.items()):
                if "resolved" not in item:
                    continue
                version = item["resolved"]
                key = (name, version)
                project_packages.add(key)
                node = nodes.setdefault(key, {"hashes": set(), "targets": set()})
                node["targets"].add(target)
                content_hash = item.get("contentHash")
                if content_hash:
                    node["hashes"].add(content_hash)
                for dependency_name, dependency_version in item.get("dependencies", {}).items():
                    dependency_version = dependency_version.strip("[]() ").split(",")[0]
                    edges.add((key, (dependency_name, dependency_version)))
        project_name = lock_file.parent.name
        projects.append((project_name, lock_file.parent, project_packages))

    packages = []
    for (name, version), node in sorted(nodes.items(), key=lambda pair: (pair[0][0].lower(), pair[0][1])):
        folder = args.packages / name.lower() / version.lower()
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
            "comment": f"Project source: {project_path.relative_to(ROOT).as_posix()}",
        })
        relationships.append({"spdxElementId": "SPDXRef-DOCUMENT", "relationshipType": "DESCRIBES", "relatedSpdxElement": project_id})
        for key in sorted(project_packages):
            relationships.append({"spdxElementId": project_id, "relationshipType": "DEPENDS_ON", "relatedSpdxElement": spdx_id(*key)})
    for source, requested_target in sorted(edges):
        if source not in nodes:
            continue
        target = requested_target
        if target not in nodes:
            resolved_candidates = [key for key in nodes if key[0].lower() == requested_target[0].lower()]
            if len(resolved_candidates) == 1:
                target = resolved_candidates[0]
        if target in nodes:
            relationships.append({"spdxElementId": spdx_id(*source), "relationshipType": "DEPENDS_ON", "relatedSpdxElement": spdx_id(*target)})

    namespace_hash = input_hash.hexdigest()
    document = {
        "spdxVersion": "SPDX-2.3",
        "dataLicense": "CC0-1.0",
        "SPDXID": "SPDXRef-DOCUMENT",
        "name": "MaiksB-Studio-NuGet-SBOM",
        "documentNamespace": f"https://spdx.org/spdxdocs/maiksb-studio-{namespace_hash}",
        "creationInfo": {"creators": ["Tool: tools/create-sbom.py"], "created": "2026-12-05T00:00:00Z"},
        "packages": sorted(packages, key=lambda package: package["SPDXID"]),
        "relationships": sorted(relationships, key=lambda relation: (relation["spdxElementId"], relation["relationshipType"], relation["relatedSpdxElement"])),
    }
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(document, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(f"Wrote {args.output} with {len(nodes)} NuGet packages and {len(projects)} projects")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (FileNotFoundError, KeyError, ValueError, ET.ParseError) as error:
        print(f"SBOM generation failed: {error}", file=sys.stderr)
        raise SystemExit(1)
