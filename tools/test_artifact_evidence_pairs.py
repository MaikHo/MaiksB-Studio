"""Focused consistency checks for the versioned Issue #11 evidence pairs."""

from __future__ import annotations

import json
from pathlib import Path
import unittest


ROOT = Path(__file__).resolve().parents[1]
PAIR_MAP = "docs/evidence/issue-11-artifact-evidence-pairs.json"
EXPECTED = {
    "linux-x64": (
        "docs/evidence/issue-11-linux-x64-publish-inventory-b6062a5.json",
        "docs/evidence/issue-11-linux-x64-artifact.spdx.json", 51, 39,
    ),
    "win-x64": (
        "docs/evidence/issue-11-win-x64-publish-inventory.json",
        "docs/evidence/issue-11-win-x64-artifact.spdx.json", 52, 40,
    ),
    "osx-arm64": (
        "docs/evidence/issue-11-osx-arm64-publish-inventory.json",
        "docs/evidence/issue-11-osx-arm64-artifact.spdx.json", 52, 40,
    ),
    "osx-x64": (
        "docs/evidence/issue-11-osx-x64-publish-inventory.json",
        "docs/evidence/issue-11-osx-x64-artifact.spdx.json", 52, 40,
    ),
}


class EvidencePairError(ValueError):
    """A historical inventory and SPDX delivery document do not match."""


def read_evidence(path: str) -> dict:
    return json.loads((ROOT / path).read_text(encoding="utf-8"))


def sha256(file_record: dict) -> str:
    return next(
        item["checksumValue"] for item in file_record["checksums"]
        if item["algorithm"] == "SHA256"
    )


def validate_pair(pair: dict) -> tuple[int, int]:
    """Compare inventory files to SPDX delivery members, not source members."""
    rid = pair["rid"]
    inventory = read_evidence(pair["inventory"])
    document = read_evidence(pair["spdx"])
    if inventory["artifact"]["rid"] != rid:
        raise EvidencePairError(f"Inventar-RID passt nicht zu {rid}")
    if document["name"] != f"MaiksB-Studio-{rid}-artifact-file-evidence":
        raise EvidencePairError(f"SPDX-RID passt nicht zu {rid}")

    artifact = next(p for p in document["packages"] if p["SPDXID"] == "SPDXRef-Artifact")
    files = {f["SPDXID"]: f for f in document["files"]}
    contains = [
        r["relatedSpdxElement"] for r in document["relationships"]
        if r["relationshipType"] == "CONTAINS" and r["spdxElementId"] == artifact["SPDXID"]
    ]
    contained_ids = set(contains)
    if len(contained_ids) != len(contains):
        raise EvidencePairError(f"CONTAINS-Dateireferenz doppelt für {rid}")
    delivery_records = [files[item] for item in contains]
    delivered = {f["fileName"][2:]: f for f in delivery_records}
    inventory_records = inventory["files"]
    published = {f["path"]: f["sha256"] for f in inventory_records}
    if len(published) != len(inventory_records) or len(delivered) != len(delivery_records):
        raise EvidencePairError(f"Dateipfad doppelt in Evidenz für {rid}")
    if not set(published).issubset(delivered):
        raise EvidencePairError(f"Publishpfad fehlt in der SPDX-Liefermenge für {rid}")
    if len(delivered) - len(published) != 14:
        raise EvidencePairError(f"SPDX-Liefermenge enthält nicht genau 14 Beilagen für {rid}")
    for path, expected_hash in published.items():
        if sha256(delivered[path]) != expected_hash:
            raise EvidencePairError(f"Publish-SHA-256 stimmt nicht für {rid}: {path}")

    source_ids = set(files) - contained_ids
    copies = [r for r in document["relationships"] if r["relationshipType"] == "COPY_OF"]
    if len(copies) != EXPECTED[rid][3]:
        raise EvidencePairError(f"COPY_OF-Anzahl stimmt nicht für {rid}")
    copy_pairs = {(r["spdxElementId"], r["relatedSpdxElement"]) for r in copies}
    if len(copy_pairs) != len(copies):
        raise EvidencePairError(f"COPY_OF-Beziehung doppelt für {rid}")
    for copy in copies:
        delivered_id, source_id = copy["spdxElementId"], copy["relatedSpdxElement"]
        if delivered_id not in contained_ids or source_id not in source_ids:
            raise EvidencePairError(f"COPY_OF trennt Liefer- und Quellmitglied nicht für {rid}")
        if sha256(files[delivered_id]) != sha256(files[source_id]):
            raise EvidencePairError(f"COPY_OF-SHA-256 stimmt nicht für {rid}")
    return len(published), len(copies)


class ArtifactEvidencePairTests(unittest.TestCase):
    def setUp(self):
        self.pair_map = read_evidence(PAIR_MAP)

    def test_documented_pairs_match_publish_paths_and_copy_hashes(self):
        self.assertEqual(self.pair_map["schemaVersion"], 1)
        pairs = self.pair_map["pairs"]
        self.assertEqual({pair["rid"] for pair in pairs}, set(EXPECTED))
        for pair in pairs:
            inventory, spdx, file_count, copy_count = EXPECTED[pair["rid"]]
            self.assertEqual((pair["inventory"], pair["spdx"]), (inventory, spdx))
            self.assertEqual(validate_pair(pair), (file_count, copy_count))

    def test_old_generic_linux_inventory_is_rejected(self):
        linux = next(p for p in self.pair_map["pairs"] if p["rid"] == "linux-x64")
        wrong = dict(linux, inventory="docs/evidence/issue-11-linux-x64-publish-inventory.json")
        good_files = {f["path"]: f["sha256"] for f in read_evidence(linux["inventory"])["files"]}
        wrong_files = {f["path"]: f["sha256"] for f in read_evidence(wrong["inventory"])["files"]}
        self.assertEqual(set(good_files), set(wrong_files))
        self.assertEqual(len(good_files), 51)
        self.assertEqual(sum(good_files[p] != wrong_files[p] for p in good_files), 8)
        with self.assertRaisesRegex(EvidencePairError, "Publish-SHA-256 stimmt nicht"):
            validate_pair(wrong)

    def test_synthetically_crossed_spdx_pair_is_rejected(self):
        linux = next(p for p in self.pair_map["pairs"] if p["rid"] == "linux-x64")
        wrong = dict(linux, spdx="docs/evidence/issue-11-win-x64-artifact.spdx.json")
        with self.assertRaisesRegex(EvidencePairError, "SPDX-RID passt nicht"):
            validate_pair(wrong)
