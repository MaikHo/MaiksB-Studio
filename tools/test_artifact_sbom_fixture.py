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


def file_element(spdx_id: str, filename: str, data: bytes) -> dict:
    return {
        "SPDXID": spdx_id,
        "fileName": filename,
        "checksums": [{"algorithm": "SHA256", "checksumValue": checksum(data)}],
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


def make_synthetic_document() -> tuple[dict, dict[str, bytes], bytes]:
    """Model real bytes from a temporary NuGet-like archive and output tree."""
    asset = b"synthetic compiled asset\n"
    source_archive = io.BytesIO()
    with zipfile.ZipFile(source_archive, "w", compression=zipfile.ZIP_STORED) as archive:
        archive.writestr("lib/net10.0/Synthetic.dll", asset)

    # Raw publish output and separately staged attachment, then the assembled
    # artifact file set. These names and bytes are wholly synthetic.
    raw_publish = {
        "Synthetic.dll": asset,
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
            relationship(output_asset_id, "COPY_OF", "SPDXRef-NuGet-Asset"),
        ],
    }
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
        for path, data in artifact_files.items():
            self.assertEqual(file_records[f"./{path}"]["checksums"], [
                {"algorithm": "SHA256", "checksumValue": checksum(data)}
            ])
        self.assertEqual(
            file_records["./lib/net10.0/Synthetic.dll"]["checksums"][0]["checksumValue"],
            checksum(archive_asset),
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

    def test_different_output_bytes_do_not_support_copy_relation(self):
        document, artifact_files, archive_asset = make_synthetic_document()
        artifact_files["Synthetic.dll"] += b"mutated"
        output_record = next(item for item in document["files"] if item["fileName"] == "./Synthetic.dll")
        source_record = next(item for item in document["files"] if item["fileName"] == "./lib/net10.0/Synthetic.dll")
        self.assertNotEqual(checksum(artifact_files["Synthetic.dll"]), source_record["checksums"][0]["checksumValue"])
        self.assertNotEqual(artifact_files["Synthetic.dll"], archive_asset)
        self.assertNotEqual(output_record["checksums"][0]["checksumValue"], checksum(artifact_files["Synthetic.dll"]))

    def test_fixture_serialization_is_deterministic(self):
        first, _, _ = make_synthetic_document()
        second, _, _ = make_synthetic_document()
        self.assertEqual(
            json.dumps(first, sort_keys=True, separators=(",", ":")),
            json.dumps(second, sort_keys=True, separators=(",", ":")),
        )


if __name__ == "__main__":
    unittest.main()
