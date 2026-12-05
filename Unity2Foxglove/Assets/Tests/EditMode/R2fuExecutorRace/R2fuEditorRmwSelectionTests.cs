// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Unity2Foxglove.Tests.EditMode.Ros2ForUnity
{
    [Category("R2fuExecutorRace")]
    [Category("R2fuEditorRmw")]
    public sealed class R2fuEditorRmwSelectionTests
    {
        private static readonly Type Selection = Type.GetType(
            "Unity2Foxglove.Ros2ForUnity.Editor.Ros2ForUnityRuntimeSelection, Unity2Foxglove.Ros2ForUnity.Editor", true);
        private const string Variable = "RMW_IMPLEMENTATION";
        private const string LaunchKey = "Unity2Foxglove.R2FU.LaunchRmw";
        private const string CapturedKey = LaunchKey + ".Captured";
        private string previousLaunch;
        private bool previouslyCaptured;
        private string external;
        private string panel;
        private string project;

        [SetUp]
        public void ArrangeEditorRmwSelection()
        {
            project = Path.GetDirectoryName(Application.dataPath);
            var status = Selection.GetMethod("GetStatus", new[] { typeof(string) }).Invoke(null, new object[] { project });
            var runtime = status.GetType().GetProperty("SelectedRuntime").GetValue(status);
            Assert.That(runtime, Is.Not.Null);
            var mode = Selection.GetMethod("GetCommunicationModeForRuntime").Invoke(null, new[] { runtime });
            panel = (string)Selection.GetMethod("GetRmwImplementationForCommunicationMode").Invoke(null, new[] { runtime, mode });
            Assert.That(panel, Is.Not.Empty);
            previousLaunch = SessionState.GetString(LaunchKey, string.Empty);
            previouslyCaptured = SessionState.GetBool(CapturedKey, false);
            external = "rmw_external_" + Guid.NewGuid().ToString("N");
            Selection.Assembly.GetType("Unity2Foxglove.Ros2ForUnity.Editor.Ros2ForUnityEditorEnvironmentLease", true)
                .GetMethod("Set", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { Variable, external });
            SessionState.EraseBool(CapturedKey);
        }

        [TearDown]
        public void RestoreEditorRmwSelection()
        {
            if (external == null)
                return;
            try
            {
                Selection.GetMethod("RestoreProcessEnvironment", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            }
            finally
            {
                SessionState.SetString(LaunchKey, previousLaunch);
                SessionState.SetBool(CapturedKey, previouslyCaptured);
                SessionState.EraseBool(LaunchKey + ".Warning." + panel + "/" + external);
            }
        }

        [Test]
        public void PanelSelectionWinsOverInheritedMiddleware()
        {
            Selection.GetMethod("ApplyCommunicationModeEnvironment").Invoke(null, new object[] { project });
            Assert.That(Environment.GetEnvironmentVariable(Variable), Is.EqualTo(panel));
        }

        [Test]
        public void InheritedMiddlewareConflictIsReportedOncePerSession()
        {
            var warnings = 0;
            Application.LogCallback capture = (message, stack, level) =>
            {
                if (level == LogType.Warning && message.Contains("RMW_IMPLEMENTATION='" + external + "'")
                    && message.Contains("panel selected '" + panel + "'") && message.Contains("using '" + panel + "'"))
                    warnings++;
            };
            Application.logMessageReceived += capture;
            try
            {
                var apply = Selection.GetMethod("ApplyCommunicationModeEnvironment");
                apply.Invoke(null, new object[] { project });
                Selection.GetMethod("RestoreProcessEnvironment", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
                apply.Invoke(null, new object[] { project });
                Assert.That(warnings, Is.EqualTo(1));
            }
            finally
            {
                Application.logMessageReceived -= capture;
            }
        }
    }
}
