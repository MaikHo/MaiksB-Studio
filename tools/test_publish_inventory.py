"""Creation and verification controls for the local publish inventory."""

import base64
import hashlib
import importlib.util
import json
import subprocess
import sys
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
            package.writestr("runtimes/win-x64/native/GoodNative.dll", b"windows native asset")
            package.writestr("runtimes/osx-arm64/native/libGoodNative.dylib", b"macOS arm64 native asset")
            package.writestr("runtimes/osx-x64/native/libGoodNative.dylib", b"macOS x64 native asset")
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
                "GoodPkg/1.2.3": {
                    "runtime": {"lib/net10.0/Good.dll": {}},
                    "runtimeTargets": {
                        "runtimes/win-x64/native/GoodNative.dll": {
                            "rid": "win-x64", "assetType": "native",
                        },
                        "runtimes/osx-arm64/native/libGoodNative.dylib": {
                            "rid": "osx-arm64", "assetType": "native",
                        },
                        "runtimes/osx-x64/native/libGoodNative.dylib": {
                            "rid": "osx-x64", "assetType": "native",
                        },
                    },
                },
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

    def create(self, rid="linux-x64"):
        return inventory.create_inventory(
            self.output, self.deps, [self.lock], self.package_root, "synthetic-revision",
            "synthetic-tool-revision", "10.0.404",
            content_hash_provider=self.provider,
            rid=rid,
        )

    def set_deps_rid(self, rid):
        data = json.loads(self.deps.read_text(encoding="utf-8"))
        old_target = data["runtimeTarget"]["name"]
        new_target = f".NETCoreApp,Version=v10.0/{rid}"
        data["runtimeTarget"]["name"] = new_target
        data["targets"][new_target] = data["targets"].pop(old_target)
        self.deps.write_text(json.dumps(data), encoding="utf-8")

    def set_deps_framework(self, framework):
        data = json.loads(self.deps.read_text(encoding="utf-8"))
        old_target = data["runtimeTarget"]["name"]
        rid = old_target.rsplit("/", 1)[1]
        new_target = f"{framework}/{rid}"
        data["runtimeTarget"]["name"] = new_target
        data["targets"][new_target] = data["targets"].pop(old_target)
        self.deps.write_text(json.dumps(data), encoding="utf-8")

    def test_create_accepts_expected_package_and_explicit_project_files(self):
        result = self.create()
        records = {entry["path"]: entry for entry in result["files"]}
        origins = {path: entry["origin"]["kind"] for path, entry in records.items()}
        self.assertEqual(origins["Good.dll"], "nuget-package-asset")
        self.assertEqual(origins["MaiksB.Studio.dll"], "project-asset")
        self.assertEqual(len(result["files"]), 13)
        self.assertEqual(result["artifact"]["rid"], "linux-x64")
        self.assertNotIn("GoodNative.dll", {entry["path"] for entry in result["files"]})
        package = records["Good.dll"]["origin"]["matches"][0]
        self.assertEqual(package["computedNuGetContentHashSha512Base64"], package["cacheMetadataContentHashSha512Base64"])
        self.assertIn("completePackageArchiveSha256", package)

    def test_create_accepts_explicit_win_x64_target_and_native_asset(self):
        self.set_deps_rid("win-x64")
        (self.output / "GoodNative.dll").write_bytes(b"windows native asset")
        result = self.create(rid="win-x64")
        records = {entry["path"]: entry for entry in result["files"]}
        self.assertEqual(result["artifact"]["rid"], "win-x64")
        self.assertEqual(len(records), 14)
        native = records["GoodNative.dll"]["origin"]
        self.assertEqual(native["kind"], "nuget-package-asset")
        self.assertEqual(native["matches"][0]["archiveEntry"], "runtimes/win-x64/native/GoodNative.dll")

    def test_create_rejects_win_rid_when_deps_select_linux(self):
        expected = r"Expected the exact \.NETCoreApp,Version=v10\.0/win-x64 runtime target"
        with self.assertRaisesRegex(inventory.InventoryError, expected):
            self.create(rid="win-x64")

    def test_create_rejects_wrong_framework_with_correct_win_rid(self):
        self.set_deps_rid("win-x64")
        self.set_deps_framework(".NETCoreApp,Version=v9.0")
        expected = r"Expected the exact \.NETCoreApp,Version=v10\.0/win-x64 runtime target"
        with self.assertRaisesRegex(inventory.InventoryError, expected):
            self.create(rid="win-x64")

    def test_create_accepts_explicit_osx_arm64_target_and_native_asset(self):
        self.set_deps_rid("osx-arm64")
        (self.output / "libGoodNative.dylib").write_bytes(b"macOS arm64 native asset")
        result = self.create(rid="osx-arm64")
        records = {entry["path"]: entry for entry in result["files"]}
        self.assertEqual(result["artifact"]["rid"], "osx-arm64")
        self.assertEqual(len(records), 14)
        native = records["libGoodNative.dylib"]["origin"]
        self.assertEqual(native["kind"], "nuget-package-asset")
        self.assertEqual(native["matches"][0]["archiveEntry"], "runtimes/osx-arm64/native/libGoodNative.dylib")

    def test_create_rejects_osx_arm64_when_deps_select_another_rid_or_framework(self):
        expected = r"Expected the exact \.NETCoreApp,Version=v10\.0/osx-arm64 runtime target"
        with self.assertRaisesRegex(inventory.InventoryError, expected):
            self.create(rid="osx-arm64")

        self.set_deps_rid("osx-arm64")
        self.set_deps_framework(".NETCoreApp,Version=v9.0")
        with self.assertRaisesRegex(inventory.InventoryError, expected):
            self.create(rid="osx-arm64")

    def test_osx_arm64_rejects_missing_or_changed_native_asset(self):
        self.set_deps_rid("osx-arm64")
        with self.assertRaisesRegex(inventory.InventoryError, r"missing package assets=\['libGoodNative.dylib'\]"):
            self.create(rid="osx-arm64")

        (self.output / "libGoodNative.dylib").write_bytes(b"changed macOS arm64 asset")
        with self.assertRaisesRegex(inventory.InventoryError, "Publish bytes do not match every selected package asset"):
            self.create(rid="osx-arm64")

    def test_create_accepts_explicit_osx_x64_target_and_native_asset(self):
        self.set_deps_rid("osx-x64")
        (self.output / "libGoodNative.dylib").write_bytes(b"macOS x64 native asset")
        result = self.create(rid="osx-x64")
        records = {entry["path"]: entry for entry in result["files"]}
        self.assertEqual(result["artifact"]["rid"], "osx-x64")
        self.assertEqual(len(records), 14)
        native = records["libGoodNative.dylib"]["origin"]
        self.assertEqual(native["kind"], "nuget-package-asset")
        self.assertEqual(native["matches"][0]["archiveEntry"], "runtimes/osx-x64/native/libGoodNative.dylib")

    def test_create_rejects_osx_x64_when_deps_select_another_rid_or_framework(self):
        expected = r"Expected the exact \.NETCoreApp,Version=v10\.0/osx-x64 runtime target"
        with self.assertRaisesRegex(inventory.InventoryError, expected):
            self.create(rid="osx-x64")

        self.set_deps_rid("osx-x64")
        self.set_deps_framework(".NETCoreApp,Version=v9.0")
        with self.assertRaisesRegex(inventory.InventoryError, expected):
            self.create(rid="osx-x64")

    def test_osx_x64_rejects_missing_or_changed_native_asset(self):
        self.set_deps_rid("osx-x64")
        with self.assertRaisesRegex(inventory.InventoryError, r"missing package assets=\['libGoodNative.dylib'\]"):
            self.create(rid="osx-x64")

        (self.output / "libGoodNative.dylib").write_bytes(b"changed macOS x64 asset")
        with self.assertRaisesRegex(inventory.InventoryError, "Publish bytes do not match every selected package asset"):
            self.create(rid="osx-x64")

    def test_create_rejects_unsupported_rid(self):
        with self.assertRaisesRegex(inventory.InventoryError, "Unsupported RID: linux-arm64"):
            self.create(rid="linux-arm64")

    def test_cli_rejects_rid_outside_explicit_supported_set(self):
        completed = subprocess.run(
            [
                sys.executable, str(Path(inventory.__file__)), "create",
                "--publish-dir", str(self.output), "--deps", str(self.deps),
                "--lock", str(self.lock), "--packages-root", str(self.package_root),
                "--source-revision", "synthetic-revision",
                "--inventory-tool-revision", "synthetic-tool-revision",
                "--dotnet-sdk-version", "10.0.404", "--rid", "linux-arm64",
                "--output", str(self.manifest),
            ],
            check=False, capture_output=True, text=True,
        )
        self.assertEqual(completed.returncode, 2)
        self.assertIn("invalid choice: 'linux-arm64'", completed.stderr)
        self.assertIn("{linux-x64,win-x64,osx-arm64,osx-x64}", completed.stderr)

    def test_win_x64_rejects_missing_windows_native_asset(self):
        self.set_deps_rid("win-x64")
        with self.assertRaisesRegex(inventory.InventoryError, r"missing package assets=\['GoodNative.dll'\]"):
            self.create(rid="win-x64")

    def test_win_x64_rejects_changed_windows_native_asset(self):
        self.set_deps_rid("win-x64")
        (self.output / "GoodNative.dll").write_bytes(b"altered windows native asset")
        with self.assertRaisesRegex(inventory.InventoryError, "Publish bytes do not match every selected package asset"):
            self.create(rid="win-x64")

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
