#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Run the three Unity package combinations required by the Rerun adapter."""

from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(errors="replace")

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_UNITY = Path(r"C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe")
MACRO = "UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS"
RERUN_COMMIT = "da3a2474e63aa86e9adf16b4b6fea27012c614f1"


def _write_json(path: Path, value: dict) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")


def _write_project_settings(source: Path, destination: Path, defines: tuple[str, ...]) -> None:
    text = source.read_text(encoding="utf-8")
    value = ";".join(defines)
    pattern = re.compile(r"(?m)^  scriptingDefineSymbols:\r?\n(?:    .*\r?\n)?")
    replacement = f"  scriptingDefineSymbols:\n    Standalone: {value}\n    Editor: {value}\n"
    text, count = pattern.subn(replacement, text, count=1)
    if count != 1:
        raise RuntimeError("ProjectSettings.asset has no scriptingDefineSymbols block")
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text(text, encoding="utf-8")


def _write_il2cpp_builder(project: Path) -> None:
    builder = project / "Assets" / "Editor" / "RerunIl2CppValidation.cs"
    builder.parent.mkdir(parents=True, exist_ok=True)
    builder.write_text(
        "using System;\n"
        "using UnityEditor;\n"
        "using UnityEditor.SceneManagement;\n"
        "using UnityEngine.SceneManagement;\n"
        "\n"
        "public static class RerunIl2CppValidation\n"
        "{\n"
        "    public static void Build()\n"
        "    {\n"
        "        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);\n"
        "        var scenePath = \"Assets/Validation.unity\";\n"
        "        EditorSceneManager.SaveScene(scene, scenePath);\n"
        "        var output = Environment.GetEnvironmentVariable(\"RERUN_IL2CPP_OUTPUT\");\n"
        "        if (string.IsNullOrEmpty(output))\n"
        "            throw new InvalidOperationException(\"RERUN_IL2CPP_OUTPUT is required\");\n"
        "        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions\n"
        "        {\n"
        "            scenes = new[] { scenePath },\n"
        "            locationPathName = output,\n"
        "            target = BuildTarget.StandaloneWindows64,\n"
        "            options = BuildOptions.None\n"
        "        });\n"
        "        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)\n"
        "            EditorApplication.Exit(1);\n"
        "    }\n"
        "}\n",
        encoding="utf-8",
    )


def _write_integration_tests(project: Path, mode: str) -> None:
    if mode == "foxglove-only":
        references = ["Unity.FoxgloveSDK"]
        expected = "Unity.FoxgloveSDK"
    elif mode == "rerun-only":
        references = ["Unity.RerunSDK"]
        expected = "Unity.RerunSDK"
    else:
        references = ["Unity.FoxgloveSDK.Rerun"]
        expected = "Unity.FoxgloveSDK.Rerun"
    tests = project / "Assets" / "Tests"
    tests.mkdir(parents=True, exist_ok=True)
    _write_json(
        tests / "RerunIntegration.Tests.asmdef",
        {
            "name": "RerunIntegration.Tests",
            "references": references,
            "includePlatforms": ["Editor"],
            "autoReferenced": False,
            "defineConstraints": ["UNITY_INCLUDE_TESTS"],
            "optionalUnityReferences": ["TestAssemblies"],
        },
    )
    source = [
        "using System;",
        "using NUnit.Framework;",
        "using UnityEngine;",
        "",
        "public sealed class RerunIntegrationTests",
        "{",
        "    [Test]",
        "    public void ExpectedPackageAssemblyLoads()",
        "    {",
        f'        Assert.That(Array.Exists(AppDomain.CurrentDomain.GetAssemblies(), assembly => assembly.GetName().Name == "{expected}"), Is.True);',
        "    }",
    ]
    if mode == "combined-positive":
        source.extend(
            [
                "",
                "    [Test]",
                "    public void ProviderReportsOneReadyPublishContract()",
                "    {",
                "        var gameObject = new GameObject(\"RerunIntegration\");",
                "        try",
                "        {",
                "            var provider = gameObject.AddComponent<Unity.FoxgloveSDK.Rerun.RerunTransportProvider>();",
                "            Assert.That(provider.TryCaptureSession(1, out var session, out var reason), Is.True, reason);",
                "            try",
                "            {",
                "                var status = ((Unity.FoxgloveSDK.Components.IFoxRunTransportStatusSource)session).CaptureStatus(Unity.FoxgloveSDK.Components.FoxRunTransportCapabilities.Publish);",
                "                Assert.That(status.Publish.ObservedContractCount, Is.EqualTo(1));",
                "                Assert.That(status.Publish.ReadyContractCount, Is.EqualTo(1));",
                "            }",
                "            finally",
                "            {",
                "                session.Dispose();",
                "            }",
                "        }",
                "        finally",
                "        {",
                "            UnityEngine.Object.DestroyImmediate(gameObject);",
                "        }",
                "    }",
                "",
                "    [Test]",
                "    public void ProviderRejectsInvalidOutputInitialization()",
                "    {",
                "        var gameObject = new GameObject(\"RerunIntegrationInvalid\");",
                "        try",
                "        {",
                "            var provider = gameObject.AddComponent<Unity.FoxgloveSDK.Rerun.RerunTransportProvider>();",
                "            typeof(Unity.FoxgloveSDK.Rerun.RerunTransportProvider).GetField(\"_applicationId\", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(provider, string.Empty);",
                "            Assert.That(provider.TryCaptureSession(2, out var session, out var reason), Is.False);",
                "            Assert.That(session, Is.Null);",
                "            Assert.That(reason, Is.Not.Empty);",
                "        }",
                "        finally",
                "        {",
                "            UnityEngine.Object.DestroyImmediate(gameObject);",
                "        }",
                "    }",
            ]
        )
    source.extend(["}", ""])
    (tests / "RerunIntegrationTests.cs").write_text("\n".join(source), encoding="utf-8")


