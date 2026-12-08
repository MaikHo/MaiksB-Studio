"""Read-only verifier for a local test ZIP and its RID-bound SPDX delivery set."""

from __future__ import annotations

import argparse
import hashlib
import io
import json
import sys
import zipfile
from pathlib import Path, PurePosixPath

from .create_linux_artifact_sbom import (
    ARTIFACT_PACKAGE_ID,
    ArtifactSbomError,
    FRAMEWORK_TARGETS,
    PROJECT_PATH,
    _validate_case_insensitive_delivery_paths,
)
from .publish_inventory import INVENTORY_SCHEMA_VERSION, relative_files


REPOSITORY_ROOT = Path(__file__).resolve().parents[1]
EVIDENCE_PAIRS_PATH = Path("docs/evidence/issue-11-artifact-evidence-pairs.json")


class ArchiveBindingError(ValueError):
    """The local ZIP bytes, delivery directory, and SPDX delivery set disagree."""


def _safe_member_name(name: str) -> str:
    path = PurePosixPath(name)
    if (not name or path.is_absolute() or ".." in path.parts or "\\" in name or
            path.as_posix() != name or name.endswith("/")):
        raise ArchiveBindingError("Archive contains a non-canonical file name")
    return name


def _spdx_delivery_checksums(spdx_path: Path) -> dict[str, dict[str, str]]:
    try:
        document = json.loads(spdx_path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as error:
        raise ArchiveBindingError("SPDX document cannot be read") from error
    if not isinstance(document, dict):
        raise ArchiveBindingError("SPDX document has an invalid root value")

    file_records = document.get("files", [])
    relationships = document.get("relationships", [])
    if (not isinstance(file_records, list) or not all(isinstance(item, dict) for item in file_records) or
            not isinstance(relationships, list) or
            not all(isinstance(item, dict) for item in relationships)):
        raise ArchiveBindingError("SPDX file or relationship list is invalid")
    file_by_id = {item.get("SPDXID"): item for item in file_records}
    if len(file_by_id) != len(file_records):
        raise ArchiveBindingError("SPDX document has duplicate file identifiers")
    delivered_ids = [
        relation.get("relatedSpdxElement")
        for relation in relationships
        if relation.get("spdxElementId") == ARTIFACT_PACKAGE_ID
        and relation.get("relationshipType") == "CONTAINS"
    ]
    if not delivered_ids or len(delivered_ids) != len(set(delivered_ids)):
        raise ArchiveBindingError("SPDX delivery file set is empty or duplicated")

    result: dict[str, dict[str, str]] = {}
    for file_id in delivered_ids:
        item = file_by_id.get(file_id)
        if item is None:
            raise ArchiveBindingError("SPDX delivery relationship has no file record")
        file_name = item.get("fileName", "")
        if not isinstance(file_name, str) or not file_name.startswith("./"):
            raise ArchiveBindingError("SPDX delivery file name is not relative")
        relative = _safe_member_name(file_name[2:])
        if relative in result:
            raise ArchiveBindingError("SPDX delivery file paths are duplicated")
        checksums: dict[str, str] = {}
        for checksum in item.get("checksums", []):
            algorithm = checksum.get("algorithm")
            value = checksum.get("checksumValue")
            if algorithm in {"SHA1", "SHA256"} and isinstance(value, str):
                if algorithm in checksums:
                    raise ArchiveBindingError("SPDX delivery checksum is duplicated")
                checksums[algorithm] = value
        if set(checksums) != {"SHA1", "SHA256"}:
            raise ArchiveBindingError("SPDX delivery file lacks required checksums")
        result[relative] = checksums
    return result


def _validate_evidence_binding(
    expected_rid: str,
    inventory_path: Path,
    spdx_path: Path,
    *,
    repository_root: Path = REPOSITORY_ROOT,
) -> None:
    """Require the versioned RID pair and check its inventory-to-SPDX file hashes."""
    if expected_rid not in FRAMEWORK_TARGETS:
        raise ArchiveBindingError("Expected RID is not one of the four supported profiles")
    try:
        pairs_path = repository_root / EVIDENCE_PAIRS_PATH
        pair_document = json.loads(pairs_path.read_text(encoding="utf-8"))
        if not isinstance(pair_document, dict) or not isinstance(pair_document.get("pairs"), list):
            raise ArchiveBindingError("RID evidence pair manifest is invalid")
        pairs = pair_document["pairs"]
        if not all(isinstance(pair, dict) for pair in pairs):
            raise ArchiveBindingError("RID evidence pair entry is invalid")
        matches = [pair for pair in pairs if pair.get("rid") == expected_rid]
        all_rids = [pair.get("rid") for pair in pairs]
        if (pair_document.get("schemaVersion") != 1 or len(pairs) != len(FRAMEWORK_TARGETS) or
                set(all_rids) != set(FRAMEWORK_TARGETS) or len(matches) != 1):
            raise ArchiveBindingError("RID evidence pair is missing or ambiguous")
        pair = matches[0]
        inventory_relative = pair["inventory"]
        spdx_relative = pair["spdx"]
        if not isinstance(inventory_relative, str) or not isinstance(spdx_relative, str):
            raise ArchiveBindingError("RID evidence pair paths are invalid")
        _safe_member_name(inventory_relative)
        _safe_member_name(spdx_relative)
        inventory_paths = [entry.get("inventory") for entry in pairs]
        spdx_paths = [entry.get("spdx") for entry in pairs]
        if (len(set(inventory_paths)) != len(pairs) or len(set(spdx_paths)) != len(pairs)):
            raise ArchiveBindingError("RID evidence mapping reuses an inventory/SPDX pair")
        expected_inventory = (repository_root / inventory_relative).resolve(strict=True)
        expected_spdx = (repository_root / spdx_relative).resolve(strict=True)
        actual_inventory = inventory_path.resolve(strict=True)
        actual_spdx = spdx_path.resolve(strict=True)
        if actual_inventory != expected_inventory or actual_spdx != expected_spdx:
            raise ArchiveBindingError("Inventory and SPDX are not the versioned pair for the expected RID")
        inventory = json.loads(actual_inventory.read_text(encoding="utf-8"))
        document = json.loads(actual_spdx.read_text(encoding="utf-8"))
    except ArchiveBindingError:
        raise
    except (OSError, KeyError, TypeError, AttributeError, json.JSONDecodeError, RuntimeError) as error:
        raise ArchiveBindingError("Versioned RID evidence pair cannot be read") from error

    if not isinstance(inventory, dict) or not isinstance(document, dict):
        raise ArchiveBindingError("Inventory or SPDX evidence has an invalid root value")
    if inventory.get("schemaVersion") != INVENTORY_SCHEMA_VERSION:
        raise ArchiveBindingError("Inventory schema version is not supported")
    artifact = inventory.get("artifact", {})
    if not isinstance(artifact, dict):
        raise ArchiveBindingError("Inventory artifact identity is invalid")
    if (artifact.get("rid") != expected_rid or
            artifact.get("runtimeTarget") != FRAMEWORK_TARGETS[expected_rid] or
            artifact.get("mode") != "framework-dependent" or
            artifact.get("project") != PROJECT_PATH):
        raise ArchiveBindingError("Inventory identity does not match the expected RID profile")
    if document.get("name") != f"MaiksB-Studio-{expected_rid}-artifact-file-evidence":
        raise ArchiveBindingError("SPDX identity does not match the expected RID profile")

    inventory_records = inventory.get("files")
    if not isinstance(inventory_records, list):
        raise ArchiveBindingError("Inventory file list is unavailable")
    inventory_hashes: dict[str, str] = {}
    if not all(isinstance(record, dict) for record in inventory_records):
        raise ArchiveBindingError("Inventory file record is invalid")
    for record in inventory_records:
        relative = record.get("path")
        digest = record.get("sha256")
        if (not isinstance(relative, str) or not isinstance(digest, str) or
                relative in inventory_hashes):
            raise ArchiveBindingError("Inventory file records are invalid or duplicated")
        _safe_member_name(relative)
        inventory_hashes[relative] = digest

    spdx_files = _spdx_delivery_checksums(actual_spdx)
    if not inventory_hashes or not set(inventory_hashes).issubset(spdx_files):
        raise ArchiveBindingError("Inventory files are not contained in the paired SPDX delivery set")
    for relative, digest in inventory_hashes.items():
        if spdx_files[relative].get("SHA256") != digest:
            raise ArchiveBindingError("Inventory SHA-256 differs from the paired SPDX delivery file")


def _validate_target_paths(paths: set[str], rid: str) -> None:
    try:
        if rid == "win-x64":
            _validate_case_insensitive_delivery_paths(paths, "Windows")
        elif rid in {"osx-arm64", "osx-x64"}:
            _validate_case_insensitive_delivery_paths(paths, "macOS", normalize_unicode=True)
    except ArtifactSbomError as error:
        raise ArchiveBindingError(str(error)) from error


def verify_written_zip(
    archive_path: Path,
    delivery_dir: Path,
    spdx_path: Path,
    *,
    expected_rid: str | None = None,
    inventory_path: Path | None = None,
    repository_root: Path = REPOSITORY_ROOT,
) -> str:
    """Read an already-written ZIP and return SHA-256 of the exact archive bytes."""
    if expected_rid is None:
        # Keep the original three-argument Linux invocation compatible.
        expected_rid = "linux-x64"
        if inventory_path is not None:
            raise ArchiveBindingError("An inventory requires an explicit expected RID")
        try:
            document = json.loads(spdx_path.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError) as error:
            raise ArchiveBindingError("SPDX document cannot be read") from error
        if not isinstance(document, dict):
            raise ArchiveBindingError("SPDX document has an invalid root value")
        known_rid = next((rid for rid in FRAMEWORK_TARGETS
                          if document.get("name") == f"MaiksB-Studio-{rid}-artifact-file-evidence"), None)
        if known_rid is not None and known_rid != "linux-x64":
            raise ArchiveBindingError(
                "Legacy three-argument mode refuses a known non-Linux artifact identity"
            )
    else:
        if inventory_path is None:
            raise ArchiveBindingError("Explicit RID verification requires its paired inventory")
        _validate_evidence_binding(
            expected_rid, inventory_path, spdx_path, repository_root=repository_root
        )

    try:
        archive_bytes = archive_path.read_bytes()
    except OSError as error:
        raise ArchiveBindingError("Local test archive cannot be read") from error
    archive_sha256 = hashlib.sha256(archive_bytes).hexdigest()

    try:
        delivery_files = relative_files(delivery_dir)
    except (OSError, ValueError) as error:
        raise ArchiveBindingError("Verified delivery directory cannot be read") from error
    spdx_files = _spdx_delivery_checksums(spdx_path)
    if set(delivery_files) != set(spdx_files):
        raise ArchiveBindingError("Delivery directory and SPDX file sets differ")

    try:
        with zipfile.ZipFile(io.BytesIO(archive_bytes), "r") as archive:
            infos = archive.infolist()
            names = []
            for info in infos:
                original_name = info.orig_filename
                if original_name != info.filename:
                    raise ArchiveBindingError("Archive member name changed during ZIP filename normalization")
                if info.is_dir():
                    raise ArchiveBindingError("Archive contains directories, not only delivery files")
                names.append(_safe_member_name(original_name))
            if len(names) != len(set(names)):
                raise ArchiveBindingError("Archive contains duplicate file names")
            _validate_target_paths(set(names), expected_rid)
            if set(names) != set(spdx_files):
                raise ArchiveBindingError("Archive file set differs from SPDX delivery set")
            for name in names:
                archived = archive.read(name)
                delivered = delivery_files[name]
                if archived != delivered:
                    raise ArchiveBindingError("Archive member bytes differ from delivery file")
                checksums = spdx_files[name]
                if hashlib.sha1(delivered, usedforsecurity=False).hexdigest() != checksums["SHA1"]:
                    raise ArchiveBindingError("Delivery file differs from SPDX SHA1")
                if hashlib.sha256(delivered).hexdigest() != checksums["SHA256"]:
                    raise ArchiveBindingError("Delivery file differs from SPDX SHA256")
    except (OSError, zipfile.BadZipFile, RuntimeError) as error:
        raise ArchiveBindingError("Local test archive is not a readable ZIP") from error
    return archive_sha256


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, required=True)
    parser.add_argument("--delivery-dir", type=Path, required=True)
    parser.add_argument("--spdx", type=Path, required=True)
    parser.add_argument("--rid", choices=sorted(FRAMEWORK_TARGETS), help="Expected desktop RID")
    parser.add_argument("--inventory", type=Path, help="Publish inventory from the RID evidence pair")
    args = parser.parse_args(argv)
    try:
        digest = verify_written_zip(
            args.archive,
            args.delivery_dir,
            args.spdx,
            expected_rid=args.rid,
            inventory_path=args.inventory,
        )
    except ArchiveBindingError as error:
        print(f"Archive binding rejected: {error}", file=sys.stderr)
        return 2
    print(f"ZIP SHA-256: {digest}")
    print("ZIP files match SPDX delivery set and bytes.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
