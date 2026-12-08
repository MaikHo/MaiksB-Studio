"""Synthetic acceptance tests for the bounded artifact SPDX tool profiles."""

from __future__ import annotations

import base64
from contextlib import redirect_stderr
import hashlib
from io import StringIO
import json
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
import warnings
import zipfile
import zlib
from pathlib import Path

from tools.create_linux_artifact_sbom import (
    ARTIFACT_PACKAGE_ID,
    ArtifactSbomError,
    _load_and_validate_inputs,
    _validate_case_insensitive_delivery_paths,
    create_document,
)
from tools import create_linux_artifact_sbom as artifact_sbom
from tools.publish_attachments import REQUIRED_ATTACHMENTS
from tools.publish_inventory import InventoryError
from tools.verify_local_linux_artifact_zip import ArchiveBindingError, verify_written_zip

REPOSITORY_ROOT = Path(__file__).resolve().parents[1]


class LinuxArtifactSbomTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.source_root = self.root / "source"
        self.publish_dir = self.root / "publish"
        self.attachments_dir = self.root / "attachments"
        self.delivery_dir = self.root / "delivery"
        self.packages_root = self.root / "packages"
        for directory in (self.source_root, self.publish_dir, self.attachments_dir, self.packages_root):
            directory.mkdir()

        self.good_bytes = b"synthetic verified package asset"
        self.native_bytes = b"synthetic macOS arm64 native package asset"
        self.publish_bytes = {
            "Good.dll": self.good_bytes,
            "MaiksB.Studio.dll": b"synthetic project output",
            "MaiksB.Studio.deps.json": b"synthetic host metadata",
        }
        for path, data in self.publish_bytes.items():
            (self.publish_dir / path).write_bytes(data)

        self.attachments = {}
        for index, relative in enumerate(REQUIRED_ATTACHMENTS):
            content = f"synthetic attachment {index}\n".encode()
            self.attachments[relative] = content
            source = self.source_root / relative
            staged = self.attachments_dir / relative
            source.parent.mkdir(parents=True, exist_ok=True)
            staged.parent.mkdir(parents=True, exist_ok=True)
            source.write_bytes(content)
            staged.write_bytes(content)

        self.package_id = "GoodPkg"
        self.version = "1.2.3"
        self.rid = "linux-x64"
        self.archive_entry = "lib/net10.0/Good.dll"
        package_dir = self.packages_root / "goodpkg" / "1.2.3"
        package_dir.mkdir(parents=True)
        self.archive_path = package_dir / "goodpkg.1.2.3.nupkg"
        self.write_archive(self.good_bytes)
        self.inventory_path = self.root / "inventory.json"
        self.write_inventory()

    def tearDown(self):
        self.temporary.cleanup()

    def write_archive(self, asset_bytes):
        with zipfile.ZipFile(self.archive_path, "w", compression=zipfile.ZIP_STORED) as archive:
            archive.writestr(self.archive_entry, asset_bytes)
            if self.rid in {"osx-arm64", "osx-x64"}:
                archive.writestr(
                    f"runtimes/{self.rid}/native/libGoodNative.dylib", self.native_bytes
                )
        raw = self.archive_path.read_bytes()
        self.archive_sha256 = hashlib.sha256(raw).hexdigest()
        self.archive_sha512 = base64.b64encode(hashlib.sha512(raw).digest()).decode("ascii")

    def write_inventory(self):
        file_records = []
        for path, content in self.publish_bytes.items():
            if path == "Good.dll":
                origin = {
                    "kind": "nuget-package-asset",
                    "matches": [{
                        "packageId": self.package_id,
                        "version": self.version,
                        "archiveEntry": self.archive_entry,
                        "computedNuGetContentHashSha512Base64": "fixture-content-hash",
                        "cacheMetadataContentHashSha512Base64": "fixture-content-hash",
                        "completePackageArchiveSha256": self.archive_sha256,
                        "completePackageArchiveSha512Base64": self.archive_sha512,
                    }],
                }
            elif path == "libGoodNative.dylib":
                native_rid = self.rid if self.rid in {"osx-arm64", "osx-x64"} else "osx-arm64"
                origin = {
                    "kind": "nuget-package-asset",
                    "matches": [{
                        "packageId": self.package_id,
                        "version": self.version,
                        "archiveEntry": f"runtimes/{native_rid}/native/libGoodNative.dylib",
                        "computedNuGetContentHashSha512Base64": "fixture-content-hash",
                        "cacheMetadataContentHashSha512Base64": "fixture-content-hash",
                        "completePackageArchiveSha256": self.archive_sha256,
                        "completePackageArchiveSha512Base64": self.archive_sha512,
                    }],
                }
            elif path == "MaiksB.Studio.dll":
                origin = {"kind": "project-asset", "library": "MaiksB.Studio/0.1.0"}
            else:
                origin = {"kind": "host-dependency-metadata"}
            file_records.append({
                "path": path,
                "sizeBytes": len(content),
                "sha256": hashlib.sha256(content).hexdigest(),
                "origin": origin,
            })
        inventory = {
            "schemaVersion": 2,
            "artifact": {
                "rid": self.rid,
                "runtimeTarget": f".NETCoreApp,Version=v10.0/{self.rid}",
                "mode": "framework-dependent",
                "project": "src/MaiksB.Studio/MaiksB.Studio.csproj",
                "sourceRevision": "a" * 40,
                "inventoryToolRevision": "b" * 40,
                "dotnetSdkVersion": "10.0.404",
            },
            "files": file_records,
        }
        self.inventory_path.write_text(json.dumps(inventory), encoding="utf-8")

    def create(self, expected_rid="linux-x64"):
        return create_document(
            publish_dir=self.publish_dir,
            inventory_path=self.inventory_path,
            source_root=self.source_root,
            attachments_dir=self.attachments_dir,
            delivery_dir=self.delivery_dir,
            packages_root=self.packages_root,
            artifact_sbom_tool_revision="c" * 40,
            created="2026-12-08T12:00:00Z",
            expected_rid=expected_rid,
        )

    def run_cli(self, output_path, rid=None):
        rid_args = ["--rid", rid] if rid is not None else []
        return subprocess.run(
            [
                sys.executable, "-m", "tools.create_linux_artifact_sbom",
                "--publish-dir", str(self.publish_dir),
                "--inventory", str(self.inventory_path),
                "--source-root", str(self.source_root),
                "--attachments-dir", str(self.attachments_dir),
                "--delivery-dir", str(self.delivery_dir),
                "--packages-root", str(self.packages_root),
                "--artifact-sbom-tool-revision", "c" * 40,
                "--created", "2026-12-08T12:00:00Z",
                *rid_args,
                "--output", str(output_path),
            ],
            cwd=REPOSITORY_ROOT,
            check=False,
            capture_output=True,
            text=True,
        )

    def run_cli_with_synthetic_publish_paths(self, output_path, rid):
        original_relative_files = artifact_sbom.relative_files

        def relative_files(root):
            if root == self.publish_dir:
                return dict(self.publish_bytes)
            return original_relative_files(root)

        args = [
            "create_linux_artifact_sbom",
            "--publish-dir", str(self.publish_dir),
            "--inventory", str(self.inventory_path),
            "--source-root", str(self.source_root),
            "--attachments-dir", str(self.attachments_dir),
            "--delivery-dir", str(self.delivery_dir),
            "--packages-root", str(self.packages_root),
            "--artifact-sbom-tool-revision", "c" * 40,
            "--created", "2026-12-08T12:00:00Z",
            "--rid", rid,
            "--output", str(output_path),
        ]
        stderr = StringIO()
        with (
            patch.object(artifact_sbom, "relative_files", side_effect=relative_files),
            patch.object(artifact_sbom, "verify_inventory"),
            patch.object(sys, "argv", args),
            redirect_stderr(stderr),
        ):
            exit_code = artifact_sbom.main()
        return exit_code, stderr.getvalue()

    def filesystem_is_case_sensitive(self):
        upper = self.root / "CaseSensitivityProbe"
        lower = self.root / "casesensitivityprobe"
        upper.write_bytes(b"synthetic probe")
        try:
            return not lower.exists()
        finally:
            upper.unlink()

    def write_delivery_zip(self, archive_path, *, omitted=(), renamed=None, changed=None, extra=None):
        files = {
            path.relative_to(self.delivery_dir).as_posix(): path.read_bytes()
            for path in self.delivery_dir.rglob("*") if path.is_file()
        }
        for name in omitted:
            files.pop(name)
        if renamed:
            old_name, new_name = renamed
            files[new_name] = files.pop(old_name)
        if changed:
            files[changed] = files[changed] + b" harmless synthetic mutation"
        if extra:
            files.update(extra)
        with zipfile.ZipFile(archive_path, "w", compression=zipfile.ZIP_STORED) as archive:
            for name, content in sorted(files.items()):
                archive.writestr(name, content)

    def write_zip_with_noncanonical_original_name(self, archive_path):
        """Write a small stored ZIP with a NUL-suffixed original Good.dll name."""
        files = {
            path.relative_to(self.delivery_dir).as_posix(): path.read_bytes()
            for path in self.delivery_dir.rglob("*") if path.is_file()
        }
        local_data = bytearray()
        central_data = bytearray()
        for name, content in sorted(files.items()):
            original_name = (name + "\0extra" if name == "Good.dll" else name).encode("utf-8")
            checksum = zlib.crc32(content) & 0xFFFFFFFF
            local_offset = len(local_data)
            local_data.extend(struct.pack(
                "<IHHHHHIIIHH", 0x04034B50, 20, 0, 0, 0, 0, checksum,
                len(content), len(content), len(original_name), 0,
            ))
            local_data.extend(original_name)
            local_data.extend(content)
            central_data.extend(struct.pack(
                "<IHHHHHHIIIHHHHHII", 0x02014B50, 20, 20, 0, 0, 0, 0, checksum,
                len(content), len(content), len(original_name), 0, 0, 0, 0, 0, local_offset,
            ))
            central_data.extend(original_name)

        central_offset = len(local_data)
        local_data.extend(central_data)
        local_data.extend(struct.pack(
            "<IHHHHIIH", 0x06054B50, 0, 0, len(files), len(files),
            len(central_data), central_offset, 0,
        ))
        archive_path.write_bytes(local_data)

    def create_archive_binding_inputs(self):
        document = self.create()
        spdx_path = self.root / "artifact.spdx.json"
        spdx_path.write_text(json.dumps(document), encoding="utf-8")
        archive_path = self.root / "delivery-test.zip"
        self.write_delivery_zip(archive_path)
        return archive_path, spdx_path

    def create_explicit_rid_pair(self, rid):
        """Build one synthetic versioned pair for the explicit-RID verifier path."""
        self.rid = rid
        self.write_inventory()
        if self.delivery_dir.exists():
            shutil.rmtree(self.delivery_dir)
        document = self.create(expected_rid=rid)
        evidence_root = self.root / f"evidence-{rid}"
        inventory_relative = f"docs/evidence/{rid}-inventory.json"
        spdx_relative = f"docs/evidence/{rid}-artifact.spdx.json"
        inventory_path = evidence_root / inventory_relative
        spdx_path = evidence_root / spdx_relative
        inventory_path.parent.mkdir(parents=True)
        shutil.copyfile(self.inventory_path, inventory_path)
        spdx_path.write_text(json.dumps(document), encoding="utf-8")
        pairs = [{
            "rid": other,
            "inventory": (inventory_relative if other == rid else f"docs/evidence/{other}-inventory.json"),
            "spdx": (spdx_relative if other == rid else f"docs/evidence/{other}-artifact.spdx.json"),
        } for other in ("linux-x64", "win-x64", "osx-arm64", "osx-x64")]
        (evidence_root / "docs/evidence/issue-11-artifact-evidence-pairs.json").write_text(
            json.dumps({"schemaVersion": 1, "pairs": pairs}), encoding="utf-8",
        )
        archive_path = self.root / f"{rid}-delivery.zip"
        self.write_delivery_zip(archive_path)
        return archive_path, inventory_path, spdx_path, evidence_root

    def verify_explicit_pair(self, archive_path, inventory_path, spdx_path, evidence_root, rid):
        return verify_written_zip(
            archive_path,
            self.delivery_dir,
            spdx_path,
            expected_rid=rid,
            inventory_path=inventory_path,
            repository_root=evidence_root,
        )

    def test_written_local_zip_matches_spdx_delivery_paths_and_bytes(self):
        archive_path, spdx_path = self.create_archive_binding_inputs()
        raw_archive = archive_path.read_bytes()
        digest = verify_written_zip(archive_path, self.delivery_dir, spdx_path)
        self.assertEqual(digest, hashlib.sha256(raw_archive).hexdigest())
        with zipfile.ZipFile(archive_path) as archive:
            archive_paths = set(archive.namelist())
        self.assertEqual(archive_paths, set(self.publish_bytes) | set(self.attachments))
        self.assertNotIn(self.archive_entry, archive_paths)

    def test_legacy_linux_zip_cli_invocation_remains_compatible(self):
        archive_path, spdx_path = self.create_archive_binding_inputs()
        result = subprocess.run(
            [
                sys.executable, "-m", "tools.verify_local_linux_artifact_zip",
                "--archive", str(archive_path), "--delivery-dir", str(self.delivery_dir),
                "--spdx", str(spdx_path),
            ],
            cwd=REPOSITORY_ROOT,
            check=False,
            capture_output=True,
            text=True,
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("ZIP files match SPDX delivery set and bytes.", result.stdout)

    def test_legacy_three_argument_cli_rejects_known_non_linux_artifact_identity(self):
        archive_path, _inventory, spdx_path, _evidence_root = self.create_explicit_rid_pair("win-x64")
        result = subprocess.run(
            [
                sys.executable, "-m", "tools.verify_local_linux_artifact_zip",
                "--archive", str(archive_path), "--delivery-dir", str(self.delivery_dir),
                "--spdx", str(spdx_path),
            ],
            cwd=REPOSITORY_ROOT,
            check=False,
            capture_output=True,
            text=True,
        )
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("known non-Linux artifact identity", result.stderr)

    def test_explicit_rid_accepts_supported_inventory_schema(self):
        archive, inventory, spdx, evidence_root = self.create_explicit_rid_pair("win-x64")
        digest = self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "win-x64")
        self.assertEqual(digest, hashlib.sha256(archive.read_bytes()).hexdigest())

    def test_explicit_rid_rejects_unknown_inventory_schema_version(self):
        archive, inventory, spdx, evidence_root = self.create_explicit_rid_pair("win-x64")
        document = json.loads(inventory.read_text(encoding="utf-8"))
        document["schemaVersion"] = 999
        inventory.write_text(json.dumps(document), encoding="utf-8")
        with self.assertRaisesRegex(ArchiveBindingError, "schema version is not supported"):
            self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "win-x64")

    def test_explicit_versioned_rid_pairs_verify_for_all_four_profiles(self):
        for rid in ("linux-x64", "win-x64", "osx-arm64", "osx-x64"):
            with self.subTest(rid=rid):
                archive, inventory, spdx, evidence_root = self.create_explicit_rid_pair(rid)
                expected = hashlib.sha256(archive.read_bytes()).hexdigest()
                self.assertEqual(
                    self.verify_explicit_pair(archive, inventory, spdx, evidence_root, rid),
                    expected,
                )

    def test_explicit_rid_verifier_rejects_wrong_rid_and_crossed_pair(self):
        archive, inventory, spdx, evidence_root = self.create_explicit_rid_pair("linux-x64")
        with self.assertRaisesRegex(ArchiveBindingError, "evidence pair"):
            self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "win-x64")

        crossed_spdx = evidence_root / "docs/evidence/win-x64-artifact.spdx.json"
        crossed_spdx.write_bytes(spdx.read_bytes())
        with self.assertRaisesRegex(ArchiveBindingError, "versioned pair"):
            self.verify_explicit_pair(archive, inventory, crossed_spdx, evidence_root, "linux-x64")

        crossed_inventory = evidence_root / "docs/evidence/win-x64-inventory.json"
        crossed_inventory.write_bytes(inventory.read_bytes())
        with self.assertRaisesRegex(ArchiveBindingError, "versioned pair"):
            self.verify_explicit_pair(archive, crossed_inventory, spdx, evidence_root, "linux-x64")

    def test_cli_explicit_rid_rejects_a_crossed_versioned_pair(self):
        result = subprocess.run(
            [
                sys.executable, "-m", "tools.verify_local_linux_artifact_zip",
                "--archive", str(self.root / "not-read.zip"),
                "--delivery-dir", str(self.root / "not-read-delivery"),
                "--rid", "linux-x64",
                "--inventory", str(REPOSITORY_ROOT / "docs/evidence/issue-11-linux-x64-publish-inventory-b6062a5.json"),
                "--spdx", str(REPOSITORY_ROOT / "docs/evidence/issue-11-win-x64-artifact.spdx.json"),
            ],
            cwd=REPOSITORY_ROOT,
            check=False,
            capture_output=True,
            text=True,
        )
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn("not the versioned pair", result.stderr)
        self.assertFalse((self.root / "not-read-delivery").exists())

    def test_explicit_rid_verifier_rejects_inconsistent_inventory_or_spdx_identity(self):
        archive, inventory, spdx, evidence_root = self.create_explicit_rid_pair("linux-x64")
        original = inventory.read_text(encoding="utf-8")
        wrong_inventory = json.loads(original)
        wrong_inventory["artifact"]["rid"] = "win-x64"
        inventory.write_text(json.dumps(wrong_inventory), encoding="utf-8")
        with self.assertRaisesRegex(ArchiveBindingError, "Inventory identity"):
            self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "linux-x64")
        inventory.write_text(original, encoding="utf-8")

        document = json.loads(spdx.read_text(encoding="utf-8"))
        document["name"] = "MaiksB-Studio-win-x64-artifact-file-evidence"
        spdx.write_text(json.dumps(document), encoding="utf-8")
        with self.assertRaisesRegex(ArchiveBindingError, "SPDX identity"):
            self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "linux-x64")

    def test_explicit_rid_verifier_applies_windows_and_macos_path_collision_rules(self):
        archive, inventory, spdx, evidence_root = self.create_explicit_rid_pair("win-x64")
        self.write_delivery_zip(archive, extra={"good.dll": b"synthetic case collision"})
        with self.assertRaisesRegex(ArchiveBindingError, "collide ignoring case"):
            self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "win-x64")

        self.write_delivery_zip(archive, extra={
            "collision": b"synthetic file", "collision/child.bin": b"synthetic descendant",
        })
        with self.assertRaisesRegex(ArchiveBindingError, "prefix collision"):
            self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "win-x64")

        archive, inventory, spdx, evidence_root = self.create_explicit_rid_pair("osx-arm64")
        self.write_delivery_zip(archive, extra={
            "Å.txt": b"synthetic NFC", "A\u030a.txt": b"synthetic NFD",
        })
        with self.assertRaisesRegex(ArchiveBindingError, "collide ignoring case"):
            self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "osx-arm64")

    def test_explicit_rid_verifier_rejects_missing_changed_and_duplicate_members(self):
        archive, inventory, spdx, evidence_root = self.create_explicit_rid_pair("osx-x64")
        self.write_delivery_zip(archive, omitted=("Good.dll",))
        with self.assertRaises(ArchiveBindingError):
            self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "osx-x64")

        self.write_delivery_zip(archive, changed="Good.dll")
        with self.assertRaises(ArchiveBindingError):
            self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "osx-x64")

        self.write_delivery_zip(archive)
        with warnings.catch_warnings():
            warnings.simplefilter("ignore", UserWarning)
            with zipfile.ZipFile(archive, "a", compression=zipfile.ZIP_STORED) as output:
                output.writestr("Good.dll", self.good_bytes)
        with self.assertRaisesRegex(ArchiveBindingError, "duplicate file names"):
            self.verify_explicit_pair(archive, inventory, spdx, evidence_root, "osx-x64")

    def test_written_local_zip_rejects_missing_extra_renamed_and_changed_members(self):
        archive_path, spdx_path = self.create_archive_binding_inputs()
        cases = (
            ("missing", {"omitted": ("Good.dll",)}),
            ("extra", {"extra": {"unexpected.bin": b"synthetic"}}),
            ("separate NuGet source member", {"extra": {self.archive_entry: self.good_bytes}}),
            ("renamed", {"renamed": ("Good.dll", "Renamed.dll")}),
            ("changed", {"changed": "Good.dll"}),
        )
        for label, options in cases:
            with self.subTest(label=label):
                archive_path.unlink(missing_ok=True)
                self.write_delivery_zip(archive_path, **options)
                with self.assertRaises(ArchiveBindingError):
                    verify_written_zip(archive_path, self.delivery_dir, spdx_path)

    def test_written_local_zip_rejects_original_name_changed_by_zipfile_normalization(self):
        archive_path, spdx_path = self.create_archive_binding_inputs()
        self.write_zip_with_noncanonical_original_name(archive_path)
        with zipfile.ZipFile(archive_path) as archive:
            infos = archive.infolist()
            info = next(item for item in infos if item.filename == "Good.dll")
            self.assertEqual(info.filename, "Good.dll")
            self.assertNotEqual(info.orig_filename, info.filename)
            self.assertEqual(info.orig_filename, "Good.dll\0extra")
            old_names = [item.filename for item in infos]
            delivery_files = {
                path.relative_to(self.delivery_dir).as_posix(): path.read_bytes()
                for path in self.delivery_dir.rglob("*") if path.is_file()
            }
            self.assertEqual(len(old_names), len(set(old_names)))
            self.assertEqual(set(old_names), set(delivery_files))
            for name in old_names:
                self.assertEqual(archive.read(name), delivery_files[name])
        with self.assertRaisesRegex(ArchiveBindingError, "normalization"):
            verify_written_zip(archive_path, self.delivery_dir, spdx_path)

    def test_written_local_zip_rejects_duplicate_original_member_paths(self):
        archive_path, spdx_path = self.create_archive_binding_inputs()
        with warnings.catch_warnings():
            warnings.simplefilter("ignore", UserWarning)
            with zipfile.ZipFile(archive_path, "a", compression=zipfile.ZIP_STORED) as archive:
                archive.writestr("Good.dll", self.good_bytes)
        with self.assertRaisesRegex(ArchiveBindingError, "duplicate file names"):
            verify_written_zip(archive_path, self.delivery_dir, spdx_path)

    def test_exact_delivery_files_and_package_copy_have_sha1_and_sha256(self):
        document = self.create()
        by_id = {item["SPDXID"]: item for item in document["files"]}
        relationships = {
            (item["spdxElementId"], item["relationshipType"], item["relatedSpdxElement"])
            for item in document["relationships"]
        }
        delivered_ids = {
            target for source, kind, target in relationships
            if source == ARTIFACT_PACKAGE_ID and kind == "CONTAINS"
        }
        self.assertEqual(len(delivered_ids), len(self.publish_bytes) + len(self.attachments))
        delivered_paths = {by_id[item]["fileName"].removeprefix("./") for item in delivered_ids}
        self.assertEqual(delivered_paths, set(self.publish_bytes) | set(self.attachments))

        for record in document["files"]:
            algorithms = [checksum["algorithm"] for checksum in record["checksums"]]
            self.assertEqual(algorithms.count("SHA1"), 1)
            self.assertEqual(algorithms.count("SHA256"), 1)
            path = record["fileName"].removeprefix("./")
            data = self.good_bytes if path == self.archive_entry else (
                (self.publish_dir / path).read_bytes() if path in self.publish_bytes
                else (self.attachments_dir / path).read_bytes()
            )
            checksums = {item["algorithm"]: item["checksumValue"] for item in record["checksums"]}
            self.assertEqual(checksums["SHA1"], hashlib.sha1(data, usedforsecurity=False).hexdigest())
            self.assertEqual(checksums["SHA256"], hashlib.sha256(data).hexdigest())

        output_file = next(record for record in document["files"] if record["fileName"] == "./Good.dll")
        internal_member = next(record for record in document["files"]
                               if record["fileName"] == f"./{self.archive_entry}")
        self.assertIn((output_file["SPDXID"], "COPY_OF", internal_member["SPDXID"]), relationships)
        self.assertIn(("SPDXRef-NuGet-" + hashlib.sha256(b"goodpkg@1.2.3").hexdigest()[:20],
                       "CONTAINS", internal_member["SPDXID"]), relationships)
        self.assertNotIn((ARTIFACT_PACKAGE_ID, "CONTAINS", internal_member["SPDXID"]), relationships)
        self.assertIn("not part of the delivered file set", internal_member["fileComment"])
        self.assertNotIn(str(self.archive_path), json.dumps(document))
        nuget_package = next(item for item in document["packages"]
                             if item["SPDXID"] != ARTIFACT_PACKAGE_ID)
        self.assertEqual(nuget_package["checksums"], [
            {"algorithm": "SHA256", "checksumValue": self.archive_sha256}
        ])
        self.assertIn("fixture-content-hash", nuget_package["comment"])
        self.assertIn("complete raw .nupkg archive bytes", nuget_package["comment"])

    def test_missing_publish_file_is_rejected(self):
        (self.publish_dir / "Good.dll").unlink()
        with self.assertRaises((ArtifactSbomError, InventoryError)):
            self.create()

    def test_extra_publish_file_is_rejected(self):
        (self.publish_dir / "extra.bin").write_bytes(b"extra")
        with self.assertRaises((ArtifactSbomError, InventoryError)):
            self.create()

    def test_changed_publish_bytes_are_rejected(self):
        (self.publish_dir / "Good.dll").write_bytes(b"changed bytes")
        with self.assertRaises((ArtifactSbomError, InventoryError)):
            self.create()

    def test_same_archive_member_name_with_different_bytes_has_no_copy_claim(self):
        changed_package_asset = b"other contents under the same name"
        self.write_archive(changed_package_asset)
        self.write_inventory()
        with self.assertRaisesRegex(ArtifactSbomError, "does not byte-match selected NuGet member"):
            self.create()
        self.assertFalse(self.delivery_dir.exists())

    def test_attachment_path_collision_with_publish_is_rejected(self):
        license_bytes = b"publish collision"
        (self.publish_dir / "LICENSE").write_bytes(license_bytes)
        self.publish_bytes["LICENSE"] = license_bytes
        self.write_inventory()
        with self.assertRaisesRegex(ArtifactSbomError, "paths collide"):
            self.create()
        self.assertFalse(self.delivery_dir.exists())

    def test_win_x64_profile_accepts_exact_framework_dependent_publish(self):
        self.rid = "win-x64"
        self.write_inventory()
        document = self.create(expected_rid="win-x64")
        self.assertEqual(document["name"], "MaiksB-Studio-win-x64-artifact-file-evidence")
        self.assertIn("GoodPkg", {package["name"] for package in document["packages"]})
        self.assertTrue(self.delivery_dir.is_dir())

    def test_win_x64_profile_rejects_wrong_rid_or_runtime_target_before_delivery(self):
        self.rid = "linux-x64"
        self.write_inventory()
        with self.assertRaisesRegex(ArtifactSbomError, "expected framework-dependent win-x64"):
            self.create(expected_rid="win-x64")
        self.assertFalse(self.delivery_dir.exists())

        self.rid = "win-x64"
        self.write_inventory()
        inventory = json.loads(self.inventory_path.read_text(encoding="utf-8"))
        inventory["artifact"]["runtimeTarget"] = ".NETCoreApp,Version=v10.0/linux-x64"
        self.inventory_path.write_text(json.dumps(inventory), encoding="utf-8")
        with self.assertRaisesRegex(ArtifactSbomError, "expected framework-dependent win-x64"):
            self.create(expected_rid="win-x64")
        self.assertFalse(self.delivery_dir.exists())

    def test_win_x64_profile_rejects_changed_asset_and_attachment_collision(self):
        self.rid = "win-x64"
        self.write_inventory()
        (self.publish_dir / "Good.dll").write_bytes(b"changed Windows asset")
        with self.assertRaises((ArtifactSbomError, InventoryError)):
            self.create(expected_rid="win-x64")
        self.assertFalse(self.delivery_dir.exists())

        (self.publish_dir / "Good.dll").write_bytes(self.good_bytes)
        (self.publish_dir / "LICENSE").write_bytes(b"synthetic collision")
        self.publish_bytes["LICENSE"] = b"synthetic collision"
        self.write_inventory()
        with self.assertRaisesRegex(ArtifactSbomError, "paths collide"):
            self.create(expected_rid="win-x64")
        self.assertFalse(self.delivery_dir.exists())

    def test_osx_arm64_profile_accepts_package_mapped_native_asset(self):
        self.rid = "osx-arm64"
        self.publish_bytes["libGoodNative.dylib"] = self.native_bytes
        (self.publish_dir / "libGoodNative.dylib").write_bytes(self.native_bytes)
        self.write_archive(self.good_bytes)
        self.write_inventory()
        document = self.create(expected_rid="osx-arm64")
        self.assertEqual(document["name"], "MaiksB-Studio-osx-arm64-artifact-file-evidence")
        native_source = next(
            entry for entry in document["files"]
            if entry["fileName"] == "./runtimes/osx-arm64/native/libGoodNative.dylib"
        )
        native_output = next(
            entry for entry in document["files"]
            if entry["fileName"] == "./libGoodNative.dylib"
        )
        self.assertIn({
            "spdxElementId": native_output["SPDXID"],
            "relationshipType": "COPY_OF",
            "relatedSpdxElement": native_source["SPDXID"],
        }, document["relationships"])
        self.assertTrue(self.delivery_dir.is_dir())

    def test_osx_arm64_profile_rejects_wrong_rid_and_changed_publish_bytes_before_delivery(self):
        self.rid = "osx-arm64"
        self.publish_bytes["libGoodNative.dylib"] = self.native_bytes
        (self.publish_dir / "libGoodNative.dylib").write_bytes(self.native_bytes)
        self.write_archive(self.good_bytes)
        self.write_inventory()
        with self.assertRaisesRegex(ArtifactSbomError, "expected framework-dependent win-x64"):
            self.create(expected_rid="win-x64")
        self.assertFalse(self.delivery_dir.exists())

        (self.publish_dir / "libGoodNative.dylib").write_bytes(b"changed synthetic macOS bytes")
        with self.assertRaises((ArtifactSbomError, InventoryError)):
            self.create(expected_rid="osx-arm64")
        self.assertFalse(self.delivery_dir.exists())

    def test_osx_x64_profile_accepts_package_mapped_native_asset(self):
        self.rid = "osx-x64"
        self.native_bytes = b"synthetic macOS x64 native package asset"
        self.publish_bytes["libGoodNative.dylib"] = self.native_bytes
        (self.publish_dir / "libGoodNative.dylib").write_bytes(self.native_bytes)
        self.write_archive(self.good_bytes)
        self.write_inventory()
        document = self.create(expected_rid="osx-x64")
        self.assertEqual(document["name"], "MaiksB-Studio-osx-x64-artifact-file-evidence")
        native_source = next(
            entry for entry in document["files"]
            if entry["fileName"] == "./runtimes/osx-x64/native/libGoodNative.dylib"
        )
        native_output = next(
            entry for entry in document["files"]
            if entry["fileName"] == "./libGoodNative.dylib"
        )
        self.assertIn({
            "spdxElementId": native_output["SPDXID"],
            "relationshipType": "COPY_OF",
            "relatedSpdxElement": native_source["SPDXID"],
        }, document["relationships"])
        self.assertTrue(self.delivery_dir.is_dir())

    def test_osx_x64_profile_rejects_wrong_rid_and_changed_publish_bytes_before_delivery(self):
        self.rid = "osx-x64"
        self.native_bytes = b"synthetic macOS x64 native package asset"
        self.publish_bytes["libGoodNative.dylib"] = self.native_bytes
        (self.publish_dir / "libGoodNative.dylib").write_bytes(self.native_bytes)
        self.write_archive(self.good_bytes)
        self.write_inventory()
        with self.assertRaisesRegex(ArtifactSbomError, "expected framework-dependent osx-arm64"):
            self.create(expected_rid="osx-arm64")
        self.assertFalse(self.delivery_dir.exists())

        (self.publish_dir / "libGoodNative.dylib").write_bytes(b"changed synthetic macOS x64 bytes")
        with self.assertRaises((ArtifactSbomError, InventoryError)):
            self.create(expected_rid="osx-x64")
        self.assertFalse(self.delivery_dir.exists())

    def test_osx_x64_cli_rejects_canonical_unicode_name_collision_before_outputs(self):
        self.rid = "osx-x64"
        self.publish_bytes["caf\u00e9.txt"] = b"synthetic NFC file"
        self.publish_bytes["cafe\u0301.txt"] = b"synthetic NFD file"
        self.write_inventory()

        output_path = self.root / "osx-x64-unicode-artifact.spdx.json"
        exit_code, stderr = self.run_cli_with_synthetic_publish_paths(output_path, "osx-x64")
        self.assertNotEqual(exit_code, 0)
        self.assertIn("macOS delivery paths collide ignoring case", stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_osx_x64_cli_rejects_canonical_unicode_file_prefix_before_outputs(self):
        self.rid = "osx-x64"
        self.publish_bytes["caf\u00e9"] = b"synthetic NFC file prefix"
        self.publish_bytes["cafe\u0301/child.txt"] = b"synthetic NFD directory child"
        self.write_inventory()

        output_path = self.root / "osx-x64-unicode-prefix-artifact.spdx.json"
        exit_code, stderr = self.run_cli_with_synthetic_publish_paths(output_path, "osx-x64")
        self.assertNotEqual(exit_code, 0)
        self.assertIn("macOS delivery file/directory prefix collision", stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_osx_arm64_path_model_rejects_canonical_unicode_name_collision(self):
        nfc = "caf\u00e9.txt"
        nfd = "cafe\u0301.txt"
        with self.assertRaisesRegex(ArtifactSbomError, "macOS delivery paths collide ignoring case"):
            _validate_case_insensitive_delivery_paths({nfc, nfd}, "macOS", normalize_unicode=True)

    def test_osx_arm64_path_model_rejects_canonical_unicode_file_prefix_collision(self):
        nfc_file = "caf\u00e9"
        nfd_directory_child = "cafe\u0301/child.txt"
        with self.assertRaisesRegex(ArtifactSbomError, "macOS delivery file/directory prefix collision"):
            _validate_case_insensitive_delivery_paths(
                {nfc_file, nfd_directory_child}, "macOS", normalize_unicode=True
            )

    def test_osx_arm64_cli_rejects_canonical_unicode_name_collision_before_outputs(self):
        self.rid = "osx-arm64"
        self.publish_bytes["caf\u00e9.txt"] = b"synthetic NFC file"
        self.publish_bytes["cafe\u0301.txt"] = b"synthetic NFD file"
        self.write_inventory()

        output_path = self.root / "osx-unicode-artifact.spdx.json"
        exit_code, stderr = self.run_cli_with_synthetic_publish_paths(output_path, "osx-arm64")
        self.assertNotEqual(exit_code, 0)
        self.assertIn("macOS delivery paths collide ignoring case", stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_osx_arm64_cli_rejects_canonical_unicode_file_prefix_before_outputs(self):
        self.rid = "osx-arm64"
        self.publish_bytes["caf\u00e9"] = b"synthetic NFC file prefix"
        self.publish_bytes["cafe\u0301/child.txt"] = b"synthetic NFD directory child"
        self.write_inventory()

        output_path = self.root / "osx-unicode-prefix-artifact.spdx.json"
        exit_code, stderr = self.run_cli_with_synthetic_publish_paths(output_path, "osx-arm64")
        self.assertNotEqual(exit_code, 0)
        self.assertIn("macOS delivery file/directory prefix collision", stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_windows_casefold_path_model_does_not_add_unicode_normalization(self):
        _validate_case_insensitive_delivery_paths(
            {"caf\u00e9.txt", "cafe\u0301.txt"}, "Windows"
        )

    def test_osx_arm64_cli_rejects_casefold_path_collisions_before_outputs(self):
        self.rid = "osx-arm64"
        self.publish_bytes["license"] = b"synthetic lowercase collision"
        (self.publish_dir / "license").write_bytes(self.publish_bytes["license"])
        self.write_inventory()
        output_path = self.root / "osx-artifact.spdx.json"
        result = self.run_cli(output_path, rid="osx-arm64")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("macOS delivery paths collide ignoring case", result.stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_osx_arm64_cli_rejects_casefold_file_directory_prefix_before_outputs(self):
        self.rid = "osx-arm64"
        self.publish_bytes["Licenses"] = b"synthetic file prefix collision"
        (self.publish_dir / "Licenses").write_bytes(self.publish_bytes["Licenses"])
        self.write_inventory()
        output_path = self.root / "osx-prefix-artifact.spdx.json"
        result = self.run_cli(output_path, rid="osx-arm64")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("macOS delivery file/directory prefix collision", result.stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_win_x64_cli_rejects_case_insensitive_attachment_collision_before_outputs(self):
        self.rid = "win-x64"
        lower_path = self.publish_dir / "license"
        lower_path.write_bytes(b"synthetic lower-case license")
        self.publish_bytes["license"] = lower_path.read_bytes()
        self.write_inventory()

        output_path = self.root / "win-artifact.spdx.json"
        result = self.run_cli(output_path, rid="win-x64")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Windows delivery paths collide ignoring case", result.stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_win_x64_cli_rejects_case_insensitive_file_directory_prefix_before_outputs(self):
        self.rid = "win-x64"
        prefix_path = self.publish_dir / "Licenses"
        prefix_path.write_bytes(b"synthetic file colliding with licenses directory")
        self.publish_bytes["Licenses"] = prefix_path.read_bytes()
        self.write_inventory()

        output_path = self.root / "win-artifact.spdx.json"
        result = self.run_cli(output_path, rid="win-x64")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Windows delivery file/directory prefix collision", result.stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_win_x64_cli_rejects_attachment_file_prefix_over_publish_subtree(self):
        self.rid = "win-x64"
        child = self.publish_dir / "license" / "child.txt"
        child.parent.mkdir()
        child.write_bytes(b"synthetic child below colliding file")
        self.publish_bytes["license/child.txt"] = child.read_bytes()
        self.write_inventory()

        output_path = self.root / "win-artifact.spdx.json"
        result = self.run_cli(output_path, rid="win-x64")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Windows delivery file/directory prefix collision", result.stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_linux_profile_preserves_case_distinct_and_case_distinct_prefix_paths(self):
        lower_path = self.publish_dir / "license"
        lower_path.write_bytes(b"synthetic lower-case license")
        self.publish_bytes["license"] = lower_path.read_bytes()
        prefix_path = self.publish_dir / "Licenses"
        prefix_path.write_bytes(b"synthetic case-distinct directory prefix")
        self.publish_bytes["Licenses"] = prefix_path.read_bytes()
        self.write_inventory()

        _, publish_files, attachment_files, combined = _load_and_validate_inputs(
            self.publish_dir, self.inventory_path, self.source_root, self.attachments_dir,
            self.delivery_dir, self.packages_root, "linux-x64",
        )
        self.assertIn("license", publish_files)
        self.assertIn("LICENSE", attachment_files)
        self.assertIn("Licenses", combined)
        self.assertIn("licenses/ANGLE-License.txt", combined)

        # Windows itself cannot materialize case-distinct files in one directory;
        # Linux runs the real legacy CLI path and verifies the actual assembled set.
        if not self.filesystem_is_case_sensitive():
            self.assertFalse(self.delivery_dir.exists())
            return
        output_path = self.root / "linux-artifact.spdx.json"
        result = self.run_cli(output_path)
        self.assertEqual(result.returncode, 0, result.stderr)
        delivered = {
            path.relative_to(self.delivery_dir).as_posix()
            for path in self.delivery_dir.rglob("*") if path.is_file()
        }
        self.assertEqual(delivered, set(combined))
        self.assertEqual(json.loads(output_path.read_text(encoding="utf-8"))["name"],
                         "MaiksB-Studio-linux-x64-artifact-file-evidence")

    def test_extra_attachment_is_rejected(self):
        (self.attachments_dir / "unlisted.txt").write_text("extra", encoding="utf-8")
        with self.assertRaisesRegex(ArtifactSbomError, "missing or extra paths"):
            self.create()

    def test_cli_positive_output_is_separate_and_delivery_matches_the_file_set(self):
        output_path = self.root / "artifact.spdx.json"
        result = self.run_cli(output_path)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue(output_path.is_file())
        delivered_paths = {
            path.relative_to(self.delivery_dir).as_posix()
            for path in self.delivery_dir.rglob("*") if path.is_file()
        }
        self.assertEqual(delivered_paths, set(self.publish_bytes) | set(self.attachments))
        document = json.loads(output_path.read_text(encoding="utf-8"))
        self.assertEqual(sum(
            relation["spdxElementId"] == ARTIFACT_PACKAGE_ID and relation["relationshipType"] == "CONTAINS"
            for relation in document["relationships"]
        ), len(delivered_paths))

    def test_cli_win_x64_requires_explicit_profile_and_accepts_matching_inventory(self):
        self.rid = "win-x64"
        self.write_inventory()
        output_path = self.root / "win-artifact.spdx.json"
        result = self.run_cli(output_path, rid="win-x64")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(json.loads(output_path.read_text(encoding="utf-8"))["name"],
                         "MaiksB-Studio-win-x64-artifact-file-evidence")
        shutil.rmtree(self.delivery_dir)
        output_path.unlink()
        result = self.run_cli(output_path, rid="linux-x64")
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_cli_rejects_json_output_inside_delivery_before_side_effects(self):
        output_path = self.delivery_dir / "artifact.spdx.json"
        result = self.run_cli(output_path)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("overlaps the delivery directory", result.stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_cli_rejects_json_output_inside_publish_before_side_effects(self):
        output_path = self.publish_dir / "artifact.spdx.json"
        result = self.run_cli(output_path)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("overlaps an input directory", result.stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_cli_rejects_json_output_inside_package_cache_before_side_effects(self):
        output_path = self.packages_root / "artifact.spdx.json"
        result = self.run_cli(output_path)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("overlaps an input directory", result.stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())

    def test_cli_preserves_existing_output_and_creates_no_delivery(self):
        output_path = self.root / "artifact.spdx.json"
        original = b"pre-existing output"
        output_path.write_bytes(original)
        result = self.run_cli(output_path)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("must be a new file path", result.stderr)
        self.assertEqual(output_path.read_bytes(), original)
        self.assertFalse(self.delivery_dir.exists())

    def test_cli_rejects_same_named_package_member_with_different_bytes_without_outputs(self):
        self.write_archive(b"different bytes at the same member path")
        self.write_inventory()
        output_path = self.root / "artifact.spdx.json"
        result = self.run_cli(output_path)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("does not byte-match selected NuGet member", result.stderr)
        self.assertFalse(self.delivery_dir.exists())
        self.assertFalse(output_path.exists())


if __name__ == "__main__":
    unittest.main()
