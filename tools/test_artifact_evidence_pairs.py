"""Focused consistency checks for the versioned Issue #11 evidence pairs."""

from __future__ import annotations

from collections import Counter
from copy import deepcopy
import json
from pathlib import Path
import unittest

from tools.verify_local_linux_artifact_zip import _validate_evidence_binding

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


def validate_pair(
    pair: dict,
    *,
    inventory_data: dict | None = None,
    document_data: dict | None = None,
) -> tuple[int, int]:
    """Compare inventory files to SPDX delivery members, not source members."""
    rid = pair["rid"]
    inventory = inventory_data if inventory_data is not None else read_evidence(pair["inventory"])
    document = document_data if document_data is not None else read_evidence(pair["spdx"])
    if inventory["artifact"]["rid"] != rid:
        raise EvidencePairError(f"Inventar-RID passt nicht zu {rid}")
    if document["name"] != f"MaiksB-Studio-{rid}-artifact-file-evidence":
        raise EvidencePairError(f"SPDX-RID passt nicht zu {rid}")

    artifact = next(p for p in document["packages"] if p["SPDXID"] == "SPDXRef-Artifact")
    files = {f["SPDXID"]: f for f in document["files"]}
    packages = {p["SPDXID"]: p for p in document["packages"]}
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
    package_contains: dict[str, list[str]] = {}
    for relationship in document["relationships"]:
        if (relationship["relationshipType"] == "CONTAINS" and
                relationship["spdxElementId"] in packages):
            package_contains.setdefault(relationship["relatedSpdxElement"], []).append(
                relationship["spdxElementId"]
            )

    expected_origins = []
    for record in inventory_records:
        origin = record.get("origin", {})
        if origin.get("kind") != "nuget-package-asset":
            continue
        matches = origin.get("matches", [])
        if not matches:
            raise EvidencePairError(f"Inventar-Paketasset ohne origin.matches für {rid}: {record['path']}")
        for match in matches:
            expected_origins.append((
                match["packageId"],
                match["version"],
                match["archiveEntry"],
                record["path"],
                record["sha256"],
            ))

    actual_origins = []
    for copy in copies:
        delivered_id, source_id = copy["spdxElementId"], copy["relatedSpdxElement"]
        if delivered_id not in contained_ids or source_id not in source_ids:
            raise EvidencePairError(f"COPY_OF trennt Liefer- und Quellmitglied nicht für {rid}")
        delivered_file = files[delivered_id]
        source_file = files[source_id]
        delivered_hash = sha256(delivered_file)
        source_hash = sha256(source_file)
        if delivered_hash != source_hash:
            raise EvidencePairError(f"COPY_OF-SHA-256 stimmt nicht für {rid}")
        owners = package_contains.get(source_id, [])
        if len(owners) != 1 or owners[0] not in packages:
            raise EvidencePairError(f"COPY_OF-Quellmitglied hat keine eindeutige Paketzuordnung für {rid}")
        owner = packages[owners[0]]
        actual_origins.append((
            owner["name"],
            owner["versionInfo"],
            source_file["fileName"].removeprefix("./"),
            delivered_file["fileName"].removeprefix("./"),
            source_hash,
        ))

    if Counter(actual_origins) != Counter(expected_origins):
        raise EvidencePairError(f"COPY_OF-Herkunft stimmt nicht mit origin.matches überein für {rid}")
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

    def test_zip_verifier_accepts_only_each_versioned_rid_inventory_spdx_identity(self):
        for pair in self.pair_map["pairs"]:
            with self.subTest(rid=pair["rid"]):
                _validate_evidence_binding(
                    pair["rid"], ROOT / pair["inventory"], ROOT / pair["spdx"],
                )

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

    def test_copy_of_origin_must_match_inventory_metadata(self):
        linux = next(p for p in self.pair_map["pairs"] if p["rid"] == "linux-x64")
        inventory = read_evidence(linux["inventory"])
        original = read_evidence(linux["spdx"])
        self.assertEqual(validate_pair(linux, inventory_data=inventory, document_data=original), (51, 39))

        def first_copy(document):
            return next(r for r in document["relationships"] if r["relationshipType"] == "COPY_OF")

        def assert_unchanged_hashes_and_count(document):
            copy = first_copy(document)
            files = {f["SPDXID"]: f for f in document["files"]}
            self.assertEqual(sha256(files[copy["spdxElementId"]]), sha256(files[copy["relatedSpdxElement"]]))
            self.assertEqual(sum(r["relationshipType"] == "COPY_OF" for r in document["relationships"]), 39)

        wrong_archive_member = deepcopy(original)
        copy = first_copy(wrong_archive_member)
        source = next(f for f in wrong_archive_member["files"] if f["SPDXID"] == copy["relatedSpdxElement"])
        source["fileName"] = "./lib/net8.0/synthetically-wrong-member.dll"
        assert_unchanged_hashes_and_count(wrong_archive_member)
        with self.assertRaisesRegex(EvidencePairError, "COPY_OF-Herkunft"):
            validate_pair(linux, inventory_data=inventory, document_data=wrong_archive_member)

        wrong_package_owner = deepcopy(original)
        copy = first_copy(wrong_package_owner)
        source_id = copy["relatedSpdxElement"]
        owner_edge = next(
            r for r in wrong_package_owner["relationships"]
            if r["relationshipType"] == "CONTAINS" and
            r["spdxElementId"].startswith("SPDXRef-NuGet-") and
            r["relatedSpdxElement"] == source_id
        )
        wrong_owner = next(
            p for p in wrong_package_owner["packages"]
            if p["SPDXID"].startswith("SPDXRef-NuGet-") and p["SPDXID"] != owner_edge["spdxElementId"]
        )
        owner_edge["spdxElementId"] = wrong_owner["SPDXID"]
        assert_unchanged_hashes_and_count(wrong_package_owner)
        with self.assertRaisesRegex(EvidencePairError, "COPY_OF-Herkunft"):
            validate_pair(linux, inventory_data=inventory, document_data=wrong_package_owner)
