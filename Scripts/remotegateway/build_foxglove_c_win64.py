#!/usr/bin/env python3
"""Build the Phase171 foxglove_c remote-access DLL for Windows x64.

The script keeps native build outputs outside Packages by default. Use
    --copy-to-package only after reviewing the produced DLL. The committed package
    manifest remains the trust anchor unless --update-package-manifest
    is explicitly supplied.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import time
from contextlib import contextmanager
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
FOXGLOVE_SOURCE_RELATIVE = "third-party/foxglove-sdk-remotegateway"
CRATE = ROOT / FOXGLOVE_SOURCE_RELATIVE / "c"
STAGING_RELATIVE = "build/remotegateway/foxglove-c-win64"
STAGING = ROOT / STAGING_RELATIVE
PACKAGE_PLUGIN_RELATIVE = (
    "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/Plugins/Windows/x86_64"
)
PACKAGE_PLUGIN_DIR = (
    ROOT / PACKAGE_PLUGIN_RELATIVE
)
CANONICAL_STAGING = STAGING
CANONICAL_PACKAGE_PLUGIN_DIR = PACKAGE_PLUGIN_DIR
PACKAGE_MANIFEST_NAME = "foxglove-gateway-native-artifact.json"
DEVICE_TOKEN_ENVIRONMENT_VARIABLE = "FOXGLOVE_DEVICE_TOKEN"
APPROVED_ARTIFACTS = ("foxglove.dll", "foxglove.dll.lib")
PDB_ARTIFACT = "foxglove.pdb"
ALLOWED_ARTIFACTS = frozenset((*APPROVED_ARTIFACTS, PDB_ARTIFACT))
TARGET_TRIPLE = "x86_64-pc-windows-msvc"
NATIVE_LOCK_WAIT_SECONDS = 30.0
EXPECTED_FOXGLOVE_COMMIT = "ce6d8cd4f8833a8a98c8f8aceff4717d10535711"
EXPECTED_FOXGLOVE_HEADER_SHA256 = "cfb733bd2b8dd9aaad9abaeb7fc3b558bb7f25c6bcd4066dcc2263de59440605"
EXPECTED_FOXGLOVE_CARGO_LOCK_SHA256 = "3ad70d13abbde8293e9ed31b94fd40e96cf44b4e3f851477f8470735dd09e7e9"
FOXGLOVE_ROOT = CRATE.parent
FOXGLOVE_HEADER = CRATE / "include" / "foxglove-c" / "foxglove-c.h"


def parse_args() -> argparse.Namespace:
    """Parse CLI options for the native gateway build."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--target-dir",
        default=os.environ.get("UNITY2FOXGLOVE_REMOTE_GATEWAY_TARGET_DIR", r"C:\u2fg171target"),
        help="Short Cargo target directory. Keep this short to avoid MSVC include path failures.",
    )
    parser.add_argument(
        "--libclang-path",
        default=os.environ.get("LIBCLANG_PATH"),
        help="Directory containing libclang.dll. Defaults to the repo-local LLVM extraction if present.",
    )
    parser.add_argument(
        "--copy-to-package",
        action="store_true",
        help="Copy approved native artifacts into the optional package plugin folder without replacing its manifest.",
    )
    parser.add_argument(
        "--update-package-manifest",
        action="store_true",
        help="Also replace the package manifest with the generated one (requires --copy-to-package; review and commit it before skip-build acceptance).",
    )
    parser.add_argument(
        "--include-pdb",
        action="store_true",
        help="Also copy foxglove.pdb for local symbol debugging. Off by default because PDBs can expose build-machine paths.",
    )
    return parser.parse_args()


def find_repo_local_libclang() -> str | None:
    """Return the repo-local libclang directory when the extraction exists."""
    candidate = ROOT / "build" / "remotegateway" / "tools" / "llvm-22.1.8-extract" / "bin"
    if (candidate / "libclang.dll").exists():
        return str(candidate)
    return None


def run(command: list[str], *, cwd: Path, env: dict[str, str]) -> None:
    """Run one subprocess command with visible command logging."""
    print("+", " ".join(command), flush=True)
    subprocess.run(command, cwd=str(cwd), env=env, check=True)


