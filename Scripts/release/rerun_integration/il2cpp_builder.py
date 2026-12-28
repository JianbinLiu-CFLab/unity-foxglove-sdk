# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Write the Editor build entry point and Player capture for Windows Standalone IL2CPP."""

from __future__ import annotations

import json
from pathlib import Path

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
        host.AddComponent<AsmdefPlayer>();
        var arm = new GameObject("Arm");
        arm.transform.position = new Vector3(1, 2, 3);
        arm.AddComponent<Unity.RerunSDK.Unity.RerunTransformPublisher>();
        new GameObject("Camera", typeof(Camera), typeof(Unity.RerunSDK.Unity.Publishers.RerunCameraImagePublisher))
            .tag = "MainCamera";
"""

_CAPTURE_PLAYER = """using System.Collections;
using Terun;
using Unity.RerunSDK.Unity;
using UnityEngine;

[Terun("world/terun")]
public sealed partial class CapturePlayer : MonoBehaviour
{
    [Terun("logs/player")]
    private string _status = "generated in the player";

    [Terun("/metrics/player", Hz = 5f)]
    private int Answer => 42;

    [Terun("world/terun_member")]
    private GameObject _arm;

    private IEnumerator Start()
    {
        transform.position = new Vector3(4, 5, 6);
        _arm = GameObject.Find("Arm");
        yield return null;
        var manager = GetComponent<RerunManager>();
        if (!manager.IsRecording)
        {
            Application.Quit(1);
            yield break;
        }
        manager.SetTimeTimestampNs("source_time", 1700000000000000123L);
        manager.LogScalar("/telemetry/player/value", 1.0);
        yield return new WaitForSecondsRealtime(1);
        manager.StopRecording();
        Debug.Log("RERUN_PLAYER_CAPTURE_OK");

        var arm = _arm.transform;
        var recorded = arm.position;
        arm.position = Vector3.zero;
        manager.ReplayFilePath = manager.ResolvedOutputPath;
        manager.StartReplay();
        var limit = Time.realtimeSinceStartup + 20;
        while (arm.position != recorded && manager.IsReplaying && Time.realtimeSinceStartup < limit)
            yield return null;
        var wasReplayed = arm.position == recorded;
        manager.StopReplay();
        if (wasReplayed && arm.position == Vector3.zero)
            Debug.Log("RERUN_PLAYER_REPLAY_OK");
        Application.Quit(0);
    }
}
"""

_ASMDEF_PLAYER = """using Terun;
using UnityEngine;

public sealed partial class AsmdefPlayer : MonoBehaviour
{
    [Terun("/metrics/asmdef", Hz = 5f)]
    private int Answer => 7;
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
    """Write the IL2CPP build entry point and, for Rerun, the Player that records its publishers and replays the file.

    One script with [Terun] belongs to an assembly definition, the others to Assembly-CSharp.
    """
    scripts = {"Editor/RerunIl2CppValidation.cs": _BUILDER.replace("@SCENE@", _FOXGLOVE_SCENE)}
    if mode == "rerun-only":
        scripts = {
            "Editor/RerunIl2CppValidation.cs": _BUILDER.replace("@SCENE@", _RERUN_SCENE),
            "CapturePlayer.cs": _CAPTURE_PLAYER,
            "AsmdefPlayer/AsmdefPlayer.cs": _ASMDEF_PLAYER,
            "AsmdefPlayer/RerunAsmdefPlayer.asmdef": json.dumps(
                {"name": "RerunAsmdefPlayer", "references": ["Unity.RerunSDK"]}),
        }
    for name, source in scripts.items():
        path = project / "Assets" / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(source, encoding="utf-8")
