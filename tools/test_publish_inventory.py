"""Negative controls for the Linux publish inventory verifier."""

import importlib.util
import json
import tempfile
import unittest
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
        self.file = self.output / "MaiksB.Studio.dll"
        self.file.write_bytes(b"expected project output")
        self.manifest = self.root / "inventory.json"
        self.manifest.write_text(json.dumps({"files": [{
            "path": "MaiksB.Studio.dll",
            "sizeBytes": len(self.file.read_bytes()),
            "sha256": inventory.sha256(self.file.read_bytes()),
        }]}), encoding="utf-8")

    def tearDown(self):
        self.temporary.cleanup()

    def test_exact_inventory_is_accepted(self):
        inventory.verify_inventory(self.output, self.manifest)

    def test_tampered_delivered_file_is_rejected(self):
        self.file.write_bytes(b"tampered project output")
        with self.assertRaisesRegex(inventory.InventoryError, "changed="):
            inventory.verify_inventory(self.output, self.manifest)

    def test_unknown_delivered_file_is_rejected(self):
        (self.output / "unmapped.bin").write_bytes(b"unknown output")
        with self.assertRaisesRegex(inventory.InventoryError, "unknown="):
            inventory.verify_inventory(self.output, self.manifest)


if __name__ == "__main__":
    unittest.main()
