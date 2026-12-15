# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Generate FoxRun partials for the temporary combined-positive Unity project."""

from __future__ import annotations

from pathlib import Path
import subprocess

from .common import REPO_ROOT

_REFERENCE_PROJECT = REPO_ROOT / "Unity2Foxglove"
_ANALYZER = (
    REPO_ROOT / "Packages" / "dev.unity2foxglove.sdk" / "Editor" / "SourceGenerators"
    / "analyzers" / "dotnet" / "cs" / "FoxgloveLogSourceGenerator.dll"
)
_ADAPTER_REFERENCES = ("Unity.FoxgloveSDK.ref.dll", "Unity.RerunSDK.ref.dll", "Unity.FoxgloveSDK.Rerun.ref.dll")


def _compile_reference_project(unity: Path, project: Path) -> Path:
    """Compile the repository Unity project and return its fresh SDK compiler response file."""
    generator_log = project / "GeneratorBuild" / "unity-reference.log"
    generator_log.parent.mkdir(parents=True, exist_ok=True)
    result = subprocess.run(
        [
            str(unity),
            "-batchmode",
            "-nographics",
            "-quit",
            "-buildTarget",
            "StandaloneWindows64",
            "-projectPath",
            str(_REFERENCE_PROJECT),
            "-logFile",
            str(generator_log),
        ],
        cwd=REPO_ROOT,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.STDOUT,
        timeout=1800,
        check=False,
    )
    if result.returncode != 0:
        raise RuntimeError(
            "Unity SDK reference compilation failed; see " + str(generator_log))
    rsp_candidates = sorted(
        (_REFERENCE_PROJECT / "Library" / "Bee" / "artifacts").glob(
            "*/Unity.FoxgloveSDK.rsp"),
        key=lambda path: path.stat().st_mtime,
        reverse=True,
    )
    if not rsp_candidates:
        raise RuntimeError(
            "Unity SDK compiler references were not produced by the current Unity invocation")
    return rsp_candidates[0]


def compiler_arguments(rsp_path: Path) -> list[str]:
    """Read the freshly compiled Unity SDK response file into compiler arguments."""
    lines = rsp_path.read_text(encoding="utf-8-sig").splitlines()
    arguments = []
    for line in lines:
        if line.startswith(("-out:", "-refout:", "-r:", "-analyzer:", "/additionalfile:")):
            continue
        if line.startswith('"'):
            continue
        arguments.append(line)
    for line in lines:
        if not line.startswith("-r:"):
            continue
        value = line[3:].strip().strip('"')
        reference = Path(value)
        if not reference.is_absolute():
            reference = _REFERENCE_PROJECT / reference
        arguments.append(f'-r:"{reference.resolve()}"')
    for name in _ADAPTER_REFERENCES:
        reference = rsp_path.parent / name
        if reference.is_file():
            arguments.append(f'-r:"{reference.resolve()}"')
    return arguments


def _run_generator(
    roslyn: tuple[Path, Path],
    project: Path,
    rsp_path: Path,
    name: str,
    output: Path,
    sources: list[Path],
) -> None:
    """Run the packaged FoxRun analyzer for one temporary source set."""
    dotnet, csc = roslyn
    output.mkdir(parents=True, exist_ok=True)
    intermediate = project / "GeneratorBuild" / name
    intermediate.mkdir(parents=True, exist_ok=True)
    response = intermediate / "generator.rsp"
    dll = intermediate / "generator.dll"
    arguments = compiler_arguments(rsp_path)
    arguments.extend([
        f'-out:"{dll.resolve()}"',
        f'-generatedfilesout:"{output.resolve()}"',
        f'-analyzer:"{_ANALYZER.resolve()}"',
        *[f'"{source.resolve()}"' for source in sources],
    ])
    response.write_text("\n".join(arguments), encoding="utf-8")
    result = subprocess.run(
        [str(dotnet), str(csc), f'@{response.resolve()}'],
        cwd=_REFERENCE_PROJECT,
        capture_output=True,
        text=True,
        check=False,
    )
    if result.returncode != 0:
        raise RuntimeError(
            "FoxRun source generation failed\n" + result.stdout + result.stderr)


def generate_foxrun_sources(unity: Path, project: Path, probe_root: Path) -> None:
    """Generate the temporary project's FoxRun partials with the packaged analyzer."""
    rsp_path = _compile_reference_project(unity, project)
    csc = unity.parent / "Data" / "DotNetSdkRoslyn" / "csc.dll"
    dotnet = unity.parent / "Data" / "NetCoreRuntime" / "dotnet.exe"
    if not csc.is_file() or not dotnet.is_file() or not _ANALYZER.is_file():
        raise RuntimeError("Unity Roslyn compiler or FoxRun analyzer is unavailable")

    generated_capture = project / "Assets" / "Capture"
    _run_generator(
        (dotnet, csc), project, rsp_path, "capture", generated_capture,
        [generated_capture / "CapturePlayer.cs"])
    _run_generator(
        (dotnet, csc), project, rsp_path, "tests", probe_root / "Generated",
        [probe_root / "RerunCaptureProbe.cs", probe_root / "RerunExplicitProbe.cs"])
