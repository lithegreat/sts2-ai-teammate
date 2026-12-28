#!/usr/bin/env python3
"""Build Sts2AiTeammate, bundle COOP.snm, write Windows installer, and run Sts2Rl.PeAudit."""
from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[1]
CORE_ROOT = REPO_ROOT / "third_party" / "sts2-ai-core"
MOD_PROJECT = REPO_ROOT / "src" / "Sts2AiTeammate" / "Sts2AiTeammate.csproj"
AUDIT_PROJECT = CORE_ROOT / "src" / "Sts2Rl.PeAudit" / "Sts2Rl.PeAudit.csproj"
PUBLICIZER_PROJECT = CORE_ROOT / "tools" / "Publicizer" / "Publicizer.csproj"
DEFAULT_OUT_DIR = REPO_ROOT / "dist" / "Sts2AiTeammate"

INSTALL_BAT = r"""@echo off
setlocal
title Install STS2 AI Teammate Mod (Sts2AiTeammate)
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
if not exist "%DEST%\data\spirenet" mkdir "%DEST%\data\spirenet"

echo Installing Sts2AiTeammate into "%DEST%" ...
copy /Y "%MOD_SRC%Sts2AiTeammate.dll" "%DEST%\" >nul
copy /Y "%MOD_SRC%Sts2AiTeammate.json" "%DEST%\" >nul
copy /Y "%MOD_SRC%Sts2Rl.Inference.dll" "%DEST%\" >nul
copy /Y "%MOD_SRC%Sts2Rl.SpireObs.dll" "%DEST%\" >nul
if exist "%MOD_SRC%THIRD_PARTY_NOTICES.md" copy /Y "%MOD_SRC%THIRD_PARTY_NOTICES.md" "%DEST%\" >nul
if exist "%MOD_SRC%LICENSE" copy /Y "%MOD_SRC%LICENSE" "%DEST%\" >nul
if exist "%MOD_SRC%data\spirenet\vocab.json" copy /Y "%MOD_SRC%data\spirenet\vocab.json" "%DEST%\data\spirenet\" >nul
if exist "%MOD_SRC%data\spirenet\fair-localization-eng.json" copy /Y "%MOD_SRC%data\spirenet\fair-localization-eng.json" "%DEST%\data\spirenet\" >nul
if exist "%MOD_SRC%models\*.snm" (
    if not exist "%DEST%\models" mkdir "%DEST%\models"
    copy /Y "%MOD_SRC%models\*.snm" "%DEST%\models\" >nul
)

echo.
echo [SUCCESS] Installed Sts2AiTeammate!
echo Usage:
echo   1. Enable Mods in Slay the Spire 2 Settings.
echo   2. Open Multiplayer -^> Host (Standard or Load Save).
echo   3. Click "+ Add AI Teammate" in the top-right AI Teammates lobby panel.
echo Hotkeys in-run:
echo   F6  = Pause / Resume AI Teammates
echo   F11 = Collapse / Expand AI Teammate HUD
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


def find_coop_snm(explicit: str | None) -> Path | None:
    if explicit:
        p = Path(explicit)
        if not p.is_file():
            raise SystemExit(f"--coop-snm file not found: {p}")
        return p.resolve()
    for candidate in (
        REPO_ROOT / "models" / "COOP.snm",
        DEFAULT_OUT_DIR / "models" / "COOP.snm",
        REPO_ROOT.parent / "ss_ai" / "dist" / "Sts2AiAutoPlay" / "models" / "COOP.snm",
    ):
        if candidate.is_file():
            return candidate.resolve()
    return None


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-dir", help="Path to game folder or data_sts2_windows_x86_64 containing sts2.dll")
    parser.add_argument("--publicized-dir", help="Path to directory containing compile-time publicized sts2.dll")
    parser.add_argument("--coop-snm", help="Path to COOP.snm model file to bundle into dist/Sts2AiTeammate/models/")
    parser.add_argument("--out-dir", default=str(DEFAULT_OUT_DIR), help="Output directory")
    args = parser.parse_args()

    game_data_dir = find_game_data_dir(args.game_dir)
    pub_dir = ensure_publicized_dir(args.publicized_dir, game_data_dir)
    out_dir = Path(args.out_dir).resolve()

    run([
        "dotnet", "build", str(MOD_PROJECT), "-c", "Release",
        f"-p:GameDataDir={ensure_trailing_sep(game_data_dir)}",
        f"-p:SpirePublicizedDir={ensure_trailing_sep(pub_dir)}",
        f"-p:OutputPath={ensure_trailing_sep(out_dir)}",
    ])

    for stale in (*out_dir.glob("*.pdb"), *out_dir.glob("*.deps.json")):
        stale.unlink()

    coop_snm = find_coop_snm(args.coop_snm)
    if coop_snm is not None:
        models_dir = out_dir / "models"
        models_dir.mkdir(parents=True, exist_ok=True)
        dest = models_dir / "COOP.snm"
        if coop_snm != dest:
            shutil.copy2(coop_snm, dest)
        print(f"Bundled co-op model: {dest} ({dest.stat().st_size / (1024 * 1024):.1f} MB)")
    else:
        print("WARNING: COOP.snm not found; pass --coop-snm <path> to bundle weights.", file=sys.stderr)

    (out_dir / "Install_Sts2AiTeammate.bat").write_text(INSTALL_BAT, encoding="ascii", newline="\r\n")

    # Run Steam Workshop Rules 1-5 PE metadata self-audit on every output DLL.
    run(["dotnet", "run", "--project", str(AUDIT_PROJECT), "-c", "Release", "--", str(out_dir)])
    print(f"Packaged Sts2AiTeammate successfully -> {out_dir}")


if __name__ == "__main__":
    main()
