"""Verify required license and notice files in a dedicated local staging tree."""

from __future__ import annotations

import argparse
import os
import stat
import sys
from pathlib import Path


# Explicit current attachment contract reviewed from the trusted checkout.
REQUIRED_ATTACHMENTS = (
    "LICENSE",
    "THIRD-PARTY-NOTICES.md",
    "DEPENDENCIES.md",
    "licenses/ANGLE-License.txt",
    "licenses/Apache-2.0.txt",
    "licenses/AvaloniaUI-Avalonia.Native-11.3.9-LICENSE.txt",
    "licenses/AvaloniaEdit-11.3.0-LICENSE.txt",
    "licenses/AvaloniaEdit-11.3.0-THIRD-PARTY-NOTICES.txt",
    "licenses/BSD-2-Clause.txt",
    "licenses/BSD-3-Clause.txt",
    "licenses/MIT.txt",
    "licenses/ModelContextProtocol-2.4.1-LICENSE.txt",
    "licenses/ModelContextProtocol-2.4.1-THIRD-PARTY-NOTICES.txt",
    "licenses/SQLite-Copyright.txt",
    "licenses/SkiaSharp-HarfBuzz-macOS-2.88.9-8.3.1.1-LICENSE.txt",
    "licenses/SkiaSharp-HarfBuzz-Third-Party-Notices.txt",
    "licenses/libwebp-ca332209-PATENTS.txt",
    "licenses/libgifcodec-d06d2a6d-LICENSE.txt",
)


class AttachmentError(ValueError):
    """A required attachment is missing, misplaced, or differs from source."""


def _read_regular_file(root: Path, relative_path: str, label: str) -> bytes:
    path = root
    try:
        parts = Path(relative_path).parts
        for index, part in enumerate(parts):
            path /= part
            mode = path.lstat().st_mode
            if stat.S_ISLNK(mode):
                raise AttachmentError(f"{label} traverses a link: {relative_path}")
            is_final = index == len(parts) - 1
            if is_final and not stat.S_ISREG(mode):
                raise AttachmentError(f"{label} is not a regular file: {relative_path}")
            if not is_final and not stat.S_ISDIR(mode):
                raise AttachmentError(f"{label} has a non-directory parent: {relative_path}")
        return path.read_bytes()
    except FileNotFoundError:
        raise AttachmentError(f"{label} is missing: {relative_path}") from None
    except OSError as error:
        raise AttachmentError(f"{label} cannot be read: {relative_path}") from error


def _canonical_directory(path: Path, label: str) -> Path:
    try:
        resolved = path.resolve(strict=True)
    except (OSError, RuntimeError) as error:
        raise AttachmentError(f"{label} cannot be resolved") from error
    if not resolved.is_dir():
        raise AttachmentError(f"{label} is not a directory")
    return resolved


def _reject_staging_links(staging_root: Path) -> None:
    # This checks the observed local fixture tree; it is not an atomic TOCTOU guarantee.
    for directory, child_directories, child_files in os.walk(staging_root, followlinks=False):
        parent = Path(directory)
        for name in (*child_directories, *child_files):
            child = parent / name
            if child.is_symlink():
                relative_path = child.relative_to(staging_root).as_posix()
                raise AttachmentError(f"Attachment staging contains a link: {relative_path}")


def verify_attachments(source_root: Path, staging_root: Path) -> None:
    """Require the explicit files at exact relative paths with identical bytes."""
    source_root = _canonical_directory(source_root, "Trusted source checkout")
    staging_path = _canonical_directory(staging_root, "Attachment staging directory")
    if source_root == staging_path:
        raise AttachmentError("Source checkout and attachment staging directory must be distinct")
    if staging_root.is_symlink():
        raise AttachmentError("Attachment staging root must be a real directory")
    staging_root = staging_path
    _reject_staging_links(staging_root)

    required_by_name = {Path(path).name: path for path in REQUIRED_ATTACHMENTS}
    for candidate in sorted(staging_root.rglob("*")):
        if candidate.is_symlink():
            continue
        if not candidate.is_file():
            continue
        relative_path = candidate.relative_to(staging_root).as_posix()
        expected_path = required_by_name.get(candidate.name)
        if expected_path is not None and relative_path != expected_path:
            raise AttachmentError(
                f"Required attachment is misplaced: {relative_path}; expected {expected_path}"
            )

    for relative_path in REQUIRED_ATTACHMENTS:
        source_bytes = _read_regular_file(source_root, relative_path, "Trusted source attachment")
        staged_bytes = _read_regular_file(staging_root, relative_path, "Staged attachment")
        if staged_bytes != source_bytes:
            raise AttachmentError(f"Staged attachment bytes differ from source: {relative_path}")


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-root", type=Path, required=True,
                        help="trusted checkout containing the versioned attachments")
    parser.add_argument("--staging-dir", type=Path, required=True,
                        help="dedicated local attachment staging tree to check")
    args = parser.parse_args(argv)
    try:
        verify_attachments(args.source_root, args.staging_dir)
    except AttachmentError as error:
        print(f"Attachment verification failed: {error}", file=sys.stderr)
        return 1

    # Deliberately emit no manifest, license text, file listing, or digest.
    print(f"Attachment verification passed ({len(REQUIRED_ATTACHMENTS)} required files).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
