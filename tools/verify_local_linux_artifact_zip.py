"""Read-only verifier for one local ZIP made from the verified Linux delivery tree."""

from __future__ import annotations

import argparse
import hashlib
import io
import json
import sys
import zipfile
from pathlib import Path, PurePosixPath

from .create_linux_artifact_sbom import ARTIFACT_PACKAGE_ID
from .publish_inventory import relative_files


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

    file_by_id = {item.get("SPDXID"): item for item in document.get("files", [])}
    if len(file_by_id) != len(document.get("files", [])):
        raise ArchiveBindingError("SPDX document has duplicate file identifiers")
    delivered_ids = [
        relation.get("relatedSpdxElement")
        for relation in document.get("relationships", [])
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


def verify_written_zip(archive_path: Path, delivery_dir: Path, spdx_path: Path) -> str:
    """Read an already-written ZIP and return SHA-256 of the exact archive bytes."""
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
    args = parser.parse_args(argv)
    try:
        digest = verify_written_zip(args.archive, args.delivery_dir, args.spdx)
    except ArchiveBindingError as error:
        print(f"Archive binding rejected: {error}", file=sys.stderr)
        return 2
    print(f"ZIP SHA-256: {digest}")
    print("ZIP files match SPDX delivery set and bytes.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
