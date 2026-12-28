"""Locate PowerShell 7 on Windows runners and execute Test-SharedReleaseModes.ps1.

Shared v1-dotnet-ci.yml invokes windows_validation_script via portable Python
when the hook ends in .py, avoiding [WinError 2] on self-hosted Windows runners
where pwsh.exe is installed or cached outside the default service PATH.
"""

from __future__ import annotations

import os
import re
import shutil
import subprocess
import sys
from pathlib import Path

SCRIPT_DIR = Path(__file__).resolve().parent
TARGET_SCRIPT = SCRIPT_DIR / "Test-SharedReleaseModes.ps1"


def _parse_version_key(name: str) -> tuple[tuple[int, ...], str]:
    trimmed = name.lstrip("vV").split("-", 1)[0]
    parts = [int(p) for p in re.findall(r"\d+", trimmed)]
    return (tuple(parts) if parts else (0,), name)


def find_pwsh(env: dict[str, str] | None = None) -> Path | None:
    """Resolve pwsh.exe from PATH, standard install locations, or RUNNER_TOOL_CACHE."""
    active_env = os.environ if env is None else env

    on_path = shutil.which("pwsh", path=active_env.get("PATH"))
    if on_path:
        return Path(on_path)

    for var in ("ProgramFiles", "ProgramW6432", "ProgramFiles(x86)"):
        base = active_env.get(var, "").strip()
        if not base:
            continue
        candidate = Path(base) / "PowerShell" / "7" / "pwsh.exe"
        if candidate.is_file():
            return candidate

    tool_cache = active_env.get("RUNNER_TOOL_CACHE", "").strip()
    if tool_cache:
        cache_root = Path(tool_cache) / "PowerShell"
        if cache_root.is_dir():
            candidates: list[tuple[tuple[int, ...], str, Path]] = []
            for entry in cache_root.iterdir():
                if not entry.is_dir():
                    continue
                exe = entry / "x64" / "pwsh.exe"
                if exe.is_file():
                    ver, name = _parse_version_key(entry.name)
                    candidates.append((ver, name, exe))
            if candidates:
                candidates.sort(key=lambda item: (item[0], item[1]), reverse=True)
                return candidates[0][2]

    return None


def main() -> int:
    pwsh = find_pwsh()
    if pwsh is None:
        print(
            "ERROR: PowerShell 7 (pwsh.exe) was not found on PATH, in ProgramFiles\\PowerShell\\7, "
            "or in RUNNER_TOOL_CACHE\\PowerShell\\*\\x64.",
            file=sys.stderr,
        )
        return 1

    if not TARGET_SCRIPT.is_file():
        print(f"ERROR: Target validation script not found: {TARGET_SCRIPT}", file=sys.stderr)
        return 1

    completed = subprocess.run(
        [str(pwsh), "-NoLogo", "-NoProfile", "-NonInteractive", "-File", str(TARGET_SCRIPT)],
        check=False,
    )
    return completed.returncode


if __name__ == "__main__":
    raise SystemExit(main())
