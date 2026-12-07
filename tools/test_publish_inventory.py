"""Creation and verification controls for the local publish inventory."""

import base64
import hashlib
import importlib.util
import json
import tempfile
import unittest
import zipfile
from pathlib import Path


SPEC = importlib.util.spec_from_file_location("publish_inventory", Path(__file__).with_name("publish_inventory.py"))
inventory = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(inventory)


class PublishInventoryTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.output = self.root / "publish"
        self.output.mkdir()
        self.package_root = self.root / "packages"
        package_dir = self.package_root / "goodpkg" / "1.2.3"
        package_dir.mkdir(parents=True)
        self.archive = package_dir / "goodpkg.1.2.3.nupkg"
        with zipfile.ZipFile(self.archive, "w") as package:
            package.writestr("lib/net10.0/Good.dll", b"package asset")
        archive_bytes = self.archive.read_bytes()
        content_hash = "computed-nuget-content-hash-for-test"
        (package_dir / ".nupkg.metadata").write_text(json.dumps({"contentHash": content_hash}), encoding="utf-8")
        raw_sha512 = base64.b64encode(hashlib.sha512(archive_bytes).digest()).decode("ascii")
        self.archive.with_suffix(".nupkg.sha512").write_text(raw_sha512, encoding="ascii")
        self.lock = self.root / "packages.lock.json"
        self.lock.write_text(json.dumps({"dependencies": {"net10.0": {
            "GoodPkg": {"resolved": "1.2.3", "contentHash": content_hash},
        }}}), encoding="utf-8")
        self.deps = self.root / "MaiksB.Studio.deps.json"
        self.deps.write_text(json.dumps({
            "runtimeTarget": {"name": ".NETCoreApp,Version=v10.0/linux-x64"},
            "targets": {".NETCoreApp,Version=v10.0/linux-x64": {
                "GoodPkg/1.2.3": {"runtime": {"lib/net10.0/Good.dll": {}}},
                "MaiksB.Studio/0.1.0": {
                    "runtime": {"MaiksB.Studio.dll": {}},
                    "resources": {"en/MaiksB.Studio.resources.dll": {"locale": "en"}},
                },
                "MaiksB.Studio.Core/0.1.0": {"runtime": {"MaiksB.Studio.Core.dll": {}}},
                "MaiksB.Studio.Infrastructure/0.1.0": {"runtime": {"MaiksB.Studio.Infrastructure.dll": {}}},
            }},
            "libraries": {
                "GoodPkg/1.2.3": {"type": "package"},
                "MaiksB.Studio/0.1.0": {"type": "project"},
                "MaiksB.Studio.Core/0.1.0": {"type": "project"},
                "MaiksB.Studio.Infrastructure/0.1.0": {"type": "project"},
            },
        }), encoding="utf-8")
        for name, content in {
            "Good.dll": b"package asset",
            "MaiksB.Studio.dll": b"project assembly",
            "MaiksB.Studio.Core.dll": b"core assembly",
            "MaiksB.Studio.Infrastructure.dll": b"infrastructure assembly",
            "MaiksB.Studio.Core.pdb": b"core symbols",
            "MaiksB.Studio.Core.xml": b"core docs",
            "MaiksB.Studio.Infrastructure.pdb": b"infrastructure symbols",
            "MaiksB.Studio.Infrastructure.xml": b"infrastructure docs",
            "en/MaiksB.Studio.resources.dll": b"english resource",
            "MaiksB.Studio.pdb": b"project symbols",
            "MaiksB.Studio.xml": b"project docs",
            "MaiksB.Studio.deps.json": b"host deps",
            "MaiksB.Studio.runtimeconfig.json": b"host runtime config",
        }.items():
            output = self.output / name
            output.parent.mkdir(parents=True, exist_ok=True)
            output.write_bytes(content)
        self.manifest = self.root / "inventory.json"
        self.provider = lambda archives: {str(path.resolve()): content_hash for path in archives}

    def tearDown(self):
        self.temporary.cleanup()

    def create(self):
        return inventory.create_inventory(
            self.output, self.deps, [self.lock], self.package_root, "synthetic-revision",
            "synthetic-tool-revision", "10.0.404",
            content_hash_provider=self.provider,
        )

    def test_create_accepts_expected_package_and_explicit_project_files(self):
        result = self.create()
        records = {entry["path"]: entry for entry in result["files"]}
        origins = {path: entry["origin"]["kind"] for path, entry in records.items()}
        self.assertEqual(origins["Good.dll"], "nuget-package-asset")
        self.assertEqual(origins["MaiksB.Studio.dll"], "project-asset")
        self.assertEqual(len(result["files"]), 13)
        package = records["Good.dll"]["origin"]["matches"][0]
        self.assertEqual(package["computedNuGetContentHashSha512Base64"], package["cacheMetadataContentHashSha512Base64"])
        self.assertIn("completePackageArchiveSha256", package)

    def test_create_rejects_computed_nuget_hash_that_differs_from_lock(self):
        wrong_hash = lambda archives: {str(path.resolve()): "wrong-calculated-value" for path in archives}
        with self.assertRaisesRegex(inventory.InventoryError, "Computed NuGet content hash does not match lockfile"):
            inventory.create_inventory(self.output, self.deps, [self.lock], self.package_root,
                                       "synthetic-revision", "synthetic-tool-revision", "10.0.404",
                                       content_hash_provider=wrong_hash)

    def test_create_rejects_cache_metadata_that_differs_from_computed_hash(self):
        metadata_path = self.archive.parent / ".nupkg.metadata"
        metadata_path.write_text(json.dumps({"contentHash": "wrong-cache-metadata-value"}), encoding="utf-8")
        with self.assertRaisesRegex(inventory.InventoryError, "cache metadata content hash differs from computed hash"):
            self.create()

    def test_create_rejects_changed_package_asset_bytes(self):
        (self.output / "Good.dll").write_bytes(b"altered package asset")
        with self.assertRaisesRegex(inventory.InventoryError, "Publish bytes do not match every selected package asset"):
            self.create()

    def test_create_rejects_missing_package_asset(self):
        (self.output / "Good.dll").unlink()
        with self.assertRaisesRegex(inventory.InventoryError, r"missing package assets=\['Good.dll'\]"):
            self.create()

    def test_create_rejects_unknown_output_file(self):
        (self.output / "unmapped.bin").write_bytes(b"unknown output")
        with self.assertRaisesRegex(inventory.InventoryError, r"unknown output files=\['unmapped.bin'\]"):
            self.create()

    def test_verify_rejects_a_tampered_file(self):
        self.manifest.write_text(json.dumps({"files": [{
            "path": "MaiksB.Studio.dll",
            "sizeBytes": len((self.output / "MaiksB.Studio.dll").read_bytes()),
            "sha256": inventory.sha256((self.output / "MaiksB.Studio.dll").read_bytes()),
        }]}), encoding="utf-8")
        (self.output / "MaiksB.Studio.dll").write_bytes(b"tampered project output")
        with self.assertRaisesRegex(inventory.InventoryError, "changed="):
            inventory.verify_inventory(self.output, self.manifest)


if __name__ == "__main__":
    unittest.main()
