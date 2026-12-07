"""Create and verify a file inventory for a local dotnet publish directory."""

from __future__ import annotations

import argparse
import base64
import hashlib
import json
import sys
import zipfile
from pathlib import Path, PurePosixPath


class InventoryError(ValueError):
    pass


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def relative_files(root: Path) -> dict[str, bytes]:
    if not root.is_dir():
        raise InventoryError(f"Publish directory does not exist: {root}")
    result = {}
    for path in sorted(root.rglob("*")):
        if path.is_symlink():
            raise InventoryError(f"Symlink is not an inventoried regular file: {path}")
        if path.is_file():
            result[path.relative_to(root).as_posix()] = path.read_bytes()
    return result


def lock_packages(lockfiles: list[Path], packages_root: Path) -> dict[tuple[str, str], dict]:
    packages = {}
    for lockfile in lockfiles:
        data = json.loads(lockfile.read_text(encoding="utf-8"))
        for target, entries in data.get("dependencies", {}).items():
            if not target.startswith("net10.0"):
                continue
            for package_id, entry in entries.items():
                version = entry.get("resolved")
                content_hash = entry.get("contentHash")
                if not version or not content_hash:
                    continue
                key = (package_id.lower(), version.lower())
                package_dir = packages_root / package_id.lower() / version.lower()
                archives = sorted(package_dir.glob("*.nupkg"))
                if len(archives) != 1:
                    raise InventoryError(f"Expected one cached archive for {package_id}/{version}; found {len(archives)}")
                archive = archives[0]
                archive_bytes = archive.read_bytes()
                metadata_path = package_dir / ".nupkg.metadata"
                if not metadata_path.is_file():
                    raise InventoryError(f"NuGet package metadata is missing: {metadata_path}")
                nuget_content_hash = json.loads(metadata_path.read_text(encoding="utf-8")).get("contentHash")
                if nuget_content_hash != content_hash:
                    raise InventoryError(f"NuGet package content hash does not match lockfile: {package_id}/{version}")
                raw_hash_path = archive.with_suffix(archive.suffix + ".sha512")
                if not raw_hash_path.is_file():
                    raise InventoryError(f"NuGet raw archive SHA-512 sidecar is missing: {raw_hash_path}")
                raw_archive_sha512 = base64.b64encode(hashlib.sha512(archive_bytes).digest()).decode("ascii")
                if raw_archive_sha512 != raw_hash_path.read_text(encoding="ascii").strip():
                    raise InventoryError(f"NuGet raw archive SHA-512 sidecar does not match archive bytes: {package_id}/{version}")
                packages[key] = {
                    "id": package_id,
                    "version": version,
                    "lockedNuGetContentHashSha512Base64": content_hash,
                    "nugetPackageContentHashSha512Base64": nuget_content_hash,
                    "archiveSha256": sha256(archive_bytes),
                    "archiveSha512Base64": raw_archive_sha512,
                    "archivePath": str(archive),
                    "entries": archive,
                }
    return packages


def deps_assets(deps_path: Path) -> dict[str, list[tuple[str, str, str]]]:
    data = json.loads(deps_path.read_text(encoding="utf-8"))
    targets = data.get("targets", {})
    target_name = next((name for name in targets if "/linux-x64" in name), None)
    if target_name is None:
        raise InventoryError("The publish .deps.json has no linux-x64 target")
    result: dict[str, list[tuple[str, str, str]]] = {}
    for library, assets in targets[target_name].items():
        if library not in data.get("libraries", {}):
            continue
        metadata = data["libraries"][library]
        if metadata.get("type") != "package":
            continue
        package_id, version = library.rsplit("/", 1)
        for asset_kind in ("runtime", "native", "resources"):
            for asset_path in assets.get(asset_kind, {}):
                output_name = PurePosixPath(asset_path).name
                if asset_kind == "resources":
                    parts = PurePosixPath(asset_path).parts
                    culture = next((p for p in parts if p.lower() in {"en", "de", "fr", "es", "ja", "zh-hans", "zh-hant"}), None)
                    if culture:
                        output_name = f"{culture}/{output_name}"
                result.setdefault(output_name, []).append((package_id, version, asset_path))
    return result