def sha256(path: Path) -> str:
    """Compute a SHA-256 digest for a file."""
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def sha256_pinned_source(path: Path) -> str:
    """Compute a digest from the pinned Git blob, not checkout newline conversion."""
    relative = path.resolve().relative_to(FOXGLOVE_ROOT.resolve()).as_posix()
    completed = subprocess.run(
        [
            "git",
            "-C",
            str(FOXGLOVE_ROOT),
            "show",
            f"{EXPECTED_FOXGLOVE_COMMIT}:{relative}",
        ],
        check=True,
        capture_output=True,
    )
    return hashlib.sha256(completed.stdout).hexdigest()


def foxglove_source_revision() -> str:
    """Return the pinned Foxglove SDK revision or fail closed."""
    completed = subprocess.run(
        ["git", "-C", str(FOXGLOVE_ROOT), "rev-parse", "HEAD"],
        check=True,
        capture_output=True,
        text=True,
    )
    revision = completed.stdout.strip()
    if revision != EXPECTED_FOXGLOVE_COMMIT:
        raise RuntimeError(
            "Foxglove SDK revision mismatch: "
            f"expected {EXPECTED_FOXGLOVE_COMMIT}, got {revision or '<missing>'}"
        )
    status = subprocess.run(
        [
            "git",
            "-C",
            str(FOXGLOVE_ROOT),
            "status",
            "--porcelain=v1",
            "--untracked-files=all",
        ],
        check=True,
        capture_output=True,
        text=True,
    )
    if status.stdout.strip():
        raise RuntimeError("Foxglove SDK checkout is dirty; refusing to build local source changes")
    return revision


def build_environment(args: argparse.Namespace) -> dict[str, str]:
    """Build the Cargo/MSVC environment used for a static CRT gateway DLL."""
    env = os.environ.copy()
    env.pop(DEVICE_TOKEN_ENVIRONMENT_VARIABLE, None)
    libclang_path = args.libclang_path or find_repo_local_libclang()
    if libclang_path:
        env["LIBCLANG_PATH"] = libclang_path
        env["PATH"] = libclang_path + os.pathsep + env.get("PATH", "")

    cargo_home = Path.home() / ".cargo" / "bin"
    env["PATH"] = str(cargo_home) + os.pathsep + env.get("PATH", "")
    env["CARGO_TARGET_DIR"] = str(validate_target_dir(resolve_target_dir(args.target_dir)))
    # Pin the target instead of relying on an inherited Cargo configuration.
    env["CARGO_BUILD_TARGET"] = TARGET_TRIPLE
    env["AWS_LC_SYS_PREBUILT_NASM"] = "1"
    env["RUSTFLAGS"] = "-C target-feature=+crt-static"
    env["CXXFLAGS_x86_64_pc_windows_msvc"] = "/MT"
    env["CFLAGS_x86_64_pc_windows_msvc"] = "/MT"
    return env


def resolve_target_dir(value: str | os.PathLike[str]) -> Path:
    """Resolve target paths once so Cargo and manifest publication share a base."""
    candidate = Path(value).expanduser()
    return candidate if candidate.is_absolute() else ROOT / candidate


def validate_target_dir(target_dir: Path) -> Path:
    """Reject target outputs inside repository source or package trees."""
    resolved = target_dir.resolve()
    forbidden = tuple(
        (ROOT / name).resolve()
        for name in ("Packages", "third-party", "Scripts", "Unity2Foxglove")
    )
    if any(resolved == path or path in resolved.parents for path in forbidden):
        raise ValueError(f"Cargo target directory must not be inside a source tree: {resolved}")
    return resolved


def validate_repo_destination(path: Path, label: str) -> None:
    """Reject symlink/junction destinations that escape the repository boundary."""
    lexical = Path(path)
    if lexical == CANONICAL_STAGING or lexical == CANONICAL_PACKAGE_PLUGIN_DIR or ROOT in lexical.parents:
        resolved = lexical.resolve()
        try:
            resolved.relative_to(ROOT.resolve())
        except ValueError as error:
            raise ValueError(f"{label} escapes repository boundary: {resolved}") from error


def selected_artifacts(include_pdb: bool) -> tuple[str, ...]:
    """Return the reviewed artifact list for this invocation."""
    return APPROVED_ARTIFACTS + ((PDB_ARTIFACT,) if include_pdb else ())


def release_dir(target_dir: Path) -> Path:
    """Return the Cargo output directory for the pinned target triple."""
    return target_dir / TARGET_TRIPLE / "release"


