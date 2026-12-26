# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Write the Editor build entry point and Player capture for Windows Standalone IL2CPP."""

from __future__ import annotations

from pathlib import Path

from .common import write_json

_FOXGLOVE_SCENE = """        var host = new GameObject("FoxgloveIl2CppHost");
        host.AddComponent<Unity.FoxgloveSDK.Components.FoxgloveManager>();
"""

_RERUN_SCENE = """        var host = new GameObject("RerunIl2CppHost");
        var manager = new SerializedObject(host.AddComponent<Unity.RerunSDK.Unity.RerunManager>());
        manager.FindProperty("_recordingDirectory").stringValue = Environment.GetEnvironmentVariable("RERUN_CAPTURE_FOLDER");
        manager.FindProperty("_recordingPrefix").stringValue = "player";
        manager.FindProperty("_outputMode").intValue = (int)Unity.RerunSDK.Core.RerunOutputMode.FileOnly;
        manager.ApplyModifiedPropertiesWithoutUndo();
        host.AddComponent<CapturePlayer>();
"""

_CAPTURE_PLAYER = """using System.Collections;
using Unity.RerunSDK.Unity;
using UnityEngine;

public sealed class CapturePlayer : MonoBehaviour
{
    private IEnumerator Start()
    {
        yield return null;
        var manager = GetComponent<RerunManager>();
        if (!manager.IsRecording)
        {
            Application.Quit(1);
            yield break;
        }
        manager.SetTimeTimestampNs("source_time", 1700000000000000123L);
        manager.LogScalar("/telemetry/player/value", 1.0);
        manager.StopRecording();
        Debug.Log("RERUN_PLAYER_CAPTURE_OK");
        Application.Quit(0);
    }
}
"""

_BUILDER = """using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class RerunIl2CppValidation
{
    public static void Build()
    {
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
        if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.IL2CPP)
            throw new InvalidOperationException("Standalone scripting backend must be IL2CPP");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
@SCENE@        var scenePath = "Assets/Validation.unity";
        EditorSceneManager.SaveScene(scene, scenePath);
        var output = Environment.GetEnvironmentVariable("RERUN_IL2CPP_OUTPUT");
        if (string.IsNullOrEmpty(output))
            throw new InvalidOperationException("RERUN_IL2CPP_OUTPUT is required");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { scenePath },
            locationPathName = output,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            EditorApplication.Exit(1);
    }
}
"""


def write_il2cpp_builder(project: Path, mode: str) -> None:
    """Write the IL2CPP build entry point and, for Rerun, the Player that records one scalar."""
    if mode == "foxglove-only":
        references, scene = ["Unity.FoxgloveSDK"], _FOXGLOVE_SCENE
    else:
        references, scene = ["Unity.RerunSDK"], _RERUN_SCENE
        capture = project / "Assets" / "Capture"
        write_json(capture / "CapturePlayer.asmdef", {
            "name": "CapturePlayer", "references": references, "autoReferenced": True})
        (capture / "CapturePlayer.cs").write_text(_CAPTURE_PLAYER, encoding="utf-8")
        references = [*references, "CapturePlayer"]
    editor = project / "Assets" / "Editor"
    write_json(editor / "RerunIl2CppValidation.asmdef", {
        "name": "RerunIl2CppValidation",
        "references": references,
        "includePlatforms": ["Editor"],
        "autoReferenced": False,
    })
    (editor / "RerunIl2CppValidation.cs").write_text(_BUILDER.replace("@SCENE@", scene), encoding="utf-8")
