"""Create and verify a strict file inventory for supported local framework-dependent publishes."""

from __future__ import annotations

import argparse
import base64
import hashlib
import json
import os
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path, PurePosixPath
from typing import Callable


EXPECTED_PROJECT_ASSETS = {
    "MaiksB.Studio.dll",
    "MaiksB.Studio.Core.dll",
    "MaiksB.Studio.Infrastructure.dll",
    "en/MaiksB.Studio.resources.dll",
}
EXPECTED_PROJECT_SIDE_OUTPUTS = {
    "MaiksB.Studio.pdb": {"kind": "project-symbol", "assembly": "MaiksB.Studio.dll"},
    "MaiksB.Studio.xml": {"kind": "project-documentation", "assembly": "MaiksB.Studio.dll"},
    "MaiksB.Studio.Core.pdb": {"kind": "project-symbol", "assembly": "MaiksB.Studio.Core.dll"},
    "MaiksB.Studio.Core.xml": {"kind": "project-documentation", "assembly": "MaiksB.Studio.Core.dll"},
    "MaiksB.Studio.Infrastructure.pdb": {"kind": "project-symbol", "assembly": "MaiksB.Studio.Infrastructure.dll"},
    "MaiksB.Studio.Infrastructure.xml": {"kind": "project-documentation", "assembly": "MaiksB.Studio.Infrastructure.dll"},
    "MaiksB.Studio.deps.json": {"kind": "host-dependency-metadata"},
    "MaiksB.Studio.runtimeconfig.json": {"kind": "host-runtime-metadata"},
}
SUPPORTED_RIDS = ("linux-x64", "win-x64", "osx-arm64", "osx-x64")
EXPECTED_TFM = ".NETCoreApp,Version=v10.0"
INVENTORY_SCHEMA_VERSION = 2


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


def nuget_reader_hashes(archives: list[Path]) -> dict[str, str]:
    dotnet = os.environ.get("DOTNET") or os.environ.get("DOTNET_HOST_PATH") or shutil.which("dotnet")
    if not dotnet:
        raise InventoryError("dotnet was not found; set DOTNET to the .NET 10 SDK host")
    helper = Path(__file__).with_name("nuget-content-hash") / "NuGetContentHash.csproj"
    command = [dotnet, "run", "--project", str(helper), "--configuration", "Release", "--no-launch-profile", "--", *map(str, archives)]
    completed = subprocess.run(command, check=False, capture_output=True, text=True)
    if completed.returncode:
        raise InventoryError(f"NuGet SDK content-hash reader failed: {completed.stderr.strip() or completed.stdout.strip()}")
    marker = next((line.removeprefix("NUGET_HASHES:") for line in reversed(completed.stdout.splitlines())
                   if line.startswith("NUGET_HASHES:")), None)
    if marker is None:
        raise InventoryError("NuGet SDK content-hash reader returned no result")
    try:
        values = json.loads(marker)
    except json.JSONDecodeError as error:
        raise InventoryError("NuGet SDK content-hash reader returned invalid JSON") from error
    return {str(Path(item["archive"]).resolve()): item["contentHash"] for item in values}


def check_sdk_version(expected: str) -> None:
    dotnet = os.environ.get("DOTNET") or os.environ.get("DOTNET_HOST_PATH") or shutil.which("dotnet")
    if not dotnet:
        raise InventoryError("dotnet was not found; set DOTNET to the .NET 10 SDK host")
    completed = subprocess.run([dotnet, "--version"], check=False, capture_output=True, text=True)
    if completed.returncode or completed.stdout.strip() != expected:
        raise InventoryError(f".NET SDK version mismatch: expected {expected}, got {completed.stdout.strip() or completed.stderr.strip()}")


def lock_packages(lockfiles: list[Path]) -> dict[tuple[str, str], dict]:
    locked: dict[tuple[str, str], dict] = {}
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
                if key in locked and locked[key]["lockedContentHash"] != content_hash:
                    raise InventoryError(f"Conflicting lock hashes for {package_id}/{version}")
                locked[key] = {"id": package_id, "version": version, "lockedContentHash": content_hash}

    return locked


