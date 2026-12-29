#!/usr/bin/env python3
"""One-click Steam Workshop upload + 10-language i18n sync for Sts2AiTeammate (Windows and WSL2)."""
from __future__ import annotations

import argparse
import json
import os
import platform
import re
import shutil
import subprocess
import sys
import tempfile
from contextlib import contextmanager
from pathlib import Path
from typing import Any, Iterator

import package_mod

REPO_ROOT = Path(__file__).resolve().parents[1]
MANIFEST = REPO_ROOT / "src" / "Sts2AiTeammate" / "Sts2AiTeammate.json"
WORKSHOP_SRC = REPO_ROOT / "src" / "Sts2AiTeammate" / "workshop"
I18N_DIR = WORKSHOP_SRC / "i18n"
DEFAULT_WORKSHOP_DIR = package_mod.DEFAULT_WORKSHOP_DIR
DOTNET_ENV = {"DOTNET_NOLOGO": "1", "DOTNET_CLI_TELEMETRY_OPTOUT": "1"}
IS_WINDOWS = sys.platform == "win32"
IS_WSL = sys.platform == "linux" and "microsoft" in platform.release().lower()


class ScriptError(RuntimeError):
    pass


def _wsl_interop_env() -> dict[str, str]:
    if not IS_WSL or os.environ.get("WSL_INTEROP"):
        return {}
    sockets = sorted(
        (p for p in Path("/run/WSL").glob("*_interop") if not p.is_symlink()),
        key=lambda p: p.stat().st_mtime,
        reverse=True,
    ) if Path("/run/WSL").is_dir() else []
    return {"WSL_INTEROP": str(sockets[0])} if sockets else {}


def _prepare_command(command: list[Any], env: dict[str, str] | None) -> tuple[list[str], dict[str, str]]:
    args = [str(part) for part in command]
    merged_env = {**os.environ, **DOTNET_ENV, **(env or {})}
    if IS_WSL and args and args[0].lower().endswith(".exe"):
        merged_env = {**_wsl_interop_env(), **merged_env}
        if not any(Path("/proc/sys/fs/binfmt_misc").glob("WSLInterop*")) and Path("/init").is_file():
            args = ["/init", args[0], args[0], *args[1:]]
    return args, merged_env


def run(command: list[Any], *, cwd: Path = REPO_ROOT, env: dict[str, str] | None = None) -> None:
    args, merged_env = _prepare_command(command, env)
    code = subprocess.run(args, cwd=cwd, env=merged_env).returncode
    if code != 0:
        raise ScriptError(f"Command failed with exit code {code}: {' '.join(args)}")


def capture(command: list[Any], *, cwd: Path = REPO_ROOT, env: dict[str, str] | None = None) -> str | None:
    args, merged_env = _prepare_command(command, env)
    try:
        done = subprocess.run(
            args, cwd=cwd, env=merged_env, capture_output=True, text=True, encoding="utf-8", errors="replace"
        )
    except FileNotFoundError:
        return None
    return done.stdout if done.returncode == 0 else None


def _find_wsl_cmd_exe(mnt_root: Path = Path("/mnt")) -> Path | None:
    on_path = shutil.which("cmd.exe")
    if on_path:
        return Path(on_path)
    if mnt_root.is_dir():
        for drive in sorted(mnt_root.iterdir()):
            if len(drive.name) == 1 and drive.name.isalpha():
                candidate = drive / "Windows" / "System32" / "cmd.exe"
                if candidate.is_file():
                    return candidate
    return None


def windows_temp_dir() -> Path:
    cmd = _find_wsl_cmd_exe()
    if not cmd:
        raise ScriptError("cmd.exe not found on PATH or mounted Windows drives; enable Windows interop in WSL")
    temp = capture([cmd, "/d", "/c", "echo %TEMP%"], cwd=cmd.parent)
    converted = capture(["wslpath", "-u", temp.strip()]) if temp else None
    if not converted:
        raise ScriptError("Could not locate the Windows %TEMP% folder through cmd.exe")
    return Path(converted.strip())


def windows_path(path: Path) -> str:
    if not IS_WSL:
        return str(path)
    converted = capture(["wslpath", "-w", path])
    if converted is None:
        raise ScriptError(f"wslpath could not convert {path}")
    return converted.strip()


def copy_files(source: Path, target: Path) -> None:
    for file in source.rglob("*"):
        if file.is_file():
            dst = target / file.relative_to(source)
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(file, dst)


@contextmanager
def windows_stage() -> Iterator[Path]:
    stage = Path(tempfile.mkdtemp(prefix="sts2-teammate-ws-", dir=windows_temp_dir()))
    try:
        yield stage
    finally:
        shutil.rmtree(stage, ignore_errors=True)


