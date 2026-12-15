#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Run the four Unity package combinations required by the Rerun adapter."""

from __future__ import annotations

import argparse
import datetime as _datetime
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(errors="replace")

REPO_ROOT = Path(__file__).resolve().parents[2]
if str(REPO_ROOT) not in sys.path:
    sys.path.insert(0, str(REPO_ROOT))

from Scripts.release.regression_checks.test_release_tooling import (  # noqa: E402
    rerun_dependency_uniqueness_tests as dep_gate,
)

DEFAULT_UNITY = Path(r"C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe")
MACRO = "UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS"
RERUN_COMMIT = dep_gate.load_dependency_lock()["rerun_repository"]["commit"]
_LOCKED_SHARED_ASSEMBLIES = tuple(
    entry["assembly_name"] for entry in dep_gate.load_dependency_lock()["shared_assemblies"]
)

_STANDARD_UNITY_MODULES = {
    "com.unity.burst": "1.8.29",
    "com.unity.collections": "2.6.5",
    "com.unity.test-framework": "1.6.0",
    "com.unity.ugui": "2.0.0",
    "com.unity.modules.imageconversion": "1.0.0",
    "com.unity.modules.imgui": "1.0.0",
    "com.unity.modules.jsonserialize": "1.0.0",
    "com.unity.modules.physics": "1.0.0",
    "com.unity.modules.ui": "1.0.0",
    "com.unity.modules.uielements": "1.0.0",
    "com.unity.modules.unitywebrequest": "1.0.0",
}


def _write_json(path: Path, value: dict) -> None:
    """Write a formatted JSON object with UTF-8 encoding."""
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")


def _write_project_settings(source: Path, destination: Path, defines: tuple[str, ...]) -> None:
    """Rewrite scriptingDefineSymbols in ProjectSettings.asset for one validation mode."""
    text = source.read_text(encoding="utf-8")
    pattern = re.compile(r"(?m)^  scriptingDefineSymbols:(?: \{\})?\r?\n(?:    .*\r?\n)*")
    if defines:
        value = ";".join(defines)
        replacement = f"  scriptingDefineSymbols:\n    Standalone: {value}\n"
    else:
        replacement = "  scriptingDefineSymbols: {}\n"
    text, count = pattern.subn(replacement, text, count=1)
    if count != 1:
        raise RuntimeError("ProjectSettings.asset has no scriptingDefineSymbols block")
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text(text, encoding="utf-8")


def _generate_foxrun_sources(unity: Path, project: Path, probe_root: Path) -> None:
    """Generate the temporary project's FoxRun partials with the packaged analyzer."""
    unity_project = REPO_ROOT / "Unity2Foxglove"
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
            str(unity_project),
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
        (unity_project / "Library" / "Bee" / "artifacts").glob(
            "*/Unity.FoxgloveSDK.rsp"),
        key=lambda path: path.stat().st_mtime,
        reverse=True,
    )
    if not rsp_candidates:
        raise RuntimeError(
            "Unity SDK compiler references were not produced by the current Unity invocation")
    rsp_path = rsp_candidates[0]
    artifacts = rsp_path.parent

    def compiler_arguments() -> list[str]:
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
                reference = unity_project / reference
            arguments.append(f'-r:"{reference.resolve()}"')
        for name in ("Unity.FoxgloveSDK.ref.dll", "Unity.RerunSDK.ref.dll", "Unity.FoxgloveSDK.Rerun.ref.dll"):
            reference = artifacts / name
            if reference.is_file():
                arguments.append(f'-r:"{reference.resolve()}"')
        return arguments

    csc = unity.parent / "Data" / "DotNetSdkRoslyn" / "csc.dll"
    dotnet = unity.parent / "Data" / "NetCoreRuntime" / "dotnet.exe"
    analyzer = REPO_ROOT / "Packages" / "dev.unity2foxglove.sdk" / "Editor" / "SourceGenerators" / "analyzers" / "dotnet" / "cs" / "FoxgloveLogSourceGenerator.dll"
    if not csc.is_file() or not dotnet.is_file() or not analyzer.is_file():
        raise RuntimeError("Unity Roslyn compiler or FoxRun analyzer is unavailable")

    def generate(name: str, output: Path, sources: list[Path]) -> None:
        """Run the packaged FoxRun analyzer for one temporary source set."""
        output.mkdir(parents=True, exist_ok=True)
        intermediate = project / "GeneratorBuild" / name
        intermediate.mkdir(parents=True, exist_ok=True)
        response = intermediate / "generator.rsp"
        dll = intermediate / "generator.dll"
        arguments = compiler_arguments()
        arguments.extend([
            f'-out:"{dll.resolve()}"',
            f'-generatedfilesout:"{output.resolve()}"',
            f'-analyzer:"{analyzer.resolve()}"',
            *[f'"{source.resolve()}"' for source in sources],
        ])
        response.write_text("\n".join(arguments), encoding="utf-8")
        result = subprocess.run(
            [str(dotnet), str(csc), f'@{response.resolve()}'],
            cwd=unity_project,
            capture_output=True,
            text=True,
            check=False,
        )
        if result.returncode != 0:
            raise RuntimeError(
                "FoxRun source generation failed\n" + result.stdout + result.stderr)

    generated_capture = project / "Assets" / "Capture"
    generate("capture", generated_capture, [generated_capture / "CapturePlayer.cs"])
    generated_tests = probe_root / "Generated"
    generate(
        "tests",
        generated_tests,
        [
            probe_root / "RerunCaptureProbe.cs",
            probe_root / "RerunExplicitProbe.cs",
        ],
    )


