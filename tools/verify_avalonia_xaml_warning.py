#!/usr/bin/env python3
"""Build with warnings-as-errors and whitelist only the known Avalonia 11.3.9 XAML URI warning."""

from __future__ import annotations

import argparse
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "src" / "MaiksB.Studio"
PROBE_XAML = PROJECT / "WarningGateProbe.axaml"
PROBE_CODE = PROJECT / "WarningGateProbe.axaml.cs"
ALLOWED_DIAGNOSTICS = {
    ("MainWindow.axaml", "avares://MaiksB.Studio/MainWindow.axaml"),
}
PROBE_DIAGNOSTIC = ("WarningGateProbe.axaml", "avares://MaiksB.Studio/WarningGateProbe.axaml")
DIAGNOSTIC = re.compile(
    r"^(?P<file>.+?\.axaml)\s*:\s*Avalonia (?:warning|error) AVLN3001:\s*"
    r'XAML resource "(?P<uri>[^"]+)"',
    re.IGNORECASE,
)


def diagnostics_from(output: str) -> set[tuple[str, str]]:
    """Collect distinct file/URI pairs; MSBuild prints each warning once and in its summary."""
    diagnostics: set[tuple[str, str]] = set()
    malformed: list[str] = []
    for line in output.splitlines():
        if "AVLN3001" not in line:
            continue
        match = DIAGNOSTIC.search(line.strip())
        if match is None:
            malformed.append(line.strip())
        else:
            diagnostics.add((Path(match.group("file")).name, match.group("uri")))
    if malformed:
        raise ValueError("Unparsed AVLN3001 compiler output:\n" + "\n".join(malformed))
    return diagnostics


def run_build() -> tuple[int, str]:
    command = [
        "dotnet", "build", "MaiksB.Studio.sln", "--configuration", "Release", "--no-restore",
        "-t:Rebuild", "-warnaserror", "-warnnotaserror:AVLN3001",
    ]
    result = subprocess.run(command, cwd=ROOT, text=True, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, check=False)
    print(result.stdout, end="")
    return result.returncode, result.stdout


def check_allowlist(output: str) -> bool:
    found = diagnostics_from(output)
    if found != ALLOWED_DIAGNOSTICS:
        print("AVLN3001 whitelist mismatch.", file=sys.stderr)
        print(f"  allowed: {sorted(ALLOWED_DIAGNOSTICS)}", file=sys.stderr)
        print(f"  found:   {sorted(found)}", file=sys.stderr)
        return False
    print("AVLN3001 gate passed: only MainWindow.axaml / avares://MaiksB.Studio/MainWindow.axaml was reported.")
    return True


def run_negative_probe() -> int:
    if PROBE_XAML.exists() or PROBE_CODE.exists():
        print("Refusing to overwrite an existing XAML warning probe file.", file=sys.stderr)
        return 2

    PROBE_XAML.write_text(
        '<UserControl xmlns="https://github.com/avaloniaui"\n'
        '             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"\n'
        '             x:Class="MaiksB.Studio.WarningGateProbe">\n'
        '  <TextBlock Text="synthetic" />\n'
        '</UserControl>\n', encoding="utf-8")
    PROBE_CODE.write_text(
        "using Avalonia.Controls;\n"
        "namespace MaiksB.Studio;\n"
        "/// <summary>Temporary class for the negative XAML warning gate probe.</summary>\n"
        "public sealed partial class WarningGateProbe : UserControl\n"
        "{\n"
        "    /// <summary>Requires a dependency so the URI loader cannot construct the view.</summary>\n"
        "    public WarningGateProbe(object dependency) => _ = dependency;\n"
        "}\n", encoding="utf-8")
    try:
        exit_code, output = run_build()
        if exit_code != 0:
            print("Synthetic XAML probe build failed before warning classification.", file=sys.stderr)
            return exit_code or 1
        found = diagnostics_from(output)
        expected = ALLOWED_DIAGNOSTICS | {PROBE_DIAGNOSTIC}
        if found != expected:
            print("Synthetic probe did not produce exactly the expected additional AVLN3001 diagnostic.", file=sys.stderr)
            print(f"  expected: {sorted(expected)}", file=sys.stderr)
            print(f"  found:    {sorted(found)}", file=sys.stderr)
            return 1
        if check_allowlist(output):
            print("Warning gate accepted the synthetic warning unexpectedly.", file=sys.stderr)
            return 1
        print("Negative probe passed: the gate rejects a second AVLN3001 from WarningGateProbe.axaml.")
        return 0
    finally:
        PROBE_XAML.unlink(missing_ok=True)
        PROBE_CODE.unlink(missing_ok=True)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--verify", action="store_true", help="strictly rebuild and check the AVLN3001 allowlist")
    mode.add_argument("--negative-probe", action="store_true", help="build an extra synthetic XAML and prove the allowlist rejects it")
    args = parser.parse_args()
    if args.negative_probe:
        return run_negative_probe()

    exit_code, output = run_build()
    if exit_code != 0:
        print("Strict Release build failed.", file=sys.stderr)
        return exit_code
    return 0 if check_allowlist(output) else 1


if __name__ == "__main__":
    raise SystemExit(main())
