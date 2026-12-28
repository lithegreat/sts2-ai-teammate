#!/usr/bin/env python3
"""Build lightweight Sts2AiTeammate add-on (depends on Sts2AiAutoPlay), write installer, and run Sts2Rl.PeAudit."""
from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[1]
CORE_ROOT = REPO_ROOT / "third_party" / "sts2-ai-core"
COMPAT_SCRIPT = CORE_ROOT / "scripts" / "check_cross_mod_compat.py"
MOD_PROJECT = REPO_ROOT / "src" / "Sts2AiTeammate" / "Sts2AiTeammate.csproj"
AUDIT_PROJECT = CORE_ROOT / "src" / "Sts2Rl.PeAudit" / "Sts2Rl.PeAudit.csproj"
PUBLICIZER_PROJECT = CORE_ROOT / "tools" / "Publicizer" / "Publicizer.csproj"
WORKSHOP_SRC_DIR = REPO_ROOT / "src" / "Sts2AiTeammate" / "workshop"
DEFAULT_OUT_DIR = REPO_ROOT / "dist" / "Sts2AiTeammate"
DEFAULT_WORKSHOP_DIR = REPO_ROOT / "dist" / "Sts2AiTeammate_Workshop"

INSTALL_BAT = r"""@echo off
setlocal
title Install STS2 AI Teammate Add-on (Sts2AiTeammate)
chcp 65001 >nul

set "MOD_SRC=%~dp0"
set "GAME_DIR="
set "STEAM="

for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Valve\Steam" /v SteamPath 2^>nul ^| find "SteamPath"') do set "STEAM=%%B"
if not defined STEAM goto :ask
set "STEAM=%STEAM:/=\%"
call :check_library "%STEAM%"
if exist "%STEAM%\steamapps\libraryfolders.vdf" (
    for /f "usebackq tokens=1,*" %%A in ("%STEAM%\steamapps\libraryfolders.vdf") do if "%%~A"=="path" call :check_library %%B
)
if defined GAME_DIR goto :found

:ask
echo Could not auto-detect Slay the Spire 2 folder.
set /p "GAME_DIR=Please paste your Slay the Spire 2 install path (containing SlayTheSpire2.exe): "

:found
if not exist "%GAME_DIR%\SlayTheSpire2.exe" (
    echo [ERROR] SlayTheSpire2.exe not found in: "%GAME_DIR%"
    pause
    exit /b 1
)

set "DEST=%GAME_DIR%\mods\Sts2AiTeammate"
if not exist "%GAME_DIR%\mods" mkdir "%GAME_DIR%\mods"
if not exist "%DEST%" mkdir "%DEST%"
if not exist "%DEST%\data\i18n" mkdir "%DEST%\data\i18n"

echo Installing Sts2AiTeammate add-on into "%DEST%" ...
copy /Y "%MOD_SRC%Sts2AiTeammate.dll" "%DEST%\" >nul
copy /Y "%MOD_SRC%Sts2AiTeammate.json" "%DEST%\" >nul
if exist "%MOD_SRC%THIRD_PARTY_NOTICES.md" copy /Y "%MOD_SRC%THIRD_PARTY_NOTICES.md" "%DEST%\" >nul
if exist "%MOD_SRC%LICENSE" copy /Y "%MOD_SRC%LICENSE" "%DEST%\" >nul
if exist "%MOD_SRC%data\i18n\*.json" copy /Y "%MOD_SRC%data\i18n\*.json" "%DEST%\data\i18n\" >nul

rem Remove any legacy standalone copies so Sts2AiAutoPlay remains the single source of shared DLLs & models.
if exist "%DEST%\Sts2Rl.Inference.dll" del /Q "%DEST%\Sts2Rl.Inference.dll"
if exist "%DEST%\Sts2Rl.SpireObs.dll" del /Q "%DEST%\Sts2Rl.SpireObs.dll"

echo.
if not exist "%GAME_DIR%\mods\Sts2AiAutoPlay\Sts2AiAutoPlay.json" (
    echo [NOTE] Sts2AiTeammate requires "STS2 AI Helper & Auto-Play" (Sts2AiAutoPlay ^>= 0.3.5-rc.1)
    echo        installed via Steam Workshop or local mods\Sts2AiAutoPlay\.
    echo.
)
echo [SUCCESS] Installed Sts2AiTeammate!
echo Usage:
echo   1. Enable both Sts2AiAutoPlay and Sts2AiTeammate in Slay the Spire 2 Settings.
echo   2. Open Multiplayer -^> Host (Standard or Load Save).
echo   3. Click "+ Add AI Teammate" in the top-right AI Teammates lobby panel.
echo Hotkey in-run:
echo   F6 = Pause / Resume AI Teammates (HUD is unified inside Sts2AiAutoPlay)
echo.
pause
exit /b 0

:check_library
set "LIB=%~1"
set "LIB=%LIB:\\=\%"
if exist "%LIB%\steamapps\common\Slay the Spire 2\SlayTheSpire2.exe" set "GAME_DIR=%LIB%\steamapps\common\Slay the Spire 2"
exit /b 0
"""


def run(cmd: list[str]) -> None:
    print("+", " ".join(cmd))
    res = subprocess.run(cmd, cwd=REPO_ROOT, check=False)
    if res.returncode != 0:
        raise SystemExit(f"Command failed ({res.returncode}): {' '.join(cmd)}")