def load_package_data(locked: dict[tuple[str, str], dict], packages_root: Path,
                      required: set[tuple[str, str]],
                      content_hash_provider: Callable[[list[Path]], dict[str, str]]) -> dict[tuple[str, str], dict]:
    package_data = {}
    archives = []
    for key in sorted(required):
        item = locked.get(key)
        if item is None:
            raise InventoryError(f"Selected publish asset is missing from the supplied lockfiles: {key[0]}/{key[1]}")
        package_dir = packages_root / item["id"].lower() / item["version"].lower()
        matches = sorted(package_dir.glob("*.nupkg"))
        if len(matches) != 1:
            raise InventoryError(f"Expected one cached archive for {item['id']}/{item['version']}; found {len(matches)}")
        archive = matches[0]
        archives.append(archive)
        package_data[key] = {**item, "archive": archive}

    computed_hashes = content_hash_provider(archives)
    for key, item in package_data.items():
        archive = item["archive"]
        archive_bytes = archive.read_bytes()
        computed_hash = computed_hashes.get(str(archive.resolve()))
        if not computed_hash:
            raise InventoryError(f"NuGet SDK content-hash reader omitted {item['id']}/{item['version']}")
        if computed_hash != item["lockedContentHash"]:
            raise InventoryError(f"Computed NuGet content hash does not match lockfile: {item['id']}/{item['version']}")

        metadata_path = archive.parent / ".nupkg.metadata"
        if not metadata_path.is_file():
            raise InventoryError(f"NuGet package metadata is missing: {item['id']}/{item['version']}")
        metadata_hash = json.loads(metadata_path.read_text(encoding="utf-8")).get("contentHash")
        if metadata_hash != computed_hash:
            raise InventoryError(f"NuGet cache metadata content hash differs from computed hash: {item['id']}/{item['version']}")

        raw_hash_path = archive.with_suffix(archive.suffix + ".sha512")
        if not raw_hash_path.is_file():
            raise InventoryError(f"NuGet raw archive SHA-512 sidecar is missing: {item['id']}/{item['version']}")
        raw_archive_sha512 = base64.b64encode(hashlib.sha512(archive_bytes).digest()).decode("ascii")
        if raw_archive_sha512 != raw_hash_path.read_text(encoding="ascii").strip():
            raise InventoryError(f"NuGet raw archive SHA-512 sidecar does not match archive bytes: {item['id']}/{item['version']}")
        package_data[key] = {
            **item,
            "computedContentHash": computed_hash,
            "cacheMetadataContentHash": metadata_hash,
            "archiveSha256": sha256(archive_bytes),
            "archiveSha512": raw_archive_sha512,
        }
    return package_data


def output_path(asset_path: str, asset_kind: str, metadata: dict) -> str:
    asset = PurePosixPath(asset_path)
    if asset.is_absolute() or ".." in asset.parts:
        raise InventoryError(f"Unsafe asset path in .deps.json: {asset_path}")
    if asset_kind == "resources":
        locale = metadata.get("locale")
        if not locale:
            locale = asset.parent.name
        if not locale:
            raise InventoryError(f"Resource asset has no locale: {asset_path}")
        return f"{locale}/{asset.name}"
    return asset.name


def deps_expected_files(deps_path: Path, package_data: dict, rid: str = "linux-x64") -> tuple[dict, dict, str]:
    data = json.loads(deps_path.read_text(encoding="utf-8"))
    target_name = data.get("runtimeTarget", {}).get("name", "")
    if rid not in SUPPORTED_RIDS:
        raise InventoryError(f"Unsupported RID: {rid}")
    expected_target = f"{EXPECTED_TFM}/{rid}"
    if target_name != expected_target:
        raise InventoryError(f"Expected the exact {expected_target} runtime target, found {target_name or 'none'}")
    targets = data.get("targets", {})
    target = targets.get(target_name)
    if target is None:
        raise InventoryError(f"Selected RID target is missing from .deps.json: {target_name}")
    libraries = data.get("libraries", {})
    package_assets: dict[str, list[dict]] = {}
    project_assets: dict[str, dict] = {}

    for library, assets in target.items():
        library_meta = libraries.get(library, {})
        kind = library_meta.get("type")
        if kind not in {"package", "project"}:
            raise InventoryError(f"Unrecognized library type in selected .deps.json target: {library} ({kind})")
        for asset_kind in ("runtime", "native", "resources"):
            for archive_asset, metadata in assets.get(asset_kind, {}).items():
                destination = output_path(archive_asset, asset_kind, metadata)
                record = {"library": library, "archiveEntry": archive_asset, "assetKind": asset_kind}
                if kind == "package":
                    package_id, version = library.rsplit("/", 1)
                    if (package_id.lower(), version.lower()) not in package_data:
                        raise InventoryError(f"Selected package asset is not present in supplied lockfiles: {library}")
                    package_assets.setdefault(destination, []).append(record)
                else:
                    project_assets[destination] = {"kind": "project-asset", "library": library,
                                                   "assetKind": asset_kind, "archiveEntry": archive_asset}
        for runtime_asset, runtime_meta in assets.get("runtimeTargets", {}).items():
            asset_rid = runtime_meta.get("rid", "")
            runtime_kind = runtime_meta.get("assetType", "runtime")
            if asset_rid != rid or runtime_kind not in {"runtime", "native", "resources"}:
                continue
            runtime_destination = output_path(runtime_asset, runtime_kind, runtime_meta)
            record = {"library": library, "archiveEntry": runtime_asset, "assetKind": runtime_kind}
            if kind == "package":
                package_id, version = library.rsplit("/", 1)
                if (package_id.lower(), version.lower()) not in package_data:
                    raise InventoryError(f"Selected runtime package asset is not locked: {library}")
                package_assets.setdefault(runtime_destination, []).append(record)
            else:
                project_assets[runtime_destination] = {"kind": "project-asset", "library": library,
                                                       "assetKind": runtime_kind, "archiveEntry": runtime_asset}

    if set(project_assets) != EXPECTED_PROJECT_ASSETS:
        raise InventoryError(f"Project assets differ from the explicit publish contract: "
                             f"missing={sorted(EXPECTED_PROJECT_ASSETS - set(project_assets))}; "
                             f"unexpected={sorted(set(project_assets) - EXPECTED_PROJECT_ASSETS)}")
    project_assets.update(EXPECTED_PROJECT_SIDE_OUTPUTS)

    collisions = sorted(set(package_assets) & set(project_assets))
    if collisions:
        raise InventoryError(f"Package and project output paths collide: {collisions}")
    return package_assets, project_assets, target_name