def find_uploader(explicit: Path | None) -> Path:
    if explicit:
        if not explicit.is_file():
            raise ScriptError(f"ModUploader not found: {explicit}")
        return explicit.resolve()
    candidates: list[Path] = []
    on_path = shutil.which("ModUploader.exe")
    if on_path:
        candidates.append(Path(on_path))
    for base in (REPO_ROOT, REPO_ROOT.parent / "ss_ai", REPO_ROOT.parent / "sts2-ai"):
        for sub in (".tools/sts2-mod-uploader", ".tools", "runtime/tools"):
            candidates.append(base / sub / "ModUploader.exe")
    for c in candidates:
        if c.is_file():
            return c.resolve()
    raise ScriptError("ModUploader.exe not found. Pass --mod-uploader <path>.")


def find_i18n_project(explicit: Path | None) -> Path | None:
    if explicit:
        return explicit.resolve() if explicit.is_file() else None
    for base in (REPO_ROOT, REPO_ROOT.parent / "ss_ai", REPO_ROOT.parent / "sts2-ai"):
        proj = base / "src" / "Sts2Rl.WorkshopI18n" / "Sts2Rl.WorkshopI18n.csproj"
        if proj.is_file():
            return proj.resolve()
    return None


def versioned_change_note(version: str, note: str) -> str:
    tag = f"v{version}"
    if note.split("\n", 1)[0].strip() == tag:
        return note
    return f"{tag}\n{note}" if note else tag


def validate_workshop_descriptions(version: str) -> None:
    """Verify description.txt matches English i18n and all 10 locales carry the latest <=2 release notes."""
    default_desc = WORKSHOP_SRC / "description.txt"
    en_desc = I18N_DIR / "description.english.txt"
    if not default_desc.is_file() or not en_desc.is_file():
        raise ScriptError("Missing workshop/description.txt or workshop/i18n/description.english.txt")
    if default_desc.read_text(encoding="utf-8") != en_desc.read_text(encoding="utf-8"):
        raise ScriptError("workshop/description.txt must match workshop/i18n/description.english.txt")

    metadata = json.loads((I18N_DIR / "metadata.json").read_text(encoding="utf-8-sig"))
    is_prerelease = "-" in version
    expected_tag = f"v{version}"
    version_heading_re = re.compile(r"^\[b\](v\d+\.\d+\.\d+(?:-[^\[\]]+)?)\[/b\]\s*$", re.MULTILINE)

    errors: list[str] = []
    for lang, entry in metadata.items():
        desc_path = I18N_DIR / entry["descriptionFile"]
        if not desc_path.is_file():
            errors.append(f"{lang}: missing {entry['descriptionFile']}")
            continue
        text = desc_path.read_text(encoding="utf-8")
        parts = text.split("[hr][/hr]")
        if len(parts) < 3:
            errors.append(f"{lang}: missing Recent Updates section delimited by [hr][/hr]")
            continue
        recent_block = parts[-2]
        found_versions = version_heading_re.findall(recent_block)
        if not found_versions:
            errors.append(f"{lang}: Recent Updates section has no [b]vX.Y.Z[/b] version heading")
            continue
        if len(found_versions) > 2:
            errors.append(f"{lang}: Recent Updates section must keep at most 2 versions, found {found_versions}")
        if not is_prerelease and found_versions[0] != expected_tag:
            errors.append(
                f"{lang}: Recent Updates top version is {found_versions[0]}, expected {expected_tag}"
            )

    if errors:
        raise ScriptError("Workshop description validation failed:\n  - " + "\n  - ".join(errors))


def upload_workshop(uploader: Path, workspace: Path) -> None:
    if not IS_WSL:
        try:
            run([uploader, "upload", "-w", workspace])
        finally:
            if (workspace / "mod_id.txt").is_file():
                shutil.copyfile(workspace / "mod_id.txt", WORKSHOP_SRC / "mod_id.txt")
        return
    with windows_stage() as stage:
        (stage / "uploader").mkdir()
        for f in uploader.parent.iterdir():
            if f.is_file() and f.suffix.lower() in (".exe", ".dll", ".txt"):
                shutil.copyfile(f, stage / "uploader" / f.name)
        copy_files(workspace, stage / "workshop")
        try:
            run(
                [stage / "uploader" / uploader.name, "upload", "-w", windows_path(stage / "workshop")],
                cwd=stage / "uploader",
            )
        finally:
            for name in ("mod_id.txt", "uploaded_content.txt"):
                if (stage / "workshop" / name).is_file():
                    shutil.copyfile(stage / "workshop" / name, workspace / name)
            if (workspace / "mod_id.txt").is_file():
                shutil.copyfile(workspace / "mod_id.txt", WORKSHOP_SRC / "mod_id.txt")


