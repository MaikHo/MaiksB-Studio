"""Create local file-level SPDX evidence from a verified supported RID publish."""

from __future__ import annotations

import argparse
import base64
import hashlib
import json
import shutil
import sys
import unicodedata
import zipfile
from datetime import datetime
from pathlib import Path, PurePosixPath

from .publish_attachments import (
    AttachmentError,
    REQUIRED_ATTACHMENTS,
    verify_attachments,
)
from .publish_inventory import InventoryError, relative_files, verify_inventory


PROJECT_PATH = "src/MaiksB.Studio/MaiksB.Studio.csproj"
FRAMEWORK_TARGETS = {
    "linux-x64": ".NETCoreApp,Version=v10.0/linux-x64",
    "win-x64": ".NETCoreApp,Version=v10.0/win-x64",
    "osx-arm64": ".NETCoreApp,Version=v10.0/osx-arm64",
    "osx-x64": ".NETCoreApp,Version=v10.0/osx-x64",
}
ARTIFACT_PACKAGE_ID = "SPDXRef-Artifact"


class ArtifactSbomError(ValueError):
    """The verified publish, attachment tree, or package member mapping differs."""


def _sha1(data: bytes) -> str:
    return hashlib.sha1(data, usedforsecurity=False).hexdigest()


def _sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def _file_checksums(data: bytes) -> list[dict[str, str]]:
    return [
        {"algorithm": "SHA1", "checksumValue": _sha1(data)},
        {"algorithm": "SHA256", "checksumValue": _sha256(data)},
    ]


def _safe_relative(path: str, label: str) -> str:
    candidate = PurePosixPath(path)
    if (not path or candidate.is_absolute() or ".." in candidate.parts or
            "\\" in path or candidate.as_posix() != path):
        raise ArtifactSbomError(f"Invalid relative {label}")
    return path


def _id(prefix: str, value: str) -> str:
    return f"SPDXRef-{prefix}-{hashlib.sha256(value.encode('utf-8')).hexdigest()[:20]}"


def _file_element(spdx_id: str, file_name: str, data: bytes, comment: str) -> dict:
    return {
        "SPDXID": spdx_id,
        "fileName": f"./{file_name}",
        "checksums": _file_checksums(data),
        "licenseConcluded": "NOASSERTION",
        "licenseInfoInFiles": ["NOASSERTION"],
        "fileCopyrightText": "NOASSERTION",
        "fileComment": comment,
    }


def _relationship(source: str, kind: str, target: str) -> dict[str, str]:
    return {"spdxElementId": source, "relationshipType": kind, "relatedSpdxElement": target}


def _copy_tree(files: dict[str, bytes], target_root: Path) -> None:
    target_root.mkdir(exist_ok=False)
    try:
        for relative_path, content in sorted(files.items()):
            destination = target_root.joinpath(*PurePosixPath(relative_path).parts)
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_bytes(content)
    except OSError:
        shutil.rmtree(target_root, ignore_errors=True)
        raise


def _cleanup_failed_output(delivery_dir: Path, output_target: Path | None,
                           delivery_created: bool, output_write_started: bool) -> None:
    if delivery_created:
        shutil.rmtree(delivery_dir, ignore_errors=True)
    if output_write_started and output_target is not None:
        try:
            output_target.unlink(missing_ok=True)
        except OSError:
            pass


def _overlaps(left: Path, right: Path) -> bool:
    return left == right or left in right.parents or right in left.parents