def _write_capture_probes(project: Path, adapter_package: Path) -> Path:
    probe_root = project / "Assets" / "CaptureProbes"
    probe_root.mkdir(parents=True, exist_ok=True)
    for name in ("RerunCaptureProbe.cs", "RerunExplicitProbe.cs"):
        shutil.copy2(
            adapter_package / "Tests" / "Runtime" / name,
            probe_root / name,
        )
    _write_json(
        probe_root / "RerunCaptureProbes.asmdef",
        {
            "name": "RerunCaptureProbes",
            "references": ["Unity.FoxgloveSDK", "Unity.FoxgloveSDK.Rerun", "Unity.RerunSDK"],
            "autoReferenced": False,
        },
    )
    tests_asmdef = adapter_package / "Tests" / "Runtime" / "Unity.FoxgloveSDK.Rerun.Tests.asmdef"
    tests = json.loads(tests_asmdef.read_text(encoding="utf-8"))
    tests["references"] = [*tests.get("references", []), "RerunCaptureProbes"]
    _write_json(tests_asmdef, tests)
    for name in ("RerunCaptureProbe.cs", "RerunExplicitProbe.cs"):
        (adapter_package / "Tests" / "Runtime" / name).unlink()
    return probe_root


def _write_capture_player(project: Path, references: list[str]) -> None:
    runtime = project / "Assets" / "Capture"
    _write_json(runtime / "CapturePlayer.asmdef", {
        "name": "CapturePlayer",
        "references": references,
        "autoReferenced": True,
    })
    (runtime / "CapturePlayer.cs").write_text(
        """using System.Collections;
using UnityEngine;
using Unity.FoxgloveSDK.Components;

public sealed partial class CapturePlayer : MonoBehaviour
{
    private int _reads;

    [FoxRun("/player/value", Policy = FoxRunPolicy.Trigger)]
    private int CaptureValue => ++_reads;

    private IEnumerator Start()
    {
        yield return null;
        var manager = GetComponent<FoxgloveManager>();
        var capture = (IFoxglovePublishCaptureSource)this;
        if (manager.IsRunning || !capture.FoxgloveLog_BeginCapture(0))
        {
            Application.Quit(1);
            yield break;
        }
        var published = manager.PublishGeneratedTransports(
            this, 0, "/player/value", null, 1700000000000000123UL);
        capture.FoxgloveLog_EndCapture(0);
        manager.enabled = false;
        if (_reads != 1 || !published.AllAccepted || published.Accepted != 1)
        {
            Application.Quit(2);
            yield break;
        }
        Debug.Log("RERUN_PLAYER_CAPTURE_OK");
        Application.Quit(0);
    }
}
""", encoding="utf-8")


