# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Write the Editor build entry point and Player capture for Windows Standalone IL2CPP."""

from __future__ import annotations

from pathlib import Path

from .common import LOCKED_SHARED_ASSEMBLIES, write_json


def write_capture_player(project: Path, references: list[str]) -> None:
    """Write the IL2CPP Player behaviour that publishes one generated FoxRun value to Rerun."""
    runtime = project / "Assets" / "Capture"
    write_json(runtime / "CapturePlayer.asmdef", {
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


def write_il2cpp_builder(project: Path, mode: str) -> None:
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
        write_capture_player(project, references)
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
    write_json(
        editor_dir / "RerunIl2CppValidation.asmdef",
        {
            "name": "RerunIl2CppValidation",
            "references": references,
            "includePlatforms": ["Editor"],
            "autoReferenced": False,
        },
    )
    setup_block = "\n".join(scene_setup_lines)
    shared_dll_literals = ", ".join(f'"{name}.dll"' for name in LOCKED_SHARED_ASSEMBLIES)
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