def sync_i18n(i18n_proj: Path, version: str, mod_id_file: Path, *, change_note: str, dry_run: bool) -> None:
    via_windows = IS_WSL and not dry_run
    win_build = IS_WINDOWS or via_windows
    out_dir = i18n_proj.parent / "bin" / "Release" / ("win-x64" if win_build else "portable")
    target = ["-r", "win-x64", "--self-contained", "false"] if win_build else []
    run(["dotnet", "build", i18n_proj, "-c", "Release", *target, "-o", out_dir])
    program = out_dir / f"Sts2Rl.WorkshopI18n.{'exe' if win_build else 'dll'}"
    if not program.is_file():
        raise ScriptError(f"Built WorkshopI18n tool not found: {program}")

    def build_cmd(exe: list[Any], i18n_dir: Path, id_file: Path, conv=str) -> list[Any]:
        cmd = [
            *exe,
            "--i18n-dir", conv(i18n_dir),
            "--mod-id-file", conv(id_file),
            "--app-id", "2868840",
            "--version", version,
        ]
        if change_note:
            cmd += ["--change-note", change_note]
        if dry_run:
            cmd.append("--dry-run")
        return cmd

    if not via_windows:
        exe = [program] if IS_WINDOWS else ["dotnet", program]
        run(build_cmd(exe, I18N_DIR, mod_id_file))
        return

    with windows_stage() as stage:
        copy_files(program.parent, stage / "tool")
        copy_files(I18N_DIR, stage / "i18n")
        if mod_id_file.is_file():
            shutil.copyfile(mod_id_file, stage / "mod_id.txt")
        run(
            build_cmd([stage / "tool" / program.name], stage / "i18n", stage / "mod_id.txt", windows_path),
            cwd=stage / "tool",
        )


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--visibility", choices=("public", "friends_only", "unlisted", "private"))
    parser.add_argument("--change-note", default="")
    parser.add_argument("--workshop-dir", type=Path, default=DEFAULT_WORKSHOP_DIR)
    parser.add_argument("--mod-uploader", type=Path)
    parser.add_argument("--i18n-project", type=Path)
    parser.add_argument("--game-dir", help="Optional game directory forwarded to package_mod.py")
    parser.add_argument("--skip-package", action="store_true")
    parser.add_argument("--i18n-only", action="store_true", help="Only sync 10-language Workshop titles/descriptions.")
    parser.add_argument("--no-i18n", action="store_true")
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args(argv)

    manifest = json.loads(MANIFEST.read_text(encoding="utf-8-sig"))
    version = manifest["version"]
    ws_dir = args.workshop_dir.resolve()
    validate_workshop_descriptions(version)

    if args.i18n_only:
        i18n_proj = find_i18n_project(args.i18n_project)
        if not i18n_proj:
            raise ScriptError("Sts2Rl.WorkshopI18n.csproj not found.")
        mod_id_file = (ws_dir / "mod_id.txt") if (ws_dir / "mod_id.txt").is_file() else (WORKSHOP_SRC / "mod_id.txt")
        if not args.dry_run and IS_WSL:
            windows_temp_dir()
        sync_i18n(i18n_proj, version, mod_id_file, change_note=args.change_note, dry_run=args.dry_run)
        return

    if not args.skip_package and not args.dry_run:
        pkg_args = ["--workshop-dir", str(ws_dir)]
        if args.game_dir:
            pkg_args += ["--game-dir", args.game_dir]
        sys.argv = ["package_mod.py", *pkg_args]
        package_mod.main()

    src_ws = json.loads((WORKSHOP_SRC / "workshop.json").read_text(encoding="utf-8-sig"))
    visibility = args.visibility or src_ws.get("visibility", "friends_only")
    note = args.change_note or src_ws.get("changeNote", "")

    if args.dry_run:
        print(f"[DRY-RUN] Would upload {ws_dir} (version={version}, visibility={visibility})")
        i18n_proj = find_i18n_project(args.i18n_project)
        if not args.no_i18n and i18n_proj:
            mod_id_file = (ws_dir / "mod_id.txt") if (ws_dir / "mod_id.txt").is_file() else (WORKSHOP_SRC / "mod_id.txt")
            sync_i18n(i18n_proj, version, mod_id_file, change_note=args.change_note, dry_run=True)
        return

    if not (IS_WINDOWS or IS_WSL):
        raise ScriptError("Workshop upload requires Windows or WSL2 with a running Windows Steam client.")
    if IS_WSL:
        windows_temp_dir()
    uploader = find_uploader(args.mod_uploader)

    staged_json = ws_dir / "workshop.json"
    staged = json.loads(staged_json.read_text(encoding="utf-8-sig"))
    staged.update(
        title=src_ws["title"],
        visibility=visibility,
        changeNote=versioned_change_note(version, note),
        dependencies=src_ws.get("dependencies", []),
    )
    staged_json.write_text(json.dumps(staged, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    upload_workshop(uploader, ws_dir)
    mod_id_file = ws_dir / "mod_id.txt"
    item_id = mod_id_file.read_text(encoding="utf-8").strip() if mod_id_file.is_file() else "(unknown)"
    print(f"Workshop upload completed (item ID: {item_id}).")

    if not args.no_i18n:
        i18n_proj = find_i18n_project(args.i18n_project)
        if not i18n_proj:
            print("[WARN] Sts2Rl.WorkshopI18n.csproj not found; skipped 10-language sync.")
        else:
            sync_i18n(i18n_proj, version, mod_id_file, change_note=args.change_note, dry_run=False)


if __name__ == "__main__":
    try:
        main()
    except ScriptError as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        raise SystemExit(1) from None