def create_inventory(publish_dir: Path, deps_path: Path, lockfiles: list[Path], packages_root: Path,
                     source_revision: str, dotnet_sdk_version: str) -> dict:
    files = relative_files(publish_dir)
    package_data = lock_packages(lockfiles, packages_root)
    assets = deps_assets(deps_path)
    records = []
    for relative_path, content in files.items():
        candidates = []
        for package_id, version, archive_asset in assets.get(relative_path, []):
            package = package_data.get((package_id.lower(), version.lower()))
            if package is None:
                raise InventoryError(f"Publish dependency is absent from supplied lockfiles: {package_id}/{version}")
            with zipfile.ZipFile(package["entries"]) as archive:
                try:
                    archived_bytes = archive.read(archive_asset)
                except KeyError:
                    raise InventoryError(f"Asset missing in locked archive: {package_id}/{version}:{archive_asset}") from None
            if archived_bytes == content:
                candidates.append({
                    "packageId": package_id,
                    "version": version,
                    "archiveEntry": archive_asset,
                    "nugetContentHashSha512Base64": package["nugetPackageContentHashSha512Base64"],
                    "completePackageArchiveSha256": package["archiveSha256"],
                    "completePackageArchiveSha512Base64": package["archiveSha512Base64"],
                })
        if candidates:
            origin = {"kind": "nuget-package-asset", "matches": candidates}
        else:
            origin = {"kind": "project-publish-output"}
        records.append({"path": relative_path, "sizeBytes": len(content), "sha256": sha256(content), "origin": origin})
    return {
        "schemaVersion": 1,
        "artifact": {
            "rid": "linux-x64",
            "mode": "framework-dependent",
            "project": "src/MaiksB.Studio/MaiksB.Studio.csproj",
            "sourceRevision": source_revision,
            "dotnetSdkVersion": dotnet_sdk_version,
            "wholeArchiveSha256": None,
            "wholeArchiveSha256Note": "No archive is created by this local publish check; this is not the NuGet package archive hash.",
        },
        "files": records,
    }


def verify_inventory(publish_dir: Path, inventory_path: Path) -> None:
    expected = json.loads(inventory_path.read_text(encoding="utf-8"))
    actual_files = relative_files(publish_dir)
    expected_by_path = {record["path"]: record for record in expected.get("files", [])}
    if len(expected_by_path) != len(expected.get("files", [])):
        raise InventoryError("Inventory contains duplicate paths")
    unknown = sorted(set(actual_files) - set(expected_by_path))
    missing = sorted(set(expected_by_path) - set(actual_files))
    changed = sorted(path for path in set(actual_files) & set(expected_by_path)
                     if len(actual_files[path]) != expected_by_path[path]["sizeBytes"]
                     or sha256(actual_files[path]) != expected_by_path[path]["sha256"])
    if unknown or missing or changed:
        raise InventoryError(f"Inventory mismatch: unknown={unknown}, missing={missing}, changed={changed}")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    create = commands.add_parser("create")
    create.add_argument("--publish-dir", type=Path, required=True)
    create.add_argument("--deps", type=Path, required=True)
    create.add_argument("--lock", type=Path, action="append", required=True)
    create.add_argument("--packages-root", type=Path, required=True)
    create.add_argument("--source-revision", required=True)
    create.add_argument("--dotnet-sdk-version", required=True)
    create.add_argument("--output", type=Path, required=True)
    verify = commands.add_parser("verify")
    verify.add_argument("--publish-dir", type=Path, required=True)
    verify.add_argument("--inventory", type=Path, required=True)
    args = parser.parse_args()
    try:
        if args.command == "create":
            inventory = create_inventory(args.publish_dir, args.deps, args.lock, args.packages_root,
                                         args.source_revision, args.dotnet_sdk_version)
            args.output.write_text(json.dumps(inventory, indent=2, sort_keys=True) + "\n", encoding="utf-8")
            print(f"Inventoried {len(inventory['files'])} files: {args.output}")
        else:
            verify_inventory(args.publish_dir, args.inventory)
            print("Publish directory exactly matches the inventory")
        return 0
    except (InventoryError, OSError, json.JSONDecodeError, zipfile.BadZipFile) as error:
        print(f"publish inventory failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
