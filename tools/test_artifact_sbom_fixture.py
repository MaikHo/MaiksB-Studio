"""Synthetic, test-only proof of file-level SPDX 2.3 artifact modeling.

This is deliberately not a release SBOM generator. It exercises one small
in-memory example using only the Python standard library.
"""

from __future__ import annotations

import hashlib
import io
import json
import unittest
import zipfile


def checksum(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha1_checksum(data: bytes) -> str:
    return hashlib.sha1(data, usedforsecurity=False).hexdigest()


def file_element(spdx_id: str, filename: str, data: bytes) -> dict:
    return {
        "SPDXID": spdx_id,
        "fileName": filename,
        "checksums": [
            {"algorithm": "SHA1", "checksumValue": sha1_checksum(data)},
            {"algorithm": "SHA256", "checksumValue": checksum(data)},
        ],
        "licenseConcluded": "NOASSERTION",
        "licenseInfoInFiles": ["NOASSERTION"],
        "copyrightText": "NOASSERTION",
    }


def relationship(source: str, kind: str, target: str) -> dict:
    return {
        "spdxElementId": source,
        "relationshipType": kind,
        "relatedSpdxElement": target,
    }


def make_synthetic_document(published_asset: bytes | None = None) -> tuple[dict, dict[str, bytes], bytes]:
    """Model real bytes from a temporary NuGet-like archive and output tree."""
    asset = b"synthetic compiled asset\n"
    source_archive = io.BytesIO()
    with zipfile.ZipFile(source_archive, "w", compression=zipfile.ZIP_STORED) as archive:
        archive.writestr("lib/net10.0/Synthetic.dll", asset)

    # Raw publish output and separately staged attachment, then the assembled
    # artifact file set. These names and bytes are wholly synthetic.
    raw_publish = {
        "Synthetic.dll": asset if published_asset is None else published_asset,
        "MaiksB.Studio.deps.json": b'{"fixture":true}\n',
        "MaiksB.Studio.runtimeconfig.json": b'{"fixture":"runtime"}\n',
    }
    attachments = {"LICENSE": b"synthetic attachment\n"}
    artifact_files = {**raw_publish, **attachments}
    archive_member = "lib/net10.0/Synthetic.dll"
    with zipfile.ZipFile(io.BytesIO(source_archive.getvalue())) as archive:
        archive_asset = archive.read(archive_member)

    file_records = [
        file_element(f"SPDXRef-Artifact-{index}", f"./{name}", data)
        for index, (name, data) in enumerate(sorted(artifact_files.items()), start=1)
    ]
    file_records.append(file_element("SPDXRef-NuGet-Asset", f"./{archive_member}", archive_asset))

    artifact_package = {
        "SPDXID": "SPDXRef-Artifact",
        "name": "synthetic-framework-dependent-output",
        "packageFileName": "./synthetic-assembled-output",
        "downloadLocation": "NOASSERTION",
        "filesAnalyzed": True,
        "licenseConcluded": "NOASSERTION",
        "licenseDeclared": "NOASSERTION",
        "copyrightText": "NOASSERTION",
        "primaryPackagePurpose": "APPLICATION",
    }
    nuget_package = {
        "SPDXID": "SPDXRef-NuGet-Synthetic",
        "name": "Synthetic.NuGet",
        "versionInfo": "1.0.0",
        "packageFileName": "Synthetic.NuGet.1.0.0.nupkg",
        "downloadLocation": "NOASSERTION",
        "filesAnalyzed": True,
        "licenseConcluded": "NOASSERTION",
        "licenseDeclared": "NOASSERTION",
        "copyrightText": "NOASSERTION",
        "primaryPackagePurpose": "LIBRARY",
        "externalRefs": [{
            "referenceCategory": "PACKAGE-MANAGER",
            "referenceType": "purl",
            "referenceLocator": "pkg:nuget/Synthetic.NuGet@1.0.0",
        }],
    }
    output_asset_id = next(
        record["SPDXID"] for record in file_records
        if record["fileName"] == "./Synthetic.dll"
    )
    document = {
        "spdxVersion": "SPDX-2.3",
        "dataLicense": "CC0-1.0",
        "SPDXID": "SPDXRef-DOCUMENT",
        "name": "synthetic-artifact-sbom-fixture",
        "documentNamespace": "https://example.invalid/spdx/synthetic-artifact-sbom-fixture",
        "creationInfo": {
            "creators": ["Tool: tools/test_artifact_sbom_fixture.py"],
            "created": "2026-12-08T00:00:00Z",
        },
        "packages": [artifact_package, nuget_package],
        "files": file_records,
        "relationships": [
            relationship("SPDXRef-DOCUMENT", "DESCRIBES", "SPDXRef-Artifact"),
            *[
                relationship("SPDXRef-Artifact", "CONTAINS", record["SPDXID"])
                for record in file_records if record["SPDXID"] != "SPDXRef-NuGet-Asset"
            ],
            relationship("SPDXRef-NuGet-Synthetic", "CONTAINS", "SPDXRef-NuGet-Asset"),
        ],
    }
    if raw_publish["Synthetic.dll"] == archive_asset:
        document["relationships"].append(
            relationship(output_asset_id, "COPY_OF", "SPDXRef-NuGet-Asset")
        )
    return document, artifact_files, archive_asset


class ArtifactSbomFixtureTests(unittest.TestCase):
    def test_spdx_23_fixture_hashes_real_files_and_binds_exact_copy(self):
        document, artifact_files, archive_asset = make_synthetic_document()
        file_records = {item["fileName"]: item for item in document["files"]}

        self.assertEqual(document["spdxVersion"], "SPDX-2.3")
        self.assertEqual(set(file_records), {
            "./LICENSE",
            "./MaiksB.Studio.deps.json",
            "./MaiksB.Studio.runtimeconfig.json",
            "./Synthetic.dll",
            "./lib/net10.0/Synthetic.dll",
        })
        all_file_bytes = {
            **{f"./{path}": data for path, data in artifact_files.items()},
            "./lib/net10.0/Synthetic.dll": archive_asset,
        }
        for path, data in all_file_bytes.items():
            checksums = file_records[path]["checksums"]
            self.assertEqual([item["algorithm"] for item in checksums].count("SHA1"), 1)
            self.assertEqual(
                next(item["checksumValue"] for item in checksums if item["algorithm"] == "SHA1"),
                sha1_checksum(data),
            )
            self.assertEqual(
                next(item["checksumValue"] for item in checksums if item["algorithm"] == "SHA256"),
                checksum(data),
            )
        self.assertEqual(artifact_files["Synthetic.dll"], archive_asset)

        relations = {
            (item["spdxElementId"], item["relationshipType"], item["relatedSpdxElement"])
            for item in document["relationships"]
        }
        output_asset_id = file_records["./Synthetic.dll"]["SPDXID"]
        self.assertIn(("SPDXRef-DOCUMENT", "DESCRIBES", "SPDXRef-Artifact"), relations)
        self.assertIn(("SPDXRef-Artifact", "CONTAINS", output_asset_id), relations)
        self.assertIn(("SPDXRef-NuGet-Synthetic", "CONTAINS", "SPDXRef-NuGet-Asset"), relations)
        self.assertIn((output_asset_id, "COPY_OF", "SPDXRef-NuGet-Asset"), relations)

        # This fixture cannot attribute project/host metadata or an attachment
        # to NuGet merely because those files are in the same output set.
        for name in ("MaiksB.Studio.deps.json", "MaiksB.Studio.runtimeconfig.json", "LICENSE"):
            file_id = file_records[f"./{name}"]["SPDXID"]
            self.assertFalse(any(
                source == file_id and kind == "COPY_OF"
                for source, kind, _ in relations
            ))

    def test_mismatch_present_before_document_creation_has_no_copy_relation(self):
        changed_output = b"synthetic compiled asset with a pre-existing difference\n"
        document, artifact_files, archive_asset = make_synthetic_document(published_asset=changed_output)
        output_record = next(item for item in document["files"] if item["fileName"] == "./Synthetic.dll")
        source_record = next(item for item in document["files"] if item["fileName"] == "./lib/net10.0/Synthetic.dll")
        self.assertEqual(artifact_files["Synthetic.dll"], changed_output)
        self.assertNotEqual(checksum(artifact_files["Synthetic.dll"]), checksum(archive_asset))
        self.assertNotEqual(checksum(artifact_files["Synthetic.dll"]),
                            next(item["checksumValue"] for item in source_record["checksums"]
                                 if item["algorithm"] == "SHA256"))
        self.assertNotEqual(artifact_files["Synthetic.dll"], archive_asset)
        self.assertEqual(
            next(item["checksumValue"] for item in output_record["checksums"] if item["algorithm"] == "SHA256"),
            checksum(changed_output),
        )
        relations = {
            (item["spdxElementId"], item["relationshipType"], item["relatedSpdxElement"])
            for item in document["relationships"]
        }
        self.assertNotIn((output_record["SPDXID"], "COPY_OF", "SPDXRef-NuGet-Asset"), relations)

    def test_fixture_serialization_is_deterministic(self):
        first, _, _ = make_synthetic_document()
        second, _, _ = make_synthetic_document()
        self.assertEqual(
            json.dumps(first, sort_keys=True, separators=(",", ":")),
            json.dumps(second, sort_keys=True, separators=(",", ":")),
        )


if __name__ == "__main__":
    unittest.main()