def ensure_fresh_artifacts(target_dir: Path, artifact_names: tuple[str, ...], started_at: float) -> None:
    """Reject successful Cargo exits that leave stale artifacts in place."""
    release = release_dir(target_dir)
    for name in artifact_names:
        artifact = release / name
        if not artifact.is_file():
            raise FileNotFoundError(f"Missing selected artifact: {artifact}")
        if artifact.stat().st_mtime < started_at:
            raise RuntimeError(f"Stale selected artifact: {artifact}")


@contextmanager
def native_build_lock():
    """Serialize builders that share staging and package promotion state."""
    lock = ROOT / "build" / ".remotegateway.lock"
    lock.parent.mkdir(parents=True, exist_ok=True)
    deadline = time.monotonic() + NATIVE_LOCK_WAIT_SECONDS
    acquired = False
    while time.monotonic() < deadline:
        try:
            descriptor = os.open(lock, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
            os.close(descriptor)
            acquired = True
            break
        except FileExistsError:
            time.sleep(0.05)
    if not acquired:
        raise TimeoutError(f"Timed out acquiring native build lock: {lock}")
    try:
        yield
    finally:
        try:
            lock.unlink()
        except FileNotFoundError:
            pass


def write_manifest(target_dir: Path, env: dict[str, str], artifact_names: tuple[str, ...]) -> Path:
    """Write reviewed native artifact metadata into the staging directory."""
    dll = release_dir(target_dir) / "foxglove.dll"
    if not dll.is_file():
        raise FileNotFoundError(dll)
    source_commit = foxglove_source_revision()
    cargo_lock = FOXGLOVE_ROOT / "Cargo.lock"
    if not cargo_lock.is_file():
        raise FileNotFoundError(cargo_lock)
    if not FOXGLOVE_HEADER.is_file():
        raise FileNotFoundError(FOXGLOVE_HEADER)
    artifacts = {}
    for name in artifact_names:
        artifact = release_dir(target_dir) / name
        if not artifact.is_file():
            raise FileNotFoundError(f"Missing selected artifact: {artifact}")
        artifacts[name] = {
            "sha256": sha256(artifact),
            "sizeBytes": artifact.stat().st_size,
        }

    tracked = json.loads((PACKAGE_PLUGIN_DIR / PACKAGE_MANIFEST_NAME).read_text(encoding="utf-8"))
    manifest = {
        "artifact": "foxglove.dll",
        "platform": "windows-x64",
        "target": env.get("CARGO_BUILD_TARGET", TARGET_TRIPLE),
        "source": f"{FOXGLOVE_SOURCE_RELATIVE}/c",
        "sourceCommit": source_commit,
        "cHeaderSha256": sha256_pinned_source(FOXGLOVE_HEADER),
        "cargoLockSha256": sha256_pinned_source(cargo_lock),
        "features": "remote-access",
        "rustflags": env["RUSTFLAGS"],
        "cflags": env["CFLAGS_x86_64_pc_windows_msvc"],
        "cxxflags": env["CXXFLAGS_x86_64_pc_windows_msvc"],
        "environment": {
            "AWS_LC_SYS_PREBUILT_NASM": env["AWS_LC_SYS_PREBUILT_NASM"],
            "CARGO_TARGET_DIR": "<build-local>",
            "RUSTUP_TOOLCHAIN": env.get("RUSTUP_TOOLCHAIN", "default"),
            "cargoLock": "present",
        },
        "sha256": sha256(dll),
        "sizeBytes": dll.stat().st_size,
        "artifacts": artifacts,
        "sideDependencies": tracked["sideDependencies"],
        "notes": tracked["notes"],
    }

    validate_repo_destination(STAGING, "staging")
    STAGING.mkdir(parents=True, exist_ok=True)
    manifest_path = STAGING / "foxglove-gateway-native-artifact.json"
    temporary_manifest = manifest_path.with_suffix(manifest_path.suffix + ".tmp")
    temporary_manifest.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    os.replace(temporary_manifest, manifest_path)
    return manifest_path


def copy_approved_artifacts(
    target_dir: Path,
    manifest_path: Path,
    artifact_names: tuple[str, ...],
    *,
    copy_manifest: bool = False,
) -> None:
    """Copy approved DLL-side artifacts without silently replacing trust metadata."""
    unapproved = sorted(set(artifact_names) - ALLOWED_ARTIFACTS)
    if unapproved:
        raise ValueError(f"unapproved artifact name(s): {', '.join(unapproved)}")
    if len(set(artifact_names)) != len(artifact_names):
        raise ValueError("artifact selection contains duplicate names")
    manifest_data = json.loads(manifest_path.read_text(encoding="utf-8")) if manifest_path.is_file() else {}
    expected_hashes = {
        name: str(meta.get("sha256", ""))
        for name, meta in manifest_data.get("artifacts", {}).items()
        if isinstance(meta, dict)
    }
    if "artifacts" in manifest_data and "foxglove.dll" in artifact_names and manifest_data.get("sha256"):
        expected_hashes.setdefault("foxglove.dll", str(manifest_data["sha256"]))
    validate_repo_destination(PACKAGE_PLUGIN_DIR, "package plugin destination")
    PACKAGE_PLUGIN_DIR.mkdir(parents=True, exist_ok=True)
    expected_names = ALLOWED_ARTIFACTS | {PACKAGE_MANIFEST_NAME}
    expected_names |= {f"{name}.meta" for name in expected_names}
    unexpected = sorted(
        path.name
        for path in PACKAGE_PLUGIN_DIR.iterdir()
        if path.is_file() and path.name not in expected_names
    )
    if unexpected:
        raise ValueError(f"package plugin contains unapproved files: {', '.join(unexpected)}")
    for stale_name in sorted(ALLOWED_ARTIFACTS - set(artifact_names)):
        stale = PACKAGE_PLUGIN_DIR / stale_name
        if stale.is_file():
            stale.unlink()
    for name in artifact_names:
        source = release_dir(target_dir) / name
        if source.is_file():
            destination = PACKAGE_PLUGIN_DIR / name
            temporary_destination = destination.with_suffix(destination.suffix + ".tmp")
            expected = expected_hashes.get(name)
            if expected and sha256(source) != expected:
                raise RuntimeError(f"Source artifact changed after manifest hashing: {source}")
            try:
                shutil.copy2(source, temporary_destination)
                if expected and sha256(temporary_destination) != expected:
                    raise RuntimeError(f"Source artifact changed after manifest hashing: {source}")
                os.replace(temporary_destination, destination)
            finally:
                if temporary_destination.exists():
                    temporary_destination.unlink()
    if copy_manifest:
        if manifest_path.name != PACKAGE_MANIFEST_NAME:
            raise ValueError(
                f"manifest must be named {PACKAGE_MANIFEST_NAME!r} before it can be copied"
            )
        if not manifest_path.is_file():
            raise FileNotFoundError(manifest_path)
        destination = PACKAGE_PLUGIN_DIR / PACKAGE_MANIFEST_NAME
        temporary_destination = destination.with_suffix(destination.suffix + ".tmp")
        shutil.copy2(manifest_path, temporary_destination)
        os.replace(temporary_destination, destination)


def main() -> int:
    """Build the native gateway artifact and optionally copy it into the package."""
    args = parse_args()
    if args.update_package_manifest and not args.copy_to_package:
        raise SystemExit("--update-package-manifest requires --copy-to-package")
    target_dir = validate_target_dir(resolve_target_dir(args.target_dir))
    env = build_environment(args)
    artifact_names = selected_artifacts(args.include_pdb)

    with native_build_lock():
        build_started = time.time()
        foxglove_source_revision()
        run(["cargo", "build", "--release", "--features", "remote-access"], cwd=CRATE, env=env)
        ensure_fresh_artifacts(target_dir, artifact_names, build_started)
        manifest_path = write_manifest(target_dir, env, artifact_names)
        print(f"Wrote {manifest_path.relative_to(ROOT)}")

        if args.copy_to_package:
            copy_approved_artifacts(
                target_dir,
                manifest_path,
                artifact_names,
                copy_manifest=args.update_package_manifest,
            )
            print(f"Copied approved artifacts to {PACKAGE_PLUGIN_DIR.relative_to(ROOT)}")
            if args.update_package_manifest:
                print("Updated package manifest explicitly; review and commit it before using --skip-native-build.")
                print("sideDependencies was kept from the old manifest; check it with dumpbin /dependents.")
        else:
            print("Package copy skipped; pass --copy-to-package after reviewing artifacts.")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
