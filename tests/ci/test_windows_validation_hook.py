import importlib.util
import tempfile
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
SCRIPT_PATH = REPO_ROOT / "tests" / "installer" / "run_shared_release_modes.py"


def _load_module():
    spec = importlib.util.spec_from_file_location("run_shared_release_modes", SCRIPT_PATH)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    spec.loader.exec_module(module)
    return module


class WindowsValidationHookTests(unittest.TestCase):
    def test_release_workflows_use_python_wrapper_for_windows_validation_hook(self):
        for rel in (
            ".github/workflows/release.yml",
            ".github/workflows/validate-shared-release-candidate.yml",
        ):
            text = (REPO_ROOT / rel).read_text(encoding="utf-8")
            self.assertIn("windows_validation_script: tests/installer/run_shared_release_modes.py", text)
            self.assertNotIn("windows_validation_script: tests/installer/Test-SharedReleaseModes.ps1", text)

    def test_find_pwsh_prefers_program_files_when_not_on_path(self):
        mod = _load_module()
        with tempfile.TemporaryDirectory() as tmp:
            pf = Path(tmp) / "ProgramFiles"
            pwsh = pf / "PowerShell" / "7" / "pwsh.exe"
            pwsh.parent.mkdir(parents=True)
            pwsh.write_text("", encoding="utf-8")

            found = mod.find_pwsh({"PATH": "", "ProgramFiles": str(pf)})
            self.assertEqual(found, pwsh)

    def test_find_pwsh_selects_highest_cached_version_from_tool_cache(self):
        mod = _load_module()
        with tempfile.TemporaryDirectory() as tmp:
            cache = Path(tmp) / "cache"
            for tag in ("v7.4.6", "v7.5.1", "v7.4.10"):
                exe = cache / "PowerShell" / tag / "x64" / "pwsh.exe"
                exe.parent.mkdir(parents=True)
                exe.write_text("", encoding="utf-8")

            found = mod.find_pwsh({"PATH": "", "RUNNER_TOOL_CACHE": str(cache)})
            self.assertEqual(found, cache / "PowerShell" / "v7.5.1" / "x64" / "pwsh.exe")

    def test_find_pwsh_returns_none_when_absent(self):
        mod = _load_module()
        with tempfile.TemporaryDirectory() as tmp:
            found = mod.find_pwsh({"PATH": "", "ProgramFiles": tmp, "RUNNER_TOOL_CACHE": tmp})
            self.assertIsNone(found)


if __name__ == "__main__":
    unittest.main()