def create_inventory(publish_dir: Path, deps_path: Path, lockfiles: list[Path], packages_root: Path,
                     source_revision: str, inventory_tool_revision: str, dotnet_sdk_version: str,
                     content_hash_provider: Callable[[list[Path]], dict[str, str]] | None = None,
                     rid: str = "linux-x64") -> dict:
    if rid not in SUPPORTED_RIDS:
        raise InventoryError(f"Unsupported RID: {rid}")
    files = relative_files(publish_dir)
    if content_hash_provider is None:
        check_sdk_version(dotnet_sdk_version)
        content_hash_provider = nuget_reader_hashes
    locked_packages = lock_packages(lockfiles)
    package_assets, project_assets, target_name = deps_expected_files(deps_path, locked_packages, rid)
    expected_paths = set(package_assets) | set(project_assets)
    missing = sorted(expected_paths - set(files))
    unknown = sorted(set(files) - expected_paths)
    if missing or unknown:
        missing_package = sorted(set(package_assets) - set(files))
        missing_project = sorted(set(project_assets) - set(files))
        raise InventoryError(f"Publish file set mismatch: missing package assets={missing_package}; "
                             f"missing project outputs={missing_project}; unknown output files={unknown}")

    selected_packages = set()
    for assets in package_assets.values():
        for asset in assets:
            package_id, version = asset["library"].rsplit("/", 1)
            selected_packages.add((package_id.lower(), version.lower()))
    package_data = load_package_data(locked_packages, packages_root, selected_packages, content_hash_provider)

    records = []
    for relative_path in sorted(expected_paths):
        content = files[relative_path]
        if relative_path in package_assets:
            matches = []
            mismatches = []
            for asset in package_assets[relative_path]:
                package_id, version = asset["library"].rsplit("/", 1)
                package = package_data[(package_id.lower(), version.lower())]
                try:
                    with zipfile.ZipFile(package["archive"]) as archive:
                        archived_bytes = archive.read(asset["archiveEntry"])
                except (KeyError, zipfile.BadZipFile):
                    raise InventoryError(f"Selected asset missing from locked package archive: {asset['library']}:{asset['archiveEntry']}") from None
                if archived_bytes != content:
                    mismatches.append(f"{asset['library']}:{asset['archiveEntry']}")
                    continue
                matches.append({
                    "packageId": package["id"],
                    "version": package["version"],
                    "archiveEntry": asset["archiveEntry"],
                    "computedNuGetContentHashSha512Base64": package["computedContentHash"],
                    "cacheMetadataContentHashSha512Base64": package["cacheMetadataContentHash"],
                    "completePackageArchiveSha256": package["archiveSha256"],
                    "completePackageArchiveSha512Base64": package["archiveSha512"],
                })
            if mismatches or not matches:
                raise InventoryError(f"Publish bytes do not match every selected package asset at {relative_path}; mismatches={mismatches}")
            origin = {"kind": "nuget-package-asset", "matches": matches}
        else:
            origin = project_assets[relative_path]
        records.append({"path": relative_path, "sizeBytes": len(content), "sha256": sha256(content), "origin": origin})

    return {
        "schemaVersion": INVENTORY_SCHEMA_VERSION,
        "artifact": {
            "rid": rid,
            "runtimeTarget": target_name,
            "mode": "framework-dependent",
            "project": "src/MaiksB.Studio/MaiksB.Studio.csproj",
            "sourceRevision": source_revision,
            "inventoryToolRevision": inventory_tool_revision,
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
    create.add_argument("--inventory-tool-revision", required=True)
    create.add_argument("--dotnet-sdk-version", required=True)
    create.add_argument("--rid", choices=SUPPORTED_RIDS, default="linux-x64")
    create.add_argument("--output", type=Path, required=True)
    verify = commands.add_parser("verify")
    verify.add_argument("--publish-dir", type=Path, required=True)
    verify.add_argument("--inventory", type=Path, required=True)
    args = parser.parse_args()
    try:
        if args.command == "create":
            inventory = create_inventory(args.publish_dir, args.deps, args.lock, args.packages_root,
                                         args.source_revision, args.inventory_tool_revision, args.dotnet_sdk_version,
                                         rid=args.rid)
            args.output.write_text(json.dumps(inventory, indent=2, sort_keys=True) + "\n", encoding="utf-8")
            print(f"Inventoried {len(inventory['files'])} files: {args.output}")
        else:
            verify_inventory(args.publish_dir, args.inventory)
            print("Publish directory exactly matches the inventory")
        return 0
    except (InventoryError, OSError, json.JSONDecodeError, zipfile.BadZipFile, subprocess.SubprocessError) as error:
        print(f"publish inventory failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
