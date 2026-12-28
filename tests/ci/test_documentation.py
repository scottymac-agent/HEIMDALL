"""Exercise documentation failures that must prevent mismatched release publication."""

import importlib.util
from pathlib import Path, PureWindowsPath
import tempfile
import unittest
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location("documentation", Path(__file__).resolve().parents[2] / "scripts/check_documentation.py")
documentation = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(documentation)


class DocumentationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        for name, value in {
            "release/version.json": '{"version":"1.1.1.0"}',
            "release/RELEASE-NOTES.md": "# DCS-IPIA v1.1.1.0\n\nCurrent behavior.\n",
            "README.md": "[Start](docs/start.md)\n",
            "CONTRIBUTING.md": "Contributing\n",
            "SECURITY.md": "Security\n",
            "tests/README.md": "Tests\n",
            "docs/start.md": "[Root](../README.md)\n",
        }.items():
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(value, encoding="utf-8")

    def test_matching_release_and_relative_links_pass(self):
        self.assertEqual([], documentation.check(self.root, "1.1.1.0"))

    def test_tag_cannot_reuse_notes_from_another_version(self):
        errors = documentation.check(self.root, "1.1.2.0")
        self.assertTrue(any("Requested release 1.1.2.0" in error for error in errors))

    def test_new_version_cannot_keep_old_release_heading(self):
        (self.root / "release/version.json").write_text('{"version":"1.1.2.0"}', encoding="utf-8")
        self.assertTrue(any("heading must be '# HEIMDALL v1.1.2.0'" in error for error in documentation.check(self.root)))

    def test_future_release_uses_heimdall_heading(self):
        (self.root / "release/version.json").write_text('{"version":"1.1.2.0"}', encoding="utf-8")
        (self.root / "release/RELEASE-NOTES.md").write_text("# HEIMDALL v1.1.2.0\n", encoding="utf-8")
        self.assertEqual([], documentation.check(self.root))

    def test_future_release_rejects_legacy_brand(self):
        (self.root / "release/version.json").write_text('{"version":"1.1.2.0"}', encoding="utf-8")
        (self.root / "release/RELEASE-NOTES.md").write_text("# DCS-IPIA v1.1.2.0\n", encoding="utf-8")
        self.assertTrue(any("heading must be '# HEIMDALL" in error for error in documentation.check(self.root)))

    def test_release_workflow_gates_expensive_jobs_on_preflight(self):
        workflow = (Path(__file__).resolve().parents[2] / ".github/workflows/release.yml").read_text(encoding="utf-8")
        prerequisites = {
            "inventory": "identity",
            "smoke-plan": "[identity, inventory]",
            "quality": "[identity, inventory, smoke-plan]",
            "windows": "[identity, quality, smoke-plan]",
            "package": "[identity, gate]",
            "publish": "[identity, gate, inventory, package]",
        }
        for job, needs in prerequisites.items():
            with self.subTest(job=job):
                self.assertIn(
                    f"  {job}:\n    needs: {needs}\n    if: ${{{{ needs.identity.outputs.release_eligible == 'true' }}}}",
                    workflow,
                )
        self.assertIn(
            "  gate:\n    needs: [identity, quality, windows, inventory]\n"
            "    if: ${{ always() && !cancelled() && needs.identity.outputs.release_eligible == 'true' }}",
            workflow,
        )
        self.assertIn("required_stages: '[\"identity\",\"quality\",\"windows\",\"inventory\"]'", workflow)
        self.assertIn("stage_results: ${{ toJSON(needs) }}", workflow)
        self.assertIn("runs-on: ${{ fromJSON(needs.smoke-plan.outputs.smoke_runner) }}", workflow)
        for job in ("identity", "inventory", "smoke-plan", "quality", "windows", "gate", "package", "publish"):
            self.assertEqual(1, workflow.splitlines().count(f"  {job}:"))
        self.assertIn("v1-release-identity.yml@", workflow)
        self.assertIn("version_policy: numeric-4", workflow)
        self.assertIn("tag_manifest_policy: tag-authoritative", workflow)
        self.assertIn("allow_manifest_release: true", workflow)
        self.assertNotIn("      - .github/workflows/release.yml", workflow)
        self.assertIn("      - release/RELEASE-NOTES.md", workflow)

    def test_windows_asset_authoring_does_not_use_implicit_powershell(self):
        workflow = (Path(__file__).resolve().parents[2] / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        asset = workflow.split("\n  asset-authoring:\n", 1)[1].split("\n  candidate-identity:\n", 1)[0]
        for name in (
            "Test exporter behavior and all twelve pinned SVGs (Windows)",
            "Enforce independent exporter module 80/80 coverage (Windows)",
        ):
            with self.subTest(step=name):
                self.assertIn(f"      - name: {name}\n        if: runner.os == 'Windows'\n        shell: cmd", asset)
        self.assertIn("steps.asset-python.outputs.python_path", asset)

    def test_interactive_smoke_prepares_windows_tools_before_desktop_guard(self):
        root = Path(__file__).resolve().parents[2] / ".github/workflows"
        for workflow_name, job, following_job in (
            ("ci.yml", "windows-ui-smoke", "csharp-layout"),
            ("release.yml", "windows", "inventory"),
        ):
            with self.subTest(workflow=workflow_name):
                workflow = (root / workflow_name).read_text(encoding="utf-8")
                smoke = workflow.split(f"\n  {job}:\n", 1)[1].split(f"\n  {following_job}:\n", 1)[0]
                bootstrap = smoke.index("run: ./scripts/Initialize-WindowsRunner.ps1")
                guard = smoke.index("Verify interactive Windows desktop before smoke")
                build = smoke.index("actions/setup-dotnet@")
                self.assertLess(bootstrap, guard)
                self.assertLess(guard, build)

    def test_release_windows_validation_runs_after_powershell_bootstrap(self):
        workflow = (Path(__file__).resolve().parents[2] / ".github/workflows/release.yml").read_text(encoding="utf-8")
        quality = workflow.split("\n  quality:\n", 1)[1].split("\n  windows:\n", 1)[0]
        windows = workflow.split("\n  windows:\n", 1)[1].split("\n  inventory:\n", 1)[0]
        self.assertNotIn("windows_validation_script:", quality)
        bootstrap = windows.index("run: ./scripts/Initialize-WindowsRunner.ps1")
        validation = windows.index("run: ./tests/installer/Test-SharedReleaseModes.ps1")
        self.assertLess(bootstrap, validation)
        self.assertIn("shell: pwsh\n        run: ./tests/installer/Test-SharedReleaseModes.ps1", windows)

    def test_release_packaging_uses_consistent_pinned_shared_provider(self):
        root = Path(__file__).resolve().parents[2] / ".github/workflows"
        pins = []
        for name, package in (
            ("ci.yml", "v1-package-candidate.yml"),
            ("release.yml", "v1-package-windows.yml"),
            ("validate-shared-release-candidate.yml", "v1-package-candidate.yml"),
        ):
            with self.subTest(workflow=name):
                line = next(line for line in (root / name).read_text(encoding="utf-8").splitlines()
                            if f"shared-github-workflows/.github/workflows/{package}@" in line)
                pin = line.rsplit("@", 1)[1].strip()
                self.assertRegex(pin, r"^[a-f0-9]{40}$")
                pins.append(pin)
        self.assertEqual(1, len(set(pins)))

    def test_publication_uses_verified_tag_and_built_in_token(self):
        workflow = (Path(__file__).resolve().parents[2] / ".github/workflows/release.yml").read_text(encoding="utf-8")
        self.assertEqual(1, workflow.splitlines().count("  publish:"))
        publish = workflow.split("\n  publish:\n", 1)[1]
        self.assertIn("needs: [identity, gate, inventory, package]", publish)
        self.assertIn("if: ${{ needs.identity.outputs.release_eligible == 'true' }}", publish)
        self.assertIn("contents: write", publish)
        self.assertIn("v1-publish-artifacts.yml@", publish)
        self.assertIn("source_commit: ${{ needs.identity.outputs.commit }}", publish)
        self.assertIn("release_tag: ${{ needs.identity.outputs.tag }}", publish)
        self.assertIn("artifact_id: ${{ needs.package.outputs.artifact_id }}", publish)
        self.assertIn("artifact_digest: ${{ needs.package.outputs.artifact_digest }}", publish)
        self.assertIn("generate_release_notes: ${{ needs.inventory.outputs.use_notes_file != 'true' }}", publish)
        self.assertNotIn("target_commitish:", workflow)

    def test_invalid_version_fails(self):
        (self.root / "release/version.json").write_text('{"version":"1.1.1"}', encoding="utf-8")
        self.assertTrue(any("four-component" in error for error in documentation.check(self.root)))

    def test_missing_guide_link_reports_source_and_target(self):
        (self.root / "docs/start.md").write_text("[Recovery](missing.md#restore)", encoding="utf-8")
        self.assertIn("docs/start.md: missing local link target missing.md#restore", documentation.check(self.root))

    def test_examples_external_links_fragments_and_encoded_paths(self):
        (self.root / "docs/image name.png").write_bytes(b"example")
        (self.root / "docs/start.md").write_text(
            '[Image](image%20name.png)\n[Web](https://example.org/unavailable)\n[Topic](#local)\n'
            '```markdown\n[Example](not-a-real-file.md)\n```\n', encoding="utf-8")
        self.assertEqual([], documentation.check(self.root))

    def test_windows_relative_paths_use_portable_diagnostics(self):
        (self.root / "docs/start.md").write_text("[Recovery](missing.md#restore)", encoding="utf-8")
        original = Path.relative_to

        def windows_relative(path, *args, **kwargs):
            return PureWindowsPath(original(path, *args, **kwargs))

        with patch.object(Path, "relative_to", autospec=True, side_effect=windows_relative):
            self.assertIn("docs/start.md: missing local link target missing.md#restore", documentation.check(self.root))


    def test_windows_runner_bootstrap_validates_cached_dotnet_sdk_dir(self):
        script = (Path(__file__).resolve().parents[2] / "scripts/Initialize-WindowsRunner.ps1").read_text(encoding="utf-8")
        self.assertIn("Join-Path $env:RUNNER_TOOL_CACHE 'dotnet'", script)
        self.assertIn("--list-sdks", script)
        self.assertIn("DOTNET_INSTALL_DIR=$dotnetDirectory", script)


if __name__ == "__main__":
    unittest.main()
