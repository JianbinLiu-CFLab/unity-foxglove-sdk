// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/EditMode
// Purpose: Simulation time of a FoxgloveManager that is in the scene when Play Mode starts.

using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.EditMode
{
    /// <summary>Awake runs before Unity time is defined only for objects of the first scene.</summary>
    [Category("ManagerTimeSource")]
    public sealed class ManagerSimulationSceneStartTests
    {
        private const string HostName = "ManagerSimulationSceneStart";

        [UnitySetUp]
        public IEnumerator PrepareFoxRunSchemaBeforePlayEntry()
        {
            var generator = Type.GetType("Unity.FoxgloveSDK.Editor.FoxrunCodeGenerator, Unity.FoxgloveSDK.Editor", true);
            var refresh = generator.GetMethod("GenerateManifestFilesOnlyWithResult").Invoke(null, null);
            if ((bool)refresh.GetType().GetProperty("SchemaInfoChanged").GetValue(refresh))
                yield return new RecompileScripts(expectScriptCompilation: false);
        }

        [UnityTearDown]
        public IEnumerator RemoveManager()
        {
            if (Application.isPlaying)
                yield return new ExitPlayMode();
            foreach (var host in Resources.FindObjectsOfTypeAll<GameObject>()
                         .Where(item => item.name == HostName && item.scene.IsValid()))
                UnityEngine.Object.DestroyImmediate(host);
        }

        [UnityTest]
        public IEnumerator SimulationStartsAtSystemTimeAndFollowsGameTime()
        {
            var serialized = new SerializedObject(new GameObject(HostName).AddComponent<FoxgloveManager>());
            serialized.FindProperty("_startOnEnable").boolValue = false;
            serialized.FindProperty("_timeSource").intValue = (int)FoxgloveTimeSource.Simulation;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            yield return new EnterPlayMode(ExpectDomainReload);

            var manager = GameObject.Find(HostName).GetComponent<FoxgloveManager>();
            yield return null;
            Assert.That(manager.FollowsGameTime, Is.True);
            Assert.That(
                (FoxgloveTimeUtil.NowUnixTimeNs() - (double)manager.NowNs) / 1e9,
                Is.EqualTo(0d).Within(60d));

            var startNs = manager.NowNs;
            var startSeconds = Time.timeAsDouble;
            for (var frame = 0; frame < 10; frame++)
            {
                yield return null;
                Assert.That(
                    (double)(manager.NowNs - startNs),
                    Is.EqualTo((Time.timeAsDouble - startSeconds) * 1e9).Within(1000d));
            }
        }

        private static bool ExpectDomainReload => !EditorSettings.enterPlayModeOptionsEnabled
            || (EditorSettings.enterPlayModeOptions & EnterPlayModeOptions.DisableDomainReload) == 0;
    }
}