def _validate_case_insensitive_delivery_paths(
    paths: set[str], platform_name: str, *, normalize_unicode: bool = False
) -> None:
    """Reject conservative case-insensitive collisions and file/directory prefixes."""
    folded: dict[tuple[str, ...], str] = {}
    for path in sorted(paths):
        key_parts = []
        for part in PurePosixPath(path).parts:
            if normalize_unicode:
                folded_part = unicodedata.normalize(
                    "NFD", unicodedata.normalize("NFD", part).casefold()
                )
            else:
                folded_part = part.casefold()
            key_parts.append(folded_part)
        key = tuple(key_parts)
        previous = folded.get(key)
        if previous is not None:
            raise ArtifactSbomError(
                f"{platform_name} delivery paths collide ignoring case: {previous!r} and {path!r}"
            )
        folded[key] = path

    for key, path in folded.items():
        for length in range(1, len(key)):
            parent = folded.get(key[:length])
            if parent is not None:
                raise ArtifactSbomError(
                    f"{platform_name} delivery file/directory prefix collision: {parent!r} and {path!r}"
                )


def _existing_directory(path: Path, label: str) -> Path:
    try:
        resolved = path.resolve(strict=True)
    except (OSError, RuntimeError) as error:
        raise ArtifactSbomError(f"{label} is unavailable") from error
    if not resolved.is_dir():
        raise ArtifactSbomError(f"{label} must be a directory")
    return resolved


def _validate_output_target(
    output_path: Path,
    publish_dir: Path,
    inventory_path: Path,
    source_root: Path,
    attachments_dir: Path,
    delivery_dir: Path,
    packages_root: Path,
) -> Path:
    """Validate the absent JSON target and all path boundaries before writing anything."""
    if not output_path.name or output_path.name in {".", ".."}:
        raise ArtifactSbomError("JSON output must name a file")
    try:
        if output_path.is_symlink() or output_path.exists():
            raise ArtifactSbomError("JSON output target must be a new file path")
        output_candidate = output_path.resolve(strict=False)
    except (OSError, RuntimeError) as error:
        raise ArtifactSbomError("JSON output target cannot be inspected") from error

    protected_dirs = (
        (publish_dir, "Publish input"),
        (source_root, "Trusted source checkout"),
        (attachments_dir, "Attachment input"),
        (packages_root, "Package cache input"),
    )
    resolved_dirs = [(_existing_directory(path, label), label) for path, label in protected_dirs]
    try:
        inventory_file = inventory_path.resolve(strict=True)
    except (OSError, RuntimeError) as error:
        raise ArtifactSbomError("Publish inventory is unavailable") from error
    if not inventory_file.is_file():
        raise ArtifactSbomError("Publish inventory must be a file")

    delivery_parent = _existing_directory(delivery_dir.parent, "Delivery parent")
    if delivery_dir.exists() or delivery_dir.is_symlink():
        raise ArtifactSbomError("Delivery directory must be a new path")
    delivery_target = delivery_parent / delivery_dir.name
    if _overlaps(delivery_target, inventory_file):
        raise ArtifactSbomError("Delivery directory overlaps the publish inventory")
    for protected_dir, _label in resolved_dirs:
        if _overlaps(delivery_target, protected_dir):
            raise ArtifactSbomError("Delivery directory overlaps an input directory")
        if output_candidate == protected_dir or protected_dir in output_candidate.parents:
            raise ArtifactSbomError("JSON output target overlaps an input directory")
    if output_candidate == inventory_file:
        raise ArtifactSbomError("JSON output target overlaps the publish inventory")
    if _overlaps(output_candidate, delivery_target):
        raise ArtifactSbomError("JSON output target overlaps the delivery directory")

    output_parent = _existing_directory(output_path.parent, "JSON output parent")
    output_target = output_parent / output_path.name
    if output_target == inventory_file or _overlaps(output_target, delivery_target):
        raise ArtifactSbomError("JSON output target overlaps an input or delivery path")
    if any(output_target == root or root in output_target.parents for root, _label in resolved_dirs):
        raise ArtifactSbomError("JSON output target overlaps an input directory")
    return output_target


