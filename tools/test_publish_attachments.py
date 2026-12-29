"""Focused tests for the separate license/notice staging check."""

import hashlib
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

    def copy_attachments(self, destination):
        for relative_path in attachments.REQUIRED_ATTACHMENTS:
            target = destination / relative_path
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(REPOSITORY_ROOT / relative_path, target)

    def run_cli(self, source_root, staging_root):
        return subprocess.run(
            [sys.executable, str(TOOL), "--source-root", str(source_root),
             "--staging-dir", str(staging_root)],
            check=False, capture_output=True, text=True,
        )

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

    def test_avalonia_native_license_matches_pinned_upstream_bytes_and_copyright(self):
        relative_path = "licenses/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt"
        source_bytes = (REPOSITORY_ROOT / relative_path).read_bytes()
        self.assertEqual(len(source_bytes), 1096)
        self.assertEqual(
            hashlib.sha256(source_bytes).hexdigest(),
            "213814d306090074d234d760239ff0f67eb9b8d20eefb4d5631bb39dbe0b769b",
        )
        self.assertIn(b"Copyright (c) AvaloniaUI O\xc3\x9c\nAll Rights Reserved", source_bytes)
        generic_mit = (REPOSITORY_ROOT / "licenses/MIT.txt").read_bytes()
        self.assertIn(b"Copyright (c) <year> <copyright holders>", generic_mit)
        self.assertNotEqual(source_bytes, generic_mit)
        self.assertEqual(source_bytes, (self.staging / relative_path).read_bytes())

    def test_avaloniaedit_license_and_origin_notices_are_pinned_and_required(self):
        expected = {
            "licenses/AvaloniaEdit-11.3.0-LICENSE.txt": "8a13531b616df7e9cd5d58bd8588da2288e14fab9e6785d1aead5c87e0a507d0",
            "licenses/AvaloniaEdit-11.3.0-THIRD-PARTY-NOTICES.txt": "0bcf46de1b6d971c50b53464552035715c104b21df6fee6a72f180bda0f6153d",
        }
        for path, digest in expected.items():
            with self.subTest(path=path):
                self.assertEqual(hashlib.sha256((REPOSITORY_ROOT / path).read_bytes()).hexdigest(), digest)
                (self.staging / path).unlink()
                with self.assertRaisesRegex(attachments.AttachmentError, "Staged attachment is missing"):
                    attachments.verify_attachments(REPOSITORY_ROOT, self.staging)
                shutil.copyfile(REPOSITORY_ROOT / path, self.staging / path)

    def test_rejects_missing_avalonia_native_license_attachment(self):
        relative_path = "licenses/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt"
        (self.staging / relative_path).unlink()
        with self.assertRaisesRegex(
            attachments.AttachmentError,
            f"Staged attachment is missing: {relative_path}",
        ):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_rejects_changed_avalonia_native_license_attachment(self):
        relative_path = "licenses/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt"
        (self.staging / relative_path).write_bytes(b"synthetic changed Avalonia license bytes")
        with self.assertRaisesRegex(
            attachments.AttachmentError,
            f"Staged attachment bytes differ from source: {relative_path}",
        ):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_rejects_misplaced_avalonia_native_license_attachment(self):
        original = self.staging / "licenses/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt"
        misplaced = self.staging / "elsewhere/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt"
        misplaced.parent.mkdir()
        original.replace(misplaced)
        with self.assertRaisesRegex(
            attachments.AttachmentError,
            "misplaced: elsewhere/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt",
        ):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_skia_harfbuzz_macos_license_matches_pinned_archive_bytes(self):
        relative_path = "licenses/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt"
        source_bytes = (REPOSITORY_ROOT / relative_path).read_bytes()
        self.assertEqual(len(source_bytes), 1129)
        self.assertEqual(source_bytes.count(b"\r\n"), 19)
        self.assertEqual(source_bytes.count(b"\n"), 19)
        self.assertEqual(
            hashlib.sha256(source_bytes).hexdigest(),
            "89101e35a8c66fd4d6dffc1763259161d35cb564c169714ec227a768c89f2938",
        )
        self.assertTrue(source_bytes.startswith(
            b"Copyright (c) 2015-2016 Xamarin, Inc.\r\n"
            b"Copyright (c) 2017-2018 Microsoft Corporation.\r\n"
        ))
        generic_mit = (REPOSITORY_ROOT / "licenses/MIT.txt").read_bytes()
        self.assertIn(b"Copyright (c) <year> <copyright holders>", generic_mit)
        self.assertNotEqual(source_bytes, generic_mit)
        self.assertEqual(source_bytes, (self.staging / relative_path).read_bytes())

    def test_rejects_missing_skia_harfbuzz_macos_license_attachment(self):
        relative_path = "licenses/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt"
        (self.staging / relative_path).unlink()
        with self.assertRaisesRegex(
            attachments.AttachmentError,
            f"Staged attachment is missing: {relative_path}",
        ):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_rejects_changed_skia_harfbuzz_macos_license_attachment(self):
        relative_path = "licenses/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt"
        (self.staging / relative_path).write_bytes(b"synthetic changed Skia/HarfBuzz license bytes")
        with self.assertRaisesRegex(
            attachments.AttachmentError,
            f"Staged attachment bytes differ from source: {relative_path}",
        ):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_rejects_misplaced_skia_harfbuzz_macos_license_attachment(self):
        original = self.staging / "licenses/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt"
        misplaced = self.staging / "elsewhere/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt"
        misplaced.parent.mkdir()
        original.replace(misplaced)
        with self.assertRaisesRegex(
            attachments.AttachmentError,
            "misplaced: elsewhere/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt",
        ):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_webp_patent_notice_is_pinned_and_required(self):
        relative_path = "licenses/libwebp-ca332209-PATENTS.txt"
        source = REPOSITORY_ROOT / relative_path
        self.assertIn(relative_path, attachments.REQUIRED_ATTACHMENTS)
        self.assertEqual(len(source.read_bytes()), 1436)
        self.assertEqual(
            hashlib.sha256(source.read_bytes()).hexdigest(),
            "cc3273e0694ea5896145e0677699b53471b03ea43021ddc50e7923fbb9f5023c",
        )
        target = self.staging / relative_path
        target.unlink()
        with self.assertRaisesRegex(attachments.AttachmentError, "Staged attachment is missing"):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)
        target.write_bytes(b"synthetic changed patent notice")
        with self.assertRaisesRegex(attachments.AttachmentError, "bytes differ from source"):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)
        shutil.copyfile(source, target)
        attachments.verify_attachments(REPOSITORY_ROOT, self.staging)

    def test_gifcodec_license_notices_are_pinned_and_required(self):
        relative_path = "licenses/libgifcodec-d06d2a6d-LICENSE.txt"
        source = REPOSITORY_ROOT / relative_path
        source_bytes = source.read_bytes()
        self.assertIn(relative_path, attachments.REQUIRED_ATTACHMENTS)
        self.assertEqual(len(source_bytes), 4996)
        self.assertEqual(
            hashlib.sha256(source_bytes).hexdigest(),
            "d56bafdaeaa793331a29e9766b7efe66524c98533da798a57201e291863ef625",
        )
        self.assertIn(b"Copyright 2019 Google LLC. All rights reserved.", source_bytes)
        self.assertIn(b"Copyright (C) 2006 Apple Computer, Inc.  All rights reserved.", source_bytes)
        target = self.staging / relative_path
        target.unlink()
        with self.assertRaisesRegex(attachments.AttachmentError, "Staged attachment is missing"):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)
        target.write_bytes(b"synthetic truncated license notice")
        with self.assertRaisesRegex(attachments.AttachmentError, "bytes differ from source"):
            attachments.verify_attachments(REPOSITORY_ROOT, self.staging)
        shutil.copyfile(source, target)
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
        completed = self.run_cli(REPOSITORY_ROOT, self.staging)
        self.assertEqual(completed.returncode, 0, completed.stderr)
        self.assertEqual(completed.stdout, "Attachment verification passed (18 required files).\n")
        self.assertEqual(completed.stderr, "")
        self.assertNotIn("LICENSE", completed.stdout)
        self.assertNotIn("sha256", completed.stdout.lower())
        self.assertNotIn("spdx", completed.stdout.lower())

    def test_command_entrypoint_resolves_dependency_link_offline(self):
        notice_text = (self.staging / "THIRD-PARTY-NOTICES.md").read_text(encoding="utf-8")
        self.assertIn("](DEPENDENCIES.md)", notice_text)

        completed = self.run_cli(REPOSITORY_ROOT, self.staging)
        self.assertEqual(completed.returncode, 0, completed.stderr)
        staged_target = self.staging / "DEPENDENCIES.md"
        self.assertTrue(staged_target.is_file(), "offline DEPENDENCIES.md link target is missing from staging")
        staged_target.resolve().relative_to(self.staging.resolve())
        self.assertEqual(staged_target.read_bytes(), (REPOSITORY_ROOT / "DEPENDENCIES.md").read_bytes())

    def test_command_entrypoint_rejects_missing_dependency_link_target(self):
        staged_target = self.staging / "DEPENDENCIES.md"
        staged_target.unlink(missing_ok=True)

        completed = self.run_cli(REPOSITORY_ROOT, self.staging)
        self.assertEqual(completed.returncode, 1)
        self.assertIn("Staged attachment is missing: DEPENDENCIES.md", completed.stderr)

    def test_command_entrypoint_accepts_real_staging_directory_inside_checkout(self):
        with tempfile.TemporaryDirectory(prefix=".maiksb-attachments-", dir=REPOSITORY_ROOT) as temporary:
            staging = Path(temporary) / "package-attachments"
            self.copy_attachments(staging)
            completed = self.run_cli(REPOSITORY_ROOT, staging)
            self.assertEqual(completed.returncode, 0, completed.stderr)

    def test_command_entrypoint_rejects_identical_roots_and_symlink_aliases(self):
        alias = self.root / "checkout-alias"
        alias.symlink_to(REPOSITORY_ROOT, target_is_directory=True)
        root_pairs = (
            (REPOSITORY_ROOT, REPOSITORY_ROOT),
            (alias, REPOSITORY_ROOT),
            (REPOSITORY_ROOT, alias),
        )
        for source_root, staging_root in root_pairs:
            with self.subTest(source_root=source_root, staging_root=staging_root):
                completed = self.run_cli(source_root, staging_root)
                self.assertEqual(completed.returncode, 1)
                self.assertIn("must be distinct", completed.stderr)

    def test_command_entrypoint_rejects_directory_link_with_no_copied_attachments(self):
        staging = self.root / "linked-staging"
        staging.mkdir()
        shutil.copyfile(REPOSITORY_ROOT / "LICENSE", staging / "LICENSE")
        shutil.copyfile(REPOSITORY_ROOT / "THIRD-PARTY-NOTICES.md", staging / "THIRD-PARTY-NOTICES.md")
        (staging / "licenses").symlink_to(REPOSITORY_ROOT / "licenses", target_is_directory=True)
        completed = self.run_cli(REPOSITORY_ROOT, staging)
        self.assertEqual(completed.returncode, 1)
        self.assertIn("Attachment staging contains a link: licenses", completed.stderr)


if __name__ == "__main__":
    unittest.main()