def ensure_trailing_sep(path: Path) -> str:
    s = str(path.resolve())
    return s if s.endswith(os.sep) else s + os.sep


def find_game_data_dir(explicit: str | None) -> Path:
    candidates: list[Path] = []
    if explicit:
        p = Path(explicit)
        candidates.extend([p, p / "data_sts2_windows_x86_64"])
    env_dir = os.environ.get("STS2_GAME_DIR", "").strip()
    if env_dir:
        p = Path(env_dir)
        candidates.extend([p, p / "data_sts2_windows_x86_64"])
    candidates.extend([
        REPO_ROOT / "runtime" / "game" / "data_sts2_windows_x86_64",
        REPO_ROOT.parent / "ss_ai" / "runtime" / "game" / "data_sts2_windows_x86_64",
    ])
    for c in candidates:
        if (c / "sts2.dll").is_file() and (c / "GodotSharp.dll").is_file():
            return c.resolve()
    raise SystemExit("Could not locate sts2.dll + GodotSharp.dll. Pass --game-dir <data_dir> or set STS2_GAME_DIR.")


def ensure_publicized_dir(explicit: str | None, game_data_dir: Path) -> Path:
    if explicit:
        p = Path(explicit)
        if (p / "sts2.dll").is_file():
            return p.resolve()
        raise SystemExit(f"Publicized sts2.dll not found in {p}")
    for candidate in (
        REPO_ROOT / "runtime" / "publicized",
        REPO_ROOT.parent / "ss_ai" / "third_party" / "spirenet" / "host" / "publicized",
    ):
        if (candidate / "sts2.dll").is_file():
            return candidate.resolve()
    out_dir = REPO_ROOT / "runtime" / "publicized"
    out_dir.mkdir(parents=True, exist_ok=True)
    run([
        "dotnet", "run", "--project", str(PUBLICIZER_PROJECT), "-c", "Release", "--",
        str(game_data_dir / "sts2.dll"), str(out_dir / "sts2.dll"),
    ])
    return out_dir.resolve()


def build_workshop_workspace(out_dir: Path, workshop_dir: Path) -> None:
    content_dir = workshop_dir / "content"
    if content_dir.exists():
        shutil.rmtree(content_dir)
    workshop_dir.mkdir(parents=True, exist_ok=True)
    content_dir.mkdir(parents=True, exist_ok=True)

    for item in out_dir.rglob("*"):
        if not item.is_file():
            continue
        rel = item.relative_to(out_dir)
        if rel.name.endswith(".bat"):
            continue
        dst = content_dir / rel
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(item, dst)

    for asset in ("description.txt", "image.png", "workshop.json"):
        src = WORKSHOP_SRC_DIR / asset
        if src.is_file():
            shutil.copy2(src, workshop_dir / asset)

    # Seed mod_id.txt from repo if present and workspace does not already have one.
    repo_mod_id = WORKSHOP_SRC_DIR / "mod_id.txt"
    ws_mod_id = workshop_dir / "mod_id.txt"
    if repo_mod_id.is_file() and not ws_mod_id.is_file():
        shutil.copy2(repo_mod_id, ws_mod_id)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-dir", help="Path to game folder or data_sts2_windows_x86_64 containing sts2.dll")
    parser.add_argument("--publicized-dir", help="Path to directory containing compile-time publicized sts2.dll")
    parser.add_argument("--out-dir", default=str(DEFAULT_OUT_DIR), help="Output directory")
    parser.add_argument("--workshop-dir", default=str(DEFAULT_WORKSHOP_DIR), help="Steam Workshop workspace directory")
    args = parser.parse_args()

    game_data_dir = find_game_data_dir(args.game_dir)
    pub_dir = ensure_publicized_dir(args.publicized_dir, game_data_dir)
    out_dir = Path(args.out_dir).resolve()
    workshop_dir = Path(args.workshop_dir).resolve()

    if out_dir.exists():
        shutil.rmtree(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    run([
        "dotnet", "build", str(MOD_PROJECT), "-c", "Release",
        f"-p:GameDataDir={ensure_trailing_sep(game_data_dir)}",
        f"-p:SpirePublicizedDir={ensure_trailing_sep(pub_dir)}",
        f"-p:ModOutputPath={ensure_trailing_sep(out_dir)}",
    ])

    for stale in (*out_dir.glob("*.pdb"), *out_dir.glob("*.deps.json")):
        stale.unlink()

    (out_dir / "Install_Sts2AiTeammate.bat").write_text(INSTALL_BAT, encoding="ascii", newline="\r\n")

    # Verify cross-mod contracts against sts2-ai-core (and sibling Sts2AiAutoPlay checkout if present).
    if COMPAT_SCRIPT.is_file():
        run([sys.executable, str(COMPAT_SCRIPT), "--core", str(CORE_ROOT), "--teammate", str(REPO_ROOT)])

    # Run Steam Workshop Rules 1-5 PE metadata self-audit on Sts2AiTeammate.dll.
    run(["dotnet", "run", "--project", str(AUDIT_PROJECT), "-c", "Release", "--", str(out_dir)])
    build_workshop_workspace(out_dir, workshop_dir)
    print(f"Packaged lightweight Sts2AiTeammate add-on successfully -> {out_dir}")
    print(f"Steam Workshop workspace ready -> {workshop_dir}")


if __name__ == "__main__":
    main()