def _write_il2cpp_builder(project: Path, mode: str) -> None:
    """Write the Editor asmdef and build entry point for Windows Standalone IL2CPP verification."""
    editor_dir = project / "Assets" / "Editor"
    editor_dir.mkdir(parents=True, exist_ok=True)
    if mode == "foxglove-only":
        references = ["Unity.FoxgloveSDK"]
        scene_setup_lines = [
            "        var host = new UnityEngine.GameObject(\"FoxgloveIl2CppHost\");",
            "        host.AddComponent<Unity.FoxgloveSDK.Components.FoxgloveManager>();",
        ]
    elif mode == "rerun-only":
        references = ["Unity.RerunSDK"]
        scene_setup_lines = [
            "        var host = new UnityEngine.GameObject(\"RerunOnlyIl2CppHost\");",
            "        host.AddComponent<Unity.RerunSDK.Unity.RerunManager>();",
        ]
    else:
        references = ["Unity.FoxgloveSDK", "Unity.RerunSDK", "Unity.FoxgloveSDK.Rerun"]
        scene_setup_lines = [
            "        var host = new UnityEngine.GameObject(\"RerunIl2CppHost\");",
            "        host.AddComponent<Unity.FoxgloveSDK.Components.FoxgloveManager>();",
            "        host.AddComponent<Unity.FoxgloveSDK.Rerun.RerunTransportProvider>();",
        ]
    if mode == "combined-positive":
        _write_capture_player(project, references)
        references = [*references, "CapturePlayer"]
        scene_setup_lines.extend([
            "        var manager = host.GetComponent<Unity.FoxgloveSDK.Components.FoxgloveManager>();",
            "        var serialized = new SerializedObject(manager);",
            '        serialized.FindProperty("_foxgloveOutputEnabled").boolValue = false;',
            "        serialized.ApplyModifiedPropertiesWithoutUndo();",
            "        var outputProvider = host.GetComponent<Unity.FoxgloveSDK.Rerun.RerunTransportProvider>();",
            '        var capturePath = Environment.GetEnvironmentVariable("RERUN_CAPTURE_PATH");',
            '        outputProvider.ConfigureFileOnly("capture-player", capturePath, 32, 4, 5000);',
            "        manager.ConfigureFoxRunTransports(new[] { outputProvider.Id.Value }, false, null);",
            "        host.AddComponent<CapturePlayer>();",
        ])
    _write_json(
        editor_dir / "RerunIl2CppValidation.asmdef",
        {
            "name": "RerunIl2CppValidation",
            "references": references,
            "includePlatforms": ["Editor"],
            "autoReferenced": False,
        },
    )
    setup_block = "\n".join(scene_setup_lines)
    shared_dll_literals = ", ".join(f'"{name}.dll"' for name in _LOCKED_SHARED_ASSEMBLIES)
    (editor_dir / "RerunIl2CppValidation.cs").write_text(
        "using System;\n"
        "using System.Collections.Generic;\n"
        "using System.IO;\n"
        "using UnityEditor;\n"
        "using UnityEditor.Build;\n"
        "using UnityEditor.SceneManagement;\n"
        "using UnityEngine;\n"
        "\n"
        "public static class RerunIl2CppValidation\n"
        "{\n"
        f"    private static readonly string[] SharedDllNames = new[] {{ {shared_dll_literals} }};\n"
        "\n"
        "    private static bool ConstraintsSatisfied(string[] constraints, HashSet<string> defines)\n"
        "    {\n"
        "        if (constraints == null || constraints.Length == 0)\n"
        "            return true;\n"
        "        foreach (var raw in constraints)\n"
        "        {\n"
        "            var token = (raw ?? string.Empty).Trim();\n"
        "            if (token.Length == 0)\n"
        "                continue;\n"
        "            if (token.StartsWith(\"!\", StringComparison.Ordinal))\n"
        "            {\n"
        "                if (defines.Contains(token.Substring(1).Trim()))\n"
        "                    return false;\n"
        "            }\n"
        "            else if (!defines.Contains(token))\n"
        "            {\n"
        "                return false;\n"
        "            }\n"
        "        }\n"
        "        return true;\n"
        "    }\n"
        "\n"
        "    private static bool IsActiveForEditor(PluginImporter importer)\n"
        "    {\n"
        "        return (importer.GetCompatibleWithAnyPlatform() && !importer.GetExcludeEditorFromAnyPlatform())\n"
        "            || importer.GetCompatibleWithEditor();\n"
        "    }\n"
        "\n"
        "    private static bool IsActiveForWin64(PluginImporter importer)\n"
        "    {\n"
        "        return (importer.GetCompatibleWithAnyPlatform() && !importer.GetExcludeFromAnyPlatform(BuildTarget.StandaloneWindows64))\n"
        "            || importer.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64);\n"
        "    }\n"
        "\n"
        "    public static void VerifySharedPluginOwnership()\n"
        "    {\n"
        "        var defineString = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Standalone) ?? string.Empty;\n"
        "        var defines = new HashSet<string>(\n"
        "            defineString.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries),\n"
        "            StringComparer.Ordinal);\n"
        "        var expectedPrefix = Environment.GetEnvironmentVariable(\"RERUN_EXPECTED_OWNER_PREFIX\") ?? string.Empty;\n"
        "        var importers = PluginImporter.GetAllImporters();\n"
        "        var failed = false;\n"
        "\n"
        "        foreach (var dllName in SharedDllNames)\n"
        "        {\n"
        "            var editorPaths = new List<string>();\n"
        "            var win64Paths = new List<string>();\n"
        "            foreach (var importer in importers)\n"
        "            {\n"
        "                if (importer == null || string.IsNullOrEmpty(importer.assetPath))\n"
        "                    continue;\n"
        "                var normalizedPath = importer.assetPath.Replace('\\\\', '/');\n"
        "                if (normalizedPath.IndexOf(\"/Editor/\", StringComparison.OrdinalIgnoreCase) >= 0\n"
        "                    || normalizedPath.IndexOf(\"/analyzers/\", StringComparison.OrdinalIgnoreCase) >= 0)\n"
        "                    continue;\n"
        "                if (!string.Equals(Path.GetFileName(normalizedPath), dllName, StringComparison.OrdinalIgnoreCase))\n"
        "                    continue;\n"
        "                if (!ConstraintsSatisfied(importer.DefineConstraints, defines))\n"
        "                    continue;\n"
        "                if (IsActiveForEditor(importer))\n"
        "                    editorPaths.Add(normalizedPath);\n"
        "                if (IsActiveForWin64(importer))\n"
        "                    win64Paths.Add(normalizedPath);\n"
        "            }\n"
        "            editorPaths.Sort(StringComparer.Ordinal);\n"
        "            win64Paths.Sort(StringComparer.Ordinal);\n"
        "            failed |= ValidateTarget(\"Editor\", dllName, editorPaths, expectedPrefix);\n"
        "            failed |= ValidateTarget(\"StandaloneWindows64\", dllName, win64Paths, expectedPrefix);\n"
        "        }\n"
        "\n"
        "        if (failed)\n"
        "        {\n"
        "            Debug.LogError(\"UNITY_SHARED_PLUGIN_OWNERSHIP_RESULT: FAIL\");\n"
        "            EditorApplication.Exit(1);\n"
        "            return;\n"
        "        }\n"
        "        Debug.Log(\"UNITY_SHARED_PLUGIN_OWNERSHIP_RESULT: PASS\");\n"
        "    }\n"
        "\n"
        "    private static bool ValidateTarget(string target, string dllName, List<string> paths, string expectedPrefix)\n"
        "    {\n"
        "        var joined = string.Join(\", \", paths);\n"
        "        Debug.Log($\"UNITY_PLUGIN_OWNER[{target}] {dllName} count={paths.Count} paths={joined}\");\n"
        "        if (paths.Count > 1)\n"
        "        {\n"
        "            Debug.LogError($\"DUPLICATE_ACTIVE_SHARED_PLUGIN[{target}]: {dllName} -> {joined}\");\n"
        "            return true;\n"
        "        }\n"
        "        if (paths.Count == 0)\n"
        "        {\n"
        "            Debug.LogError($\"MISSING_ACTIVE_SHARED_PLUGIN[{target}]: {dllName}\");\n"
        "            return true;\n"
        "        }\n"
        "        if (!string.IsNullOrEmpty(expectedPrefix) && !paths[0].StartsWith(expectedPrefix, StringComparison.Ordinal))\n"
        "        {\n"
        "            Debug.LogError($\"UNEXPECTED_ACTIVE_SHARED_PLUGIN_OWNER[{target}]: {dllName} -> {paths[0]} (expected {expectedPrefix})\");\n"
        "            return true;\n"
        "        }\n"
        "        return false;\n"
        "    }\n"
        "\n"
        "    public static void Build()\n"
        "    {\n"
        "        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);\n"
        "        if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.IL2CPP)\n"
        "            throw new InvalidOperationException(\"Standalone scripting backend must be IL2CPP\");\n"
        "        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);\n"
        f"{setup_block}\n"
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
    """Write the host-project EditMode behavior tests for one package combination."""
    if mode == "foxglove-only":
        references = ["Unity.FoxgloveSDK"]
        expected = "Unity.FoxgloveSDK"
    elif mode == "rerun-only":
        references = ["Unity.RerunSDK"]
        expected = "Unity.RerunSDK"
    else:
        references = ["Unity.FoxgloveSDK.Rerun", "Unity.FoxgloveSDK", "Unity.RerunSDK"]
        expected = "Unity.FoxgloveSDK.Rerun"
    tests = project / "Assets" / "Tests"
    tests.mkdir(parents=True, exist_ok=True)
    _write_json(
        tests / "RerunIntegration.Tests.asmdef",
        {
            "name": "RerunIntegration.Tests",
            "references": references,
            "includePlatforms": ["Editor"],
            "autoReferenced": True,
            "defineConstraints": ["UNITY_INCLUDE_TESTS"],
            "optionalUnityReferences": ["TestAssemblies"],
        },
    )
    source = [
        "using System;",
        "using System.IO;",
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
    if mode == "foxglove-only":
        source.extend(
            [
                "",
                "    [Test]",
                "    public void FoxgloveManagerCapturesBuiltInTransportWithoutRerunPackage()",
                "    {",
                "        var gameObject = new GameObject(\"FoxgloveOnlyIntegration\");",
                "        try",
                "        {",
                "            var manager = gameObject.AddComponent<Unity.FoxgloveSDK.Components.FoxgloveManager>();",
                "            var field = typeof(Unity.FoxgloveSDK.Components.FoxgloveManager).GetField(\"_foxgloveOutputEnabled\", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);",
                "            field.SetValue(manager, false);",
                "            manager.StartServer();",
                "            Assert.That(manager.ActiveFoxRunTransportSession, Is.Not.Null);",
                "            var statuses = manager.CaptureFoxRunTransportStatuses();",
                "            Assert.That(statuses.Count, Is.EqualTo(1));",
                "            foreach (var diag in statuses[0].Diagnostics)",
                "                Assert.That(diag.Code, Is.Not.EqualTo(\"FOXTRANSPORT003\"));",
                "            var disable = typeof(Unity.FoxgloveSDK.Components.FoxgloveManager).GetMethod(\"OnDisable\", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);",
                "            disable.Invoke(manager, null);",
                "        }",
                "        finally",
                "        {",
                "            UnityEngine.Object.DestroyImmediate(gameObject);",
                "        }",
                "    }",
            ]
        )
    elif mode == "rerun-only":
        source.extend(
            [
                "",
                "    [Test]",
                "    public void RerunOutputSessionWritesAndReleasesRrdWithoutFoxglovePackage()",
                "    {",
                "        var tempDir = Path.Combine(Path.GetTempPath(), \"u2r-only-\" + Guid.NewGuid().ToString(\"N\"));",
                "        Directory.CreateDirectory(tempDir);",
                "        var path = Path.Combine(tempDir, \"rerun-only.rrd\");",
                "        try",
                "        {",
                "            using (var session = new Unity.RerunSDK.Core.RerunOutputSession(new Unity.RerunSDK.Core.RerunOutputSessionOptions",
                "            {",
                "                ApplicationId = \"rerun-only-validation\",",
                "                RrdPath = path,",
                "                MaximumQueueMessages = 32,",
                "                MaximumQueueBytes = 1024 * 1024,",
                "                ShutdownTimeoutMilliseconds = 5000",
                "            }))",
                "            {",
                "                Assert.That(session.IsRunning, Is.True);",
                "                Assert.That(session.WriteScalar(\"telemetry/standalone\", 42.5d, Unity.RerunSDK.Core.RerunTimelineSnapshot.Create(1_700_000_000_000_000_000L, 1L)), Is.True);",
                "                session.Stop();",
                "                Assert.That(session.Diagnostics.Written, Is.EqualTo(1));",
                "                Assert.That(session.Diagnostics.Faulted, Is.EqualTo(0));",
                "            }",
                "            using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))",
                "            {",
                "                Assert.That(stream.Length, Is.GreaterThan(Unity.RerunSDK.IO.Rrd.RrdConstants.StreamHeaderSize));",
                "            }",
                "        }",
                "        finally",
                "        {",
                "            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);",
                "        }",
                "    }",
            ]
        )
    elif mode == "combined-positive":
        source.extend(
            [
                "",
                "    [Test]",
                "    public void ProviderReportsOneReadyPublishContract()",
                "    {",
                "        var tempDir = Path.Combine(Path.GetTempPath(), \"u2f-rerun-int-\" + Guid.NewGuid().ToString(\"N\"));",
                "        Directory.CreateDirectory(tempDir);",
                "        var gameObject = new GameObject(\"RerunIntegration\");",
                "        try",
                "        {",
                "            var provider = gameObject.AddComponent<Unity.FoxgloveSDK.Rerun.RerunTransportProvider>();",
                "            provider.ConfigureFileOnly(\"integration-smoke\", Path.Combine(tempDir, \"smoke.rrd\"), 32, 1, 5000);",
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
                "            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);",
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
                "            provider.ConfigureFileOnly(string.Empty, Path.Combine(Path.GetTempPath(), \"invalid.rrd\"));",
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
    """Return the UPM manifest.json path for a temporary Unity validation project."""
    return project / "Packages" / "manifest.json"


def _create_project(
    unity: Path,
    project: Path,
    rerun_sdk: Path,
    mode: str,
    include_sdk: bool,
    include_rerun: bool,
    include_adapter: bool,
    defines: tuple[str, ...],
) -> None:
    """Create a fresh isolated Unity project configured for one validation mode."""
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
    _write_il2cpp_builder(project, mode)
    _write_integration_tests(project, mode)

    packages = dict(_STANDARD_UNITY_MODULES)
    if include_sdk:
        packages["dev.unity2foxglove.sdk"] = "file:" + (REPO_ROOT / "Packages" / "dev.unity2foxglove.sdk").resolve().as_posix()
    if include_rerun:
        packages["dev.unity2rerun.sdk"] = "file:" + (rerun_sdk / "Packages" / "dev.unity2rerun.sdk").resolve().as_posix()
    adapter_package = None
    if include_adapter:
        adapter_package = project / "PackageSources" / "dev.unity2foxglove.rerun"
        shutil.copytree(REPO_ROOT / "Packages" / "dev.unity2foxglove.rerun", adapter_package)
        packages["dev.unity2foxglove.rerun"] = "file:" + adapter_package.resolve().as_posix()
        if mode == "combined-positive":
            probe_root = _write_capture_probes(project, adapter_package)
            _generate_foxrun_sources(unity, project, probe_root)
    manifest: dict[str, object] = {"dependencies": packages}
    if mode == "rerun-only":
        manifest["testables"] = ["dev.unity2rerun.sdk"]
    elif mode == "combined-positive":
        manifest["testables"] = ["dev.unity2foxglove.rerun"]
    _write_json(_manifest_path(project), manifest)


def _run(command: list[str], log: Path, environment: dict[str, str], timeout: int) -> tuple[int, str]:
    """Execute one Unity subprocess and return its exit code and combined log text."""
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
    """Build a batchmode Unity Editor invocation targeting StandaloneWindows64."""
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


def _has_duplicate_plugin_ownership_failure(log: str) -> bool:
    """Return True when Unity PluginImporter verification flagged every locked shared DLL as duplicate."""
    if "UNITY_SHARED_PLUGIN_OWNERSHIP_RESULT: FAIL" not in log:
        return False
    for target in ("Editor", "StandaloneWindows64"):
        for assembly_name in _LOCKED_SHARED_ASSEMBLIES:
            prefix = f"DUPLICATE_ACTIVE_SHARED_PLUGIN[{target}]: {assembly_name}.dll -> "
            matching = [line for line in log.splitlines() if prefix in line]
            if not matching:
                return False
            if not any(
                "Packages/dev.unity2foxglove.sdk/" in line and "Packages/dev.unity2rerun.sdk/" in line
                for line in matching
            ):
                return False
    return True


def _assert_negative(log: str, exit_code: int) -> str:
    """Assert that combined mode without the Route A define fails closed on shared duplicate assemblies."""
    markers = (
        "CS1704",
        "same simple name",
        "already been imported",
        "Multiple precompiled assemblies",
        "duplicate assembly",
    )
    lowered = log.lower()
    has_duplicate_marker = any(marker.lower() in lowered for marker in markers)
    has_shared_assembly = any(name.lower() in lowered for name in _LOCKED_SHARED_ASSEMBLIES)
    if exit_code != 0 and has_duplicate_marker and has_shared_assembly:
        return "unity_compile_collision"
    if exit_code != 0 and _has_duplicate_plugin_ownership_failure(log):
        return "unity_plugin_importer_duplicate_active"
    raise RuntimeError(
        "Combined mode without the external-dependency define did not fail closed on locked shared duplicate assemblies"
    )


def _assert_positive_ownership(log: str, expected_prefix: str) -> None:
    """Assert Unity PluginImporter reports exactly one active owner matching expected_prefix for all shared DLLs."""
    if "UNITY_SHARED_PLUGIN_OWNERSHIP_RESULT: PASS" not in log:
        raise RuntimeError("Unity PluginImporter shared-ownership check did not report PASS")
    for target in ("Editor", "StandaloneWindows64"):
        for assembly_name in _LOCKED_SHARED_ASSEMBLIES:
            marker = f"UNITY_PLUGIN_OWNER[{target}] {assembly_name}.dll count=1 paths={expected_prefix}"
            if marker not in log:
                raise RuntimeError(f"Missing expected Unity PluginImporter ownership line: {marker}")


def _parse_nunit_results(results_path: Path, required_markers: tuple[str, ...] = ()) -> dict[str, object]:
    """Parse Unity EditMode NUnit XML results and fail closed on zero or non-passing cases."""
    tree = ET.parse(results_path)
    root = tree.getroot()
    total = int(root.attrib.get("total", "0"))
    passed = int(root.attrib.get("passed", "0"))
    failed = int(root.attrib.get("failed", "0"))
    inconclusive = int(root.attrib.get("inconclusive", "0"))
    skipped = int(root.attrib.get("skipped", "0"))
    cases = [elem.attrib.get("fullname", elem.attrib.get("name", "")) for elem in root.iter("test-case")]
    if total <= 0 or failed != 0 or inconclusive != 0 or skipped != 0 or passed != total:
        raise RuntimeError(
            f"Unexpected EditMode test summary in {results_path}: "
            f"total={total}, passed={passed}, failed={failed}, inconclusive={inconclusive}, skipped={skipped}"
        )
    for marker in required_markers:
        if not any(marker in name for name in cases):
            raise RuntimeError(f"Expected test marker {marker!r} did not run in {results_path}: {cases}")
    return {
        "total": total,
        "passed": passed,
        "failed": failed,
        "inconclusive": inconclusive,
        "skipped": skipped,
        "cases": cases,
    }


def _verify_player_rrd(path: Path) -> dict[str, object]:
    """Verify the Player recording format and the expected scalar timelines."""
    cli = os.environ.get("RERUN_CLI") or shutil.which("rerun") or shutil.which("rerun.exe")
    if not cli:
        raise RuntimeError("Rerun CLI is required to verify the IL2CPP Player recording")
    verify = subprocess.run(
        [cli, "rrd", "verify", str(path)],
        cwd=REPO_ROOT,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=120,
        check=False,
    )
    if verify.returncode != 0:
        raise RuntimeError(
            "Rerun CLI rejected the IL2CPP Player recording: "
            + (verify.stdout + verify.stderr).strip())
    printed = subprocess.run(
        [cli, "rrd", "print", "-vvv", "--entity", "/telemetry/player/value", str(path)],
        cwd=REPO_ROOT,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=120,
        check=False,
    )
    if printed.returncode != 0:
        raise RuntimeError(
            "Rerun CLI could not decode the IL2CPP Player recording: "
            + (printed.stdout + printed.stderr).strip())
    text = (printed.stdout or "") + (printed.stderr or "")
    expected_ns = 1_700_000_000_000_000_123
    seconds, nanos = divmod(expected_ns, 1_000_000_000)
    expected_time = (
        _datetime.datetime.fromtimestamp(seconds, _datetime.timezone.utc)
        .strftime("%Y-%m-%dT%H:%M:%S.")
        + f"{nanos:09d}"
    )
    required = (
        "entity_path: /telemetry/player/value",
        expected_time,
        "[1.0]",
    )
    missing = [marker for marker in required if marker not in text]
    if not re.search(r"row_[^\r\n]*\s0\s+[^\r\n]*\[1(?:\.0)?\]", text):
        missing.append("log_tick=0")
    if missing:
        raise RuntimeError(
            "IL2CPP Player RRD did not contain the expected scalar/timeline data: "
            + ", ".join(missing))
    return {
        "format": "PASS",
        "entity_path": "/telemetry/player/value",
        "source_time_ns": expected_ns,
        "log_tick": 0,
        "scalar": 1.0,
        "cli": cli,
    }


def _run_mode(unity: Path, project: Path, mode: str, run_il2cpp: bool, timeout: int, output: Path) -> dict:
    """Execute Unity compile, PluginImporter ownership, EditMode tests, and optional IL2CPP build for one mode."""
    log = output / "compile.log"
    environment = os.environ.copy()
    if mode == "rerun-only":
        expected_prefix = "Packages/dev.unity2rerun.sdk/"
    elif mode in ("foxglove-only", "combined-positive"):
        expected_prefix = "Packages/dev.unity2foxglove.sdk/"
    else:
        expected_prefix = ""
    if expected_prefix:
        environment["RERUN_EXPECTED_OWNER_PREFIX"] = expected_prefix
    else:
        environment.pop("RERUN_EXPECTED_OWNER_PREFIX", None)

    compile_code, compile_log = _run(
        _unity_command(unity, project, log, "-executeMethod", "RerunIl2CppValidation.VerifySharedPluginOwnership"),
        log,
        environment,
        timeout,
    )
    if mode == "combined-negative":
        mechanism = _assert_negative(compile_log, compile_code)
        return {"compile": "PASS_NEGATIVE_CONTROL", "mechanism": mechanism, "log": str(log)}
    if compile_code != 0 or "will not be loaded due to errors:" in compile_log:
        raise RuntimeError(f"{mode} Unity compile or PluginImporter verification failed, see {log}")
    _assert_positive_ownership(compile_log, expected_prefix)

    if mode == "combined-positive":
        environment["RERUN_VALIDATION_OUTPUT"] = str(Path(tempfile.mkdtemp(prefix="samples-", dir=output)))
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
    required_markers: tuple[str, ...] = ()
    if mode == "foxglove-only":
        required_markers = ("FoxgloveManagerCapturesBuiltInTransportWithoutRerunPackage",)
    elif mode == "rerun-only":
        required_markers = (
            "RerunOutputSessionWritesAndReleasesRrdWithoutFoxglovePackage",
            "RerunInspectorDiagnosticsTests",
        )
    elif mode == "combined-positive":
        required_markers = (
            "ManagerRerunOnlyScalarPublishWritesVerifiableRrdAndReleasesHandle",
            "GeneratedEndpointsShareOneCapture",
        )
    test_summary = _parse_nunit_results(tests, required_markers=required_markers)

    result: dict[str, object] = {
        "compile": "PASS",
        "plugin_ownership": "PASS",
        "tests": "PASS",
        "test_summary": test_summary,
        "log": str(log),
        "test_results": str(tests),
    }
    if mode == "combined-positive":
        evidence = Path(environment["RERUN_VALIDATION_OUTPUT"])
        samples = list(evidence.glob("manager-scalars.*.rrd"))
        pairs = [p for p in evidence.glob("capture-*") if list(p.glob("*.rrd")) and list(p.glob("*.mcap"))]
        if len(samples) != 1 or len(pairs) != 2:
            raise RuntimeError(f"Missing scalar or paired capture evidence in {evidence}")
        result["scalar_rrd"] = str(samples[0])
        result["paired_captures"] = [str(p) for p in pairs]
    if run_il2cpp:
        il2cpp_log = output / "il2cpp.log"
        il2cpp_output = output / "Player" / "RerunValidation.exe"
        environment["RERUN_IL2CPP_OUTPUT"] = str(il2cpp_output)
        if mode == "combined-positive":
            capture_dir = Path(tempfile.mkdtemp(prefix="capture-", dir=output))
            environment["RERUN_CAPTURE_PATH"] = str(capture_dir / "player.rrd")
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
        if mode == "combined-positive":
            player_log = output / "player.log"
            player_code, log_text = _run(
                [str(il2cpp_output), "-batchmode", "-nographics", "-logFile", str(player_log)],
                player_log, environment, min(timeout, 120),
            )
            files = list(capture_dir.glob("*.rrd"))
            if (player_code != 0 or "RERUN_PLAYER_CAPTURE_OK" not in log_text
                    or len(files) != 1 or files[0].stat().st_size == 0):
                raise RuntimeError(f"Generated Player capture failed, see {player_log}")
            player_rrd_validation = _verify_player_rrd(files[0])
            result["player_capture"] = "PASS"
            result["player_rrd"] = str(files[0])
            result["player_rrd_validation"] = player_rrd_validation
    return result


def _validate_three_package_dependency_gates(rerun_sdk: Path, strict_commit: bool) -> str:
    """Verify Route A dependency identity, commit pin, and 3-package owner activation before Unity."""
    actual_commit = dep_gate.validate_rerun_checkout_commit(rerun_sdk, strict=strict_commit)
    roots = {
        "foxglove": REPO_ROOT / "Packages" / "dev.unity2foxglove.sdk",
        "rerun": rerun_sdk / "Packages" / "dev.unity2rerun.sdk",
        "rerun_adapter": REPO_ROOT / "Packages" / "dev.unity2foxglove.rerun",
    }
    dep_gate.validate_dependency_consistency({"foxglove": roots["foxglove"], "rerun": roots["rerun"]})
    dep_gate.validate_required_assembly_owners(roots, expected_owner="foxglove", defines=(MACRO,))
    try:
        dep_gate.validate_required_assembly_owners(roots, expected_owner="foxglove", defines=())
    except AssertionError as exc:
        missing = [name for name in _LOCKED_SHARED_ASSEMBLIES if name not in str(exc)]
        if missing:
            raise RuntimeError(
                f"Negative Route A metadata gate did not report all locked shared assemblies: {missing}"
            ) from exc
    else:
        raise RuntimeError("Negative Route A metadata gate unexpectedly passed without external-dependency define")
    return actual_commit


def run(
    unity: Path,
    rerun_sdk: Path,
    output: Path,
    timeout: int,
    il2cpp: str,
    allow_unlocked_rerun_checkout: bool = False,
    selected_modes: tuple[str, ...] | None = None,
) -> int:
    """Run the selected Unity package combinations and emit a machine-readable summary."""
    unity = unity.resolve()
    rerun_sdk = rerun_sdk.resolve()
    output = output.resolve()
    if not unity.is_file():
        raise RuntimeError(f"Unity executable not found: {unity}")
    if not (rerun_sdk / "Packages" / "dev.unity2rerun.sdk" / "package.json").is_file():
        raise RuntimeError(f"Rerun SDK package not found: {rerun_sdk}")
    actual_commit = _validate_three_package_dependency_gates(
        rerun_sdk,
        strict_commit=not allow_unlocked_rerun_checkout,
    )
    output.mkdir(parents=True, exist_ok=True)
    all_modes = (
        ("foxglove-only", True, False, False, ()),
        ("rerun-only", False, True, False, ()),
        ("combined-negative", True, True, True, ()),
        ("combined-positive", True, True, True, (MACRO,)),
    )
    modes = all_modes
    if selected_modes:
        valid = {item[0] for item in all_modes}
        unknown = [mode for mode in selected_modes if mode not in valid]
        if unknown:
            raise ValueError(f"Unknown validation mode(s): {', '.join(unknown)}")
        modes = tuple(item for item in all_modes if item[0] in selected_modes)
    results = {}
    short_codes = {
        "foxglove-only": "fo",
        "rerun-only": "ro",
        "combined-negative": "cn",
        "combined-positive": "cp",
    }
    workspace_root = Path(tempfile.mkdtemp(prefix="u2f-rr-"))
    try:
        for mode, include_sdk, include_rerun, include_adapter, defines in modes:
            project = workspace_root / short_codes[mode]
            _create_project(unity, project, rerun_sdk, mode, include_sdk, include_rerun, include_adapter, defines)
            results[mode] = _run_mode(unity, project, mode, il2cpp in ("all", mode), timeout, output / mode)
            shutil.rmtree(project, ignore_errors=True)
    finally:
        shutil.rmtree(workspace_root, ignore_errors=True)
    _write_json(
        output / "summary.json",
        {
            "locked_rerun_sdk": RERUN_COMMIT,
            "actual_rerun_sdk": actual_commit,
            "modes": results,
        },
    )
    print(json.dumps(results, indent=2))
    return 0


def main(argv: list[str] | None = None) -> int:
    """CLI entry point for the Unity Rerun adapter integration matrix."""
    parser = argparse.ArgumentParser()
    parser.add_argument("--unity", type=Path, default=DEFAULT_UNITY)
    parser.add_argument("--rerun-sdk-path", type=Path, required=True)
    parser.add_argument("--output", type=Path, default=REPO_ROOT / "build" / "226b" / "rerun-integration")
    parser.add_argument("--timeout-seconds", type=int, default=3600)
    parser.add_argument("--il2cpp", choices=("none", "combined-positive", "all"), default="all")
    parser.add_argument("--skip-il2cpp", dest="il2cpp", action="store_const", const="none")
    parser.add_argument("--allow-unlocked-rerun-checkout", action="store_true")
    parser.add_argument("--modes", default="")
    args = parser.parse_args(argv)
    selected_modes = tuple(item.strip() for item in args.modes.split(",") if item.strip()) or None
    try:
        return run(
            args.unity,
            args.rerun_sdk_path,
            args.output,
            args.timeout_seconds,
            args.il2cpp,
            allow_unlocked_rerun_checkout=args.allow_unlocked_rerun_checkout,
            selected_modes=selected_modes,
        )
    except (AssertionError, OSError, RuntimeError, subprocess.TimeoutExpired, ValueError) as exc:
        print(f"RERUN_INTEGRATION_FAIL: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