def _manifest_path(project: Path) -> Path:
    return project / "Packages" / "manifest.json"


def _create_project(
    project: Path,
    rerun_sdk: Path,
    mode: str,
    include_sdk: bool,
    include_rerun: bool,
    include_adapter: bool,
    defines: tuple[str, ...],
) -> None:
    if project.exists():
        shutil.rmtree(project)
    project.mkdir(parents=True)
    (project / "Assets").mkdir()
    settings = project / "ProjectSettings"
    settings.mkdir()
    source_settings = REPO_ROOT / "Unity2Foxglove" / "ProjectSettings"
    shutil.copy2(source_settings / "ProjectVersion.txt", settings / "ProjectVersion.txt")
    shutil.copy2(source_settings / "ProjectSettings.asset", settings / "ProjectSettings.asset")
    _write_project_settings(settings / "ProjectSettings.asset", settings / "ProjectSettings.asset", defines)
    _write_il2cpp_builder(project)
    _write_integration_tests(project, mode)

    packages = {
        "com.unity.test-framework": "1.6.0",
        "com.unity.modules.imageconversion": "1.0.0",
        "com.unity.modules.physics": "1.0.0",
    }
    if include_sdk:
        packages["dev.unity2foxglove.sdk"] = "file:" + str(
            Path(os.path.relpath(REPO_ROOT / "Packages" / "dev.unity2foxglove.sdk", project / "Packages"))
        ).replace("\\", "/")
    if include_rerun:
        packages["dev.unity2rerun.sdk"] = "file:" + str(
            Path(os.path.relpath(rerun_sdk / "Packages" / "dev.unity2rerun.sdk", project / "Packages"))
        ).replace("\\", "/")
    if include_adapter:
        packages["dev.unity2foxglove.rerun"] = "file:" + str(
            Path(os.path.relpath(REPO_ROOT / "Packages" / "dev.unity2foxglove.rerun", project / "Packages"))
        ).replace("\\", "/")
    manifest = {"dependencies": packages}
    _write_json(_manifest_path(project), manifest)


def _run(command: list[str], log: Path, environment: dict[str, str], timeout: int) -> tuple[int, str]:
    log.parent.mkdir(parents=True, exist_ok=True)
    with log.open("w", encoding="utf-8") as stream:
        result = subprocess.run(
            command,
            cwd=REPO_ROOT,
            env=environment,
            stdout=stream,
            stderr=subprocess.STDOUT,
            timeout=timeout,
            check=False,
        )
    return result.returncode, log.read_text(encoding="utf-8", errors="replace")


def _unity_command(unity: Path, project: Path, log: Path, *extra: str) -> list[str]:
    return [
        str(unity),
        "-batchmode",
        "-nographics",
        "-quit",
        "-buildTarget",
        "StandaloneWindows64",
        "-projectPath",
        str(project),
        "-logFile",
        str(log),
        *extra,
    ]


