"""Focused tests for the separate license/notice staging check."""

import importlib.util
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path


TOOL = Path(__file__).with_name("publish_attachments.py")
SPEC = importlib.util.spec_from_file_location("publish_attachments", TOOL)
attachments = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(attachments)
REPOSITORY_ROOT = TOOL.parent.parent


class PublishAttachmentTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="maiksb-attachments-")
        self.root = Path(self.temporary.name)
        self.staging = self.root / "synthetic-linux-x64-package"
        for relative_path in attachments.REQUIRED_ATTACHMENTS:
            source = REPOSITORY_ROOT / relative_path
            self.assertTrue(source.is_file(), f"versioned fixture missing: {relative_path}")
            destination = self.staging / relative_path
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(source, destination)

    def tearDown(self):
        self.temporary.cleanup()

    def test_explicit_attachment_list_is_versioned_in_this_checkout(self):
        completed = subprocess.run(
            ["git", "-C", str(REPOSITORY_ROOT), "ls-files", "--error-unmatch", "--",
             *attachments.REQUIRED_ATTACHMENTS],
            check=False, capture_output=True, text=True,
        )
        self.assertEqual(completed.returncode, 0, completed.stderr)
        self.assertEqual(set(completed.stdout.splitlines()), set(attachments.REQUIRED_ATTACHMENTS))

    def test_accepts_repository_attachments_copied_to_exact_paths(self):
        attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_rejects_missing_required_attachment(self):
        (self.staging / "LICENSE").unlink()
        with self.assertRaisesRegex(attachments.AttachmentError, "Staged attachment is missing: LICENSE"):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_rejects_changed_required_attachment_bytes(self):
        (self.staging / "licenses/MIT.txt").write_bytes(b"synthetic changed bytes")
        with self.assertRaisesRegex(attachments.AttachmentError, "bytes differ from source: licenses/MIT.txt"):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_rejects_required_attachment_at_wrong_relative_path(self):
        original = self.staging / "licenses/SQLite-Copyright.txt"
        misplaced = self.staging / "elsewhere/SQLite-Copyright.txt"
        misplaced.parent.mkdir()
        original.replace(misplaced)
        with self.assertRaisesRegex(attachments.AttachmentError, "misplaced: elsewhere/SQLite-Copyright.txt"):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_command_entrypoint_reports_only_bounded_success(self):
        completed = subprocess.run(
            [sys.executable, str(TOOL), "--source-root", str(REPOSITORY_ROOT),
             "--staging-dir", str(self.staging)],
            check=False, capture_output=True, text=True,
        )
        self.assertEqual(completed.returncode, 0, completed.stderr)
        self.assertEqual(completed.stdout, "Attachment verification passed (11 required files).\n")
        self.assertEqual(completed.stderr, "")
        self.assertNotIn("LICENSE", completed.stdout)
        self.assertNotIn("sha256", completed.stdout.lower())
        self.assertNotIn("spdx", completed.stdout.lower())


if __name__ == "__main__":
    unittest.main()