def _load_and_validate_inputs(
    publish_dir: Path,
    inventory_path: Path,
    source_root: Path,
    attachments_dir: Path,
    delivery_dir: Path,
    packages_root: Path,
    expected_rid: str,
) -> tuple[dict, dict[str, bytes], dict[str, bytes], dict[str, bytes]]:
    if expected_rid not in FRAMEWORK_TARGETS:
        raise ArtifactSbomError("Unsupported artifact RID")
    delivery_parent = _existing_directory(delivery_dir.parent, "Delivery parent")
    if delivery_dir.exists() or delivery_dir.is_symlink():
        raise ArtifactSbomError("Delivery directory must be a new path")
    delivery_target = delivery_parent / delivery_dir.name
    try:
        inventory_file = inventory_path.resolve(strict=True)
    except (OSError, RuntimeError) as error:
        raise ArtifactSbomError("Publish inventory is unavailable") from error
    input_directories = (
        (publish_dir, "Publish input"),
        (attachments_dir, "Attachment input"),
        (source_root, "Trusted source checkout"),
        (packages_root, "Package cache input"),
    )
    for input_dir, label in input_directories:
        if _overlaps(delivery_target, _existing_directory(input_dir, label)):
            raise ArtifactSbomError("Delivery directory overlaps an input directory")
    if _overlaps(delivery_target, inventory_file):
        raise ArtifactSbomError("Delivery directory overlaps the publish inventory")

    try:
        inventory = json.loads(inventory_path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as error:
        raise ArtifactSbomError("Publish inventory cannot be read") from error

    artifact = inventory.get("artifact", {})
    if (inventory.get("schemaVersion") != 2 or artifact.get("rid") != expected_rid or
            artifact.get("runtimeTarget") != FRAMEWORK_TARGETS[expected_rid] or
            artifact.get("mode") != "framework-dependent" or artifact.get("project") != PROJECT_PATH):
        raise ArtifactSbomError(f"Inventory is not the expected framework-dependent {expected_rid} publish")

    verify_inventory(publish_dir, inventory_path)
    publish_files = relative_files(publish_dir)
    attachment_paths = relative_files(attachments_dir)
    if set(attachment_paths) != set(REQUIRED_ATTACHMENTS):
        raise ArtifactSbomError("Attachment staging contains missing or extra paths")
    verify_attachments(source_root, attachments_dir)

    collisions = sorted(set(publish_files) & set(attachment_paths))
    if collisions:
        raise ArtifactSbomError(f"Publish and attachment paths collide: {collisions}")
    combined = {**publish_files, **attachment_paths}
    if expected_rid in {"win-x64", "osx-arm64", "osx-x64"}:
        platform_name = "Windows" if expected_rid == "win-x64" else "macOS"
        _validate_case_insensitive_delivery_paths(
            set(combined), platform_name,
            normalize_unicode=expected_rid in {"osx-arm64", "osx-x64"},
        )

    inventory_paths = [record.get("path") for record in inventory.get("files", [])]
    if len(inventory_paths) != len(set(inventory_paths)):
        raise ArtifactSbomError("Inventory contains duplicate paths")
    if set(inventory_paths) != set(publish_files):
        raise ArtifactSbomError("Inventory file set differs from raw publish output")
    for path in inventory_paths:
        _safe_relative(path, "publish path")

    return inventory, publish_files, attachment_paths, combined


def _package_archive(packages_root: Path, package_id: str, version: str) -> Path:
    package_dir = packages_root / package_id.lower() / version.lower()
    archives = sorted(package_dir.glob("*.nupkg"))
    if len(archives) != 1:
        raise ArtifactSbomError(f"Expected one cached archive for {package_id}/{version}")
    return archives[0]


def _package_file_data(
    packages_root: Path,
    match: dict,
    package_cache: dict[tuple[str, str], tuple[dict, bytes, str]],
) -> tuple[dict, bytes]:
    package_id = match.get("packageId")
    version = match.get("version")
    entry = _safe_relative(match.get("archiveEntry", ""), "NuGet archive entry")
    if not isinstance(package_id, str) or not package_id or not isinstance(version, str) or not version:
        raise ArtifactSbomError("NuGet source identity is missing from inventory")
    content_hash = match.get("computedNuGetContentHashSha512Base64")
    if (not isinstance(content_hash, str) or not content_hash or
            content_hash != match.get("cacheMetadataContentHashSha512Base64")):
        raise ArtifactSbomError(f"NuGet content hash evidence differs for {package_id}/{version}")
    key = (package_id.lower(), version.lower())
    cached = package_cache.get(key)
    if cached is None:
        archive_path = _package_archive(packages_root, package_id, version)
        archive_bytes = archive_path.read_bytes()
        archive_sha256 = _sha256(archive_bytes)
        archive_sha512 = base64.b64encode(hashlib.sha512(archive_bytes).digest()).decode("ascii")
        if (archive_sha256 != match.get("completePackageArchiveSha256") or
                archive_sha512 != match.get("completePackageArchiveSha512Base64") or
                match.get("computedNuGetContentHashSha512Base64") !=
                match.get("cacheMetadataContentHashSha512Base64")):
            raise ArtifactSbomError(f"NuGet archive evidence changed for {package_id}/{version}")
        package = {
            "SPDXID": _id("NuGet", f"{package_id.lower()}@{version.lower()}"),
            "name": package_id,
            "versionInfo": version,
            "downloadLocation": "NOASSERTION",
            "filesAnalyzed": True,
            "licenseConcluded": "NOASSERTION",
            "licenseDeclared": "NOASSERTION",
            "copyrightText": "NOASSERTION",
            "checksums": [{"algorithm": "SHA256", "checksumValue": archive_sha256}],
            "externalRefs": [{
                "referenceCategory": "PACKAGE-MANAGER",
                "referenceType": "purl",
                "referenceLocator": f"pkg:nuget/{package_id}@{version}",
            }],
            "comment": (
                "Only archive members mapped to delivered runtime assets are listed below; "
                f"this is not a complete .nupkg file inventory or license analysis. "
                f"NuGet contentHash SHA-512 (base64), from the verified publish inventory: {content_hash}. "
                "The package SHA256 checksum above is over the complete raw .nupkg archive bytes."
            ),
        }
        cached = (package, archive_bytes, content_hash)
        package_cache[key] = cached
    package, _, cached_content_hash = cached
    if cached_content_hash != content_hash:
        raise ArtifactSbomError(f"Conflicting NuGet content hash evidence for {package_id}/{version}")
    archive_path = _package_archive(packages_root, package_id, version)
    try:
        with zipfile.ZipFile(archive_path) as archive:
            member_bytes = archive.read(entry)
    except (KeyError, OSError, zipfile.BadZipFile) as error:
        raise ArtifactSbomError(f"Selected NuGet archive member is unavailable: {package_id}/{version}") from error
    return package, member_bytes


def create_document(
    *,
    publish_dir: Path,
    inventory_path: Path,
    source_root: Path,
    attachments_dir: Path,
    delivery_dir: Path,
    packages_root: Path,
    artifact_sbom_tool_revision: str,
    created: str,
    expected_rid: str = "linux-x64",
) -> dict:
    try:
        timestamp = datetime.fromisoformat(created.replace("Z", "+00:00"))
        if timestamp.tzinfo is None:
            raise ValueError("Timestamp must include a timezone")
    except ValueError as error:
        raise ArtifactSbomError("created must be an ISO-8601 timestamp") from error

    inventory, publish_files, attachment_files, delivery_files = _load_and_validate_inputs(
        publish_dir, inventory_path, source_root, attachments_dir, delivery_dir, packages_root,
        expected_rid,
    )
    inventory_by_path = {record["path"]: record for record in inventory["files"]}
    files: list[dict] = []
    packages: dict[str, dict] = {}
    relationships = [_relationship("SPDXRef-DOCUMENT", "DESCRIBES", ARTIFACT_PACKAGE_ID)]
    package_cache: dict[tuple[str, str], tuple[dict, bytes, str]] = {}
    source_file_ids: dict[tuple[str, str, str], str] = {}

    artifact_package = {
        "SPDXID": ARTIFACT_PACKAGE_ID,
        "name": f"MaiksB-Studio-{expected_rid}-publish-with-required-attachments",
        "packageFileName": f"./MaiksB-Studio-{expected_rid}-delivery-directory",
        "downloadLocation": "NOASSERTION",
        "filesAnalyzed": True,
        "licenseConcluded": "NOASSERTION",
        "licenseDeclared": "NOASSERTION",
        "copyrightText": "NOASSERTION",
        "primaryPackagePurpose": "APPLICATION",
        "comment": f"Exact local framework-dependent {expected_rid} publish plus the verified attachment set; not a release archive or clearance.",
    }

    for path, content in sorted(delivery_files.items()):
        output_id = _id("DeliveredFile", path)
        if path in attachment_files:
            comment = "Delivered required attachment; exact-path bytes were checked against the trusted checkout. No license applicability conclusion."
        else:
            origin = inventory_by_path[path].get("origin", {})
            kind = origin.get("kind")
            if kind == "nuget-package-asset":
                matches = origin.get("matches", [])
                if not matches:
                    raise ArtifactSbomError(f"NuGet asset has no source mapping: {path}")
                comment = "Delivered file; exact package member mapping is represented by COPY_OF relationships."
                for match in matches:
                    package_id, member_bytes = _package_file_data(packages_root, match, package_cache)
                    if member_bytes != content:
                        raise ArtifactSbomError(
                            f"Delivered file does not byte-match selected NuGet member: {path}"
                        )
                    package_key = (match["packageId"].lower(), match["version"].lower())
                    package_element = package_cache[package_key][0]
                    packages[package_element["SPDXID"]] = package_element
                    member = _safe_relative(match["archiveEntry"], "NuGet archive entry")
                    member_key = (package_key[0], package_key[1], member)
                    source_id = source_file_ids.get(member_key)
                    if source_id is None:
                        source_id = _id("NuGetMember", "|".join(member_key))
                        source_file_ids[member_key] = source_id
                        files.append(_file_element(
                            source_id, member, member_bytes,
                            f"Internal member of {match['packageId']} {match['version']}; source-side package evidence, not part of the delivered file set.",
                        ))
                        relationships.append(_relationship(package_element["SPDXID"], "CONTAINS", source_id))
                    relationships.append(_relationship(output_id, "COPY_OF", source_id))
            else:
                allowed = {
                    "project-asset", "project-symbol", "project-documentation",
                    "host-dependency-metadata", "host-runtime-metadata",
                }
                if kind not in allowed:
                    raise ArtifactSbomError(f"Unrecognized publish origin classification for {path}")
                comment = f"Delivered project/host output classified by inventory as {kind}; no NuGet origin asserted."

        files.append(_file_element(output_id, path, content, comment))
        relationships.append(_relationship(ARTIFACT_PACKAGE_ID, "CONTAINS", output_id))

    packages[ARTIFACT_PACKAGE_ID] = artifact_package
    document = {
        "spdxVersion": "SPDX-2.3",
        "dataLicense": "CC0-1.0",
        "SPDXID": "SPDXRef-DOCUMENT",
        "name": f"MaiksB-Studio-{expected_rid}-artifact-file-evidence",
        "documentNamespace": f"https://spdx.org/spdxdocs/maiksb-studio-{expected_rid}-placeholder",
        "creationInfo": {
            "creators": ["Tool: tools/create_linux_artifact_sbom.py"],
            "created": created,
        },
        "packages": sorted(packages.values(), key=lambda item: item["SPDXID"]),
        "files": sorted(files, key=lambda item: item["SPDXID"]),
        "relationships": sorted(
            relationships,
            key=lambda item: (item["spdxElementId"], item["relationshipType"], item["relatedSpdxElement"]),
        ),
        "comment": (
            "Limited file-level evidence for one verified local delivery directory. "
            "The source NuGet package members are listed separately from delivered files. "
            "This does not resolve static native components, license applicability, or release readiness."
        ),
    }
    source_metadata = inventory["artifact"]
    document["comment"] += (
        f" Source revision {source_metadata['sourceRevision']}; inventory tool revision "
        f"{source_metadata['inventoryToolRevision']}; artifact SBOM tool revision {artifact_sbom_tool_revision}; "
        f".NET SDK {source_metadata['dotnetSdkVersion']}."
    )
    namespace_hash = _sha256(json.dumps(document, sort_keys=True, separators=(",", ":")).encode("utf-8"))
    document["documentNamespace"] = f"https://spdx.org/spdxdocs/maiksb-studio-{expected_rid}-artifact-{namespace_hash}"

    # All source inventory, attachment, archive, and member-byte checks finish before
    # the first delivery-tree side effect. A failed read-back is cleaned up best-effort.
    delivery_materialized = False
    try:
        _copy_tree(delivery_files, delivery_dir)
        delivery_materialized = True
        delivered_files = relative_files(delivery_dir)
        if delivered_files != delivery_files:
            raise ArtifactSbomError("Assembled delivery files differ from verified inputs")
    except (ArtifactSbomError, InventoryError, OSError):
        if delivery_materialized:
            shutil.rmtree(delivery_dir, ignore_errors=True)
        raise
    return document


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--publish-dir", type=Path, required=True)
    parser.add_argument("--inventory", type=Path, required=True)
    parser.add_argument("--source-root", type=Path, required=True)
    parser.add_argument("--attachments-dir", type=Path, required=True)
    parser.add_argument("--delivery-dir", type=Path, required=True)
    parser.add_argument("--packages-root", type=Path, required=True)
    parser.add_argument("--artifact-sbom-tool-revision", required=True)
    parser.add_argument("--rid", choices=tuple(FRAMEWORK_TARGETS), default="linux-x64",
                        help="Supported publish RID (default preserves the existing Linux CLI).")
    parser.add_argument("--created", required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args(argv)
    delivery_created = False
    output_write_started = False
    try:
        output_target = _validate_output_target(
            args.output, args.publish_dir, args.inventory, args.source_root,
            args.attachments_dir, args.delivery_dir, args.packages_root,
        )
        document = create_document(
            publish_dir=args.publish_dir,
            inventory_path=args.inventory,
            source_root=args.source_root,
            attachments_dir=args.attachments_dir,
            delivery_dir=args.delivery_dir,
            packages_root=args.packages_root,
            artifact_sbom_tool_revision=args.artifact_sbom_tool_revision,
            created=args.created,
            expected_rid=args.rid,
        )
        delivery_created = True
        output_write_started = True
        output_target.write_text(json.dumps(document, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    except (ArtifactSbomError, AttachmentError, zipfile.BadZipFile) as error:
        _cleanup_failed_output(
            args.delivery_dir, locals().get("output_target"), delivery_created, output_write_started
        )
        print(f"Artifact SPDX evidence failed: {error}", file=sys.stderr)
        return 1
    except InventoryError:
        _cleanup_failed_output(
            args.delivery_dir, locals().get("output_target"), delivery_created, output_write_started
        )
        print("Artifact SPDX evidence failed: publish inventory validation failed.", file=sys.stderr)
        return 1
    except OSError:
        _cleanup_failed_output(
            args.delivery_dir, locals().get("output_target"), delivery_created, output_write_started
        )
        print("Artifact SPDX evidence failed: a local file operation failed.", file=sys.stderr)
        return 1
    delivered = sum(1 for relation in document["relationships"]
                    if relation["spdxElementId"] == ARTIFACT_PACKAGE_ID and
                    relation["relationshipType"] == "CONTAINS")
    print(f"Wrote SPDX-2.3 file evidence for {delivered} delivered files.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