def _assert_negative(log: str, exit_code: int) -> None:
    markers = (
        "CS1704",
        "same simple name",
        "already been imported",
        "Multiple precompiled assemblies",
        "duplicate assembly",
    )
    if exit_code == 0 or not any(marker.lower() in log.lower() for marker in markers):
        raise RuntimeError("Combined mode without the external-dependency define did not expose the duplicate assembly")


def _run_mode(unity: Path, project: Path, mode: str, run_il2cpp: bool, timeout: int, output: Path) -> dict:
    log = output / "compile.log"
    environment = os.environ.copy()
    compile_code, compile_log = _run(_unity_command(unity, project, log), log, environment, timeout)
    if mode == "combined-negative":
        _assert_negative(compile_log, compile_code)
        return {"compile": "PASS_NEGATIVE_CONTROL", "log": str(log)}
    if compile_code != 0:
        raise RuntimeError(f"{mode} Unity compile failed, see {log}")

    tests = output / "editmode-results.xml"
    test_log = output / "editmode.log"
    test_command = [
        str(unity),
        "-batchmode",
        "-nographics",
        "-runTests",
        "-testPlatform",
        "EditMode",
        "-testResults",
        str(tests),
        "-projectPath",
        str(project),
        "-logFile",
        str(test_log),
    ]
    test_code, _ = _run(test_command, test_log, environment, timeout)
    if test_code != 0 or not tests.is_file():
        raise RuntimeError(f"{mode} Unity EditMode tests failed, see {test_log}")

    result = {"compile": "PASS", "tests": "PASS", "log": str(log), "test_results": str(tests)}
    if run_il2cpp:
        il2cpp_log = output / "il2cpp.log"
        il2cpp_output = output / "Player" / "RerunValidation.exe"
        environment["RERUN_IL2CPP_OUTPUT"] = str(il2cpp_output)
        il2cpp_code, _ = _run(
            _unity_command(unity, project, il2cpp_log, "-executeMethod", "RerunIl2CppValidation.Build"),
            il2cpp_log,
            environment,
            timeout,
        )
        if il2cpp_code != 0 or not il2cpp_output.exists():
            raise RuntimeError(f"{mode} Windows IL2CPP build failed, see {il2cpp_log}")
        result["il2cpp"] = "PASS"
        result["il2cpp_log"] = str(il2cpp_log)
    return result


def run(unity: Path, rerun_sdk: Path, output: Path, timeout: int, run_il2cpp: bool) -> int:
    unity = unity.resolve()
    rerun_sdk = rerun_sdk.resolve()
    output = output.resolve()
    if not unity.is_file():
        raise RuntimeError(f"Unity executable not found: {unity}")
    if not (rerun_sdk / "Packages" / "dev.unity2rerun.sdk" / "package.json").is_file():
        raise RuntimeError(f"Rerun SDK package not found: {rerun_sdk}")
    output.mkdir(parents=True, exist_ok=True)
    modes = (
        ("foxglove-only", True, False, False, ()),
        ("rerun-only", False, True, False, ()),
        ("combined-negative", True, True, True, ()),
        ("combined-positive", True, True, True, (MACRO,)),
    )
    results = {}
    for mode, include_sdk, include_rerun, include_adapter, defines in modes:
        project = output / mode / "Project"
        _create_project(project, rerun_sdk, mode, include_sdk, include_rerun, include_adapter, defines)
        results[mode] = _run_mode(unity, project, mode, run_il2cpp, timeout, output / mode)
    _write_json(output / "summary.json", {"rerun_sdk": RERUN_COMMIT, "modes": results})
    print(json.dumps(results, indent=2))
    return 0


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--unity", type=Path, default=DEFAULT_UNITY)
    parser.add_argument("--rerun-sdk-path", type=Path, required=True)
    parser.add_argument("--output", type=Path, default=REPO_ROOT / "build" / "rerun-integration")
    parser.add_argument("--timeout-seconds", type=int, default=3600)
    parser.add_argument("--skip-il2cpp", action="store_true")
    args = parser.parse_args(argv)
    try:
        return run(args.unity, args.rerun_sdk_path, args.output, args.timeout_seconds, not args.skip_il2cpp)
    except (OSError, RuntimeError, subprocess.TimeoutExpired) as exc:
        print(f"RERUN_INTEGRATION_FAIL: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
