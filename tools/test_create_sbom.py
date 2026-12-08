"""Regression tests for exact, target-scoped SBOM dependency edges."""

import importlib.util
import json
import tempfile
import unittest
from pathlib import Path


SPEC = importlib.util.spec_from_file_location("create_sbom", Path(__file__).with_name("create-sbom.py"))
sbom = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(sbom)


class CreateSbomTests(unittest.TestCase):
    def test_target_resolution_and_project_directness(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            project = root / "src/Example"
            (project / "obj").mkdir(parents=True)
            target_graphs = {}
            lock_targets = {}
            for target, version, leaf in (("net10.0", "1.2.0", "2.0.0"), ("net10.0/linux-x64", "2.1.0", "3.0.0")):
                target_graphs[target] = {
                    f"Widget/{version}": {"type": "package", "dependencies": {"Leaf": "[2.0.0,4.0.0)"}},
                    f"Leaf/{leaf}": {"type": "package"},
                }
                lock_targets[target] = {
                    "Widget": {"type": "Direct", "resolved": version, "contentHash": "AA==",
                               "dependencies": {"Leaf": "[2.0.0,4.0.0)"}},
                    "Leaf": {"type": "Transitive", "resolved": leaf, "contentHash": "AQ=="},
                }
            (project / "packages.lock.json").write_text(json.dumps({"dependencies": lock_targets}))
            (project / "obj/project.assets.json").write_text(json.dumps({
                "targets": target_graphs,
                "project": {"frameworks": {"net10.0": {"dependencies": {"Widget": {"target": "Package", "version": "[1.0.0, )"}}}}},
            }))
            for name, version in (("Widget", "1.2.0"), ("Widget", "2.1.0"), ("Leaf", "2.0.0"), ("Leaf", "3.0.0")):
                folder = root / "packages" / name.lower() / version
                folder.mkdir(parents=True)
                (folder / f"{name}.nuspec").write_text(
                    f'<package><metadata><id>{name}</id><version>{version}</version><license type="expression">MIT</license></metadata></package>')
            sbom.generate(root / "packages", root / "out.json", root, [project / "packages.lock.json"])
            document = json.loads((root / "out.json").read_text())
            ids = {(p["name"], p["versionInfo"]): p["SPDXID"] for p in document["packages"]}
            edges = {(r["spdxElementId"], r["relatedSpdxElement"]) for r in document["relationships"]
                     if r["relationshipType"] == "DEPENDS_ON"}
            self.assertIn((ids[("Widget", "1.2.0")], ids[("Leaf", "2.0.0")]), edges)
            self.assertIn((ids[("Widget", "2.1.0")], ids[("Leaf", "3.0.0")]), edges)
            project_id = next(p["SPDXID"] for p in document["packages"] if p["name"] == "Example")
            project_edges = {related for source, related in edges if source == project_id}
            self.assertEqual(project_edges, {ids[("Widget", "1.2.0")], ids[("Widget", "2.1.0")]})


# Keep the existing CI entry point running the bounded artifact-file regressions too.
from tools.test_create_linux_artifact_sbom import LinuxArtifactSbomTests  # noqa: E402,F401


if __name__ == "__main__":
    unittest.main()
