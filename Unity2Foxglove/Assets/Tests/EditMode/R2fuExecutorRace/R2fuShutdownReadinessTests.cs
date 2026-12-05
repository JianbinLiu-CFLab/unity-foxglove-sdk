// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Reflection;
using NUnit.Framework;
using ROS2;

namespace Unity2Foxglove.Tests.EditMode.Ros2ForUnity
{
    [Category("R2fuExecutorRace")]
    public sealed class R2fuShutdownReadinessTests
    {
        private static readonly Type Guard = Type.GetType(
            "Unity2Foxglove.Ros2ForUnity.Editor.Ros2ForUnityRuntimePlayModeGuard, Unity2Foxglove.Ros2ForUnity.Editor", true);

        [Test]
        public void EnvironmentRestorationWaitsForTheLastContextOwner()
        {
            var ready = (Func<bool>)Guard.GetMethod("IsNativeRuntimeShutdownReady",
                BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(Func<bool>));
            Assert.That(ready(), Is.True);
            using (var owner = new ROS2UnityCore())
            {
                Assert.That(owner.Ok(), Is.True);
                using (var second = new ROS2UnityCore())
                    Assert.That(ready(), Is.False);
                Assert.That(ready(), Is.False);
            }
            Assert.That(ready(), Is.True);
        }

        [Test]
        public void LoadedRuntimeMustExposeABooleanReadinessProbe()
        {
            var query = (Func<Type, bool>)Guard.GetMethod("ReadShutdownReadiness",
                BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(Func<Type, bool>));
            Assert.That(query(null), Is.True);
            Assert.That(query(typeof(object)), Is.False);
            Assert.That(query(typeof(WrongReadinessSignature)), Is.False);
        }

        private static class WrongReadinessSignature
        {
            public static string IsShutdownCompleteForEditor() => "yes";
        }
    }
}
