// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/ManualAcceptance
// Purpose: Extracted from BatchModeTerunProfileProbe.cs (TerunProfileManualPreflight).

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity2Foxglove.ManualAcceptance;
using Process = System.Diagnostics.Process;

namespace Unity2Foxglove
{
/// <summary>
/// Applies only the helper-owned manual run's visible Manager selection while
/// the user remains the sole owner of interactive Editor and Play Mode.
/// </summary>
[InitializeOnLoad]
internal static class TerunProfileManualPreflight
{
    private const string ManualCaseSessionKey =
        "Unity2Foxglove.TerunProfileManualPreflight.Case";
    private const string ManualTokenSessionKey =
        "Unity2Foxglove.TerunProfileManualPreflight.Token";
    private static bool _registered;
    private static string _manualCase = string.Empty;
    private static string _manualToken = string.Empty;

    static TerunProfileManualPreflight()
    {
        EnsureRegistered();
    }

    internal static void EnsureRegistered()
    {
        if (_registered)
            return;
        _registered = true;
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
    }

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (Application.isBatchMode)
            return;
        if (state == PlayModeStateChange.EnteredPlayMode)
        {
            RestoreManualIdentity();
            if (!string.IsNullOrEmpty(_manualCase)
                && !string.IsNullOrEmpty(_manualToken))
            {
                Debug.Log(
                    "PHASE184G_MANUAL_PLAY_ENTERED case=" + _manualCase
                    + " token=" + _manualToken);
            }
            return;
        }
        if (state == PlayModeStateChange.EnteredEditMode)
        {
            RestoreManualIdentity();
            if (!string.IsNullOrEmpty(_manualCase)
                && !string.IsNullOrEmpty(_manualToken))
            {
                Debug.Log(
                    "PHASE184G_MANUAL_PLAY_EXITED case=" + _manualCase
                    + " token=" + _manualToken);
            }
            _manualCase = string.Empty;
            _manualToken = string.Empty;
            SessionState.EraseString(ManualCaseSessionKey);
            SessionState.EraseString(ManualTokenSessionKey);
            return;
        }
        if (state != PlayModeStateChange.ExitingEditMode)
            return;
        try
        {
            var repository = Directory.GetParent(
                Directory.GetParent(Application.dataPath)?.FullName
                ?? string.Empty)?.FullName;
            if (string.IsNullOrWhiteSpace(repository))
                return;
            var pointerPath = Path.Combine(
                repository,
                "build",
                "phase184",
                "acceptance",
                "manual-active.json");
            if (!File.Exists(pointerPath))
                return;
            var pointer = JObject.Parse(File.ReadAllText(pointerPath));
            var configPath = (string)pointer["runConfig"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
                throw new InvalidOperationException("manual-active.json has no live run config.");
            var config = JObject.Parse(File.ReadAllText(configPath));
            _manualCase = (string)config["case"] ?? string.Empty;
            _manualToken = (string)config["token"] ?? string.Empty;
            SessionState.SetString(ManualCaseSessionKey, _manualCase);
            SessionState.SetString(ManualTokenSessionKey, _manualToken);
            TerunProfileAcceptanceBuilder.ConfigureOpenSceneForRun(config);
            Debug.Log(
                "PHASE184G_MANUAL_PROFILE_PREPARED case="
                + _manualCase
                + " token=" + _manualToken);
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "PHASE184G_MANUAL_PROFILE_PREPARE_FAIL type="
                + exception.GetType().Name);
            EditorApplication.delayCall += EditorApplication.ExitPlaymode;
        }
    }

    private static void RestoreManualIdentity()
    {
        if (string.IsNullOrEmpty(_manualCase))
            _manualCase = SessionState.GetString(ManualCaseSessionKey, string.Empty);
        if (string.IsNullOrEmpty(_manualToken))
            _manualToken = SessionState.GetString(ManualTokenSessionKey, string.Empty);
    }
}
}
#endif
