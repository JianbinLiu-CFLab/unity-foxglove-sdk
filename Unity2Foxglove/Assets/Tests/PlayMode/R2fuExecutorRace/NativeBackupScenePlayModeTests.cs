// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    public sealed class NativeBackupScenePlayModeTests
    {
        [UnityTest]
        [Category("FoxRunNativeScene")]
        public IEnumerator AdditiveUserSceneWithBackupMarkerRemainsSafe()
        {
            var gate = Type.GetType("Unity2Foxglove.Ros2ForUnity.Native.Ros2ForUnityNativeBridgeLifecycleGate, Unity2Foxglove.Ros2ForUnity.Native", true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var bootstrap = gate.GetProperty("CanBootstrapBridge", flags);
            var unsafeScene = gate.GetMethod("IsBridgeSceneUnsafe", flags);
            var initial = (bool)bootstrap.GetValue(null);
            var scene = SceneManager.CreateScene("Lab__Backupscenes_Telemetry");
            try
            {
                Assert.That((bool)bootstrap.GetValue(null), Is.EqualTo(initial));
                Assert.That((bool)unsafeScene.Invoke(null, new object[] { scene }), Is.False);
                var backup = SceneManager.CreateScene("0.backup");
                try
                {
                    Assert.That((bool)bootstrap.GetValue(null), Is.False);
                    Assert.That((bool)unsafeScene.Invoke(null, new object[] { backup }), Is.True);
                }
                finally
                {
                    SceneManager.UnloadSceneAsync(backup);
                }
            }
            finally
            {
                SceneManager.UnloadSceneAsync(scene);
            }
            yield return null;
        }
    }
}
