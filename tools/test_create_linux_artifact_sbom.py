"""Synthetic acceptance tests for the bounded linux-x64 artifact SPDX tool."""

from __future__ import annotations

import base64
import hashlib
import json
import tempfile
import unittest
import zipfile
from pathlib import Path

from tools.create_linux_artifact_sbom import (
    ARTIFACT_PACKAGE_ID,
    ArtifactSbomError,
    create_document,
)
from tools.publish_attachments import REQUIRED_ATTACHMENTS
from tools.publish_inventory import InventoryError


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
                "rid": "linux-x64",
                "runtimeTarget": ".NETCoreApp,Version=v10.0/linux-x64",
                "mode": "framework-dependent",
                "project": "src/MaiksB.Studio/MaiksB.Studio.csproj",
                "sourceRevision": "a" * 40,
                "inventoryToolRevision": "b" * 40,
                "dotnetSdkVersion": "10.0.404",
            },
            "files": file_records,
        }
        self.inventory_path.write_text(json.dumps(inventory), encoding="utf-8")

    def create(self):
        return create_document(
            publish_dir=self.publish_dir,
            inventory_path=self.inventory_path,
            source_root=self.source_root,
            attachments_dir=self.attachments_dir,
            delivery_dir=self.delivery_dir,
            packages_root=self.packages_root,
            artifact_sbom_tool_revision="c" * 40,
            created="2026-12-08T12:00:00Z",
        )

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

    def test_attachment_path_collision_with_publish_is_rejected(self):
        license_bytes = b"publish collision"
        (self.publish_dir / "LICENSE").write_bytes(license_bytes)
        self.publish_bytes["LICENSE"] = license_bytes
        self.write_inventory()
        with self.assertRaisesRegex(ArtifactSbomError, "paths collide"):
            self.create()
        self.assertFalse(self.delivery_dir.exists())

    def test_extra_attachment_is_rejected(self):
        (self.attachments_dir / "unlisted.txt").write_text("extra", encoding="utf-8")
        with self.assertRaisesRegex(ArtifactSbomError, "missing or extra paths"):
            self.create()


if __name__ == "__main__":
    unittest.main()
