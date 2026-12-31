// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/EditMode/RuntimeContracts
// Purpose: Unity EditMode behavioral tests for camera backpressure gate unsupported-stats handling.

using System;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.Tests.EditMode.RuntimeContracts
{
    public sealed class CameraBackpressureEditModeTests
    {
        [Test]
        public void CameraBackpressureGateAllowsCaptureAndWarnsOnceWhenStatsUnsupported()
        {
            var gateType = typeof(FoxgloveCameraPublisher).Assembly.GetType(
                "Unity.FoxgloveSDK.Components.CameraBackpressureGate",
                throwOnError: true);
            var gate = Activator.CreateInstance(gateType, nonPublic: true);
            var allowCapture = gateType.GetMethod(
                "AllowCapture",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(allowCapture, Is.Not.Null);

            var firstArgs = new object[] { true, false, 0L, 1.0, 1.0f, true, null };
            Assert.That((bool)allowCapture.Invoke(gate, firstArgs), Is.True);
            Assert.That(firstArgs[6] as string, Does.Contain("transport does not support drop stats; adaptation is inactive"));

            var secondArgs = new object[] { true, false, 5L, 2.0, 1.0f, true, null };
            Assert.That((bool)allowCapture.Invoke(gate, secondArgs), Is.True);
            Assert.That(secondArgs[6], Is.Null);

            var disabledArgs = new object[] { false, false, 5L, 3.0, 1.0f, true, null };
            Assert.That((bool)allowCapture.Invoke(gate, disabledArgs), Is.True);
            Assert.That(disabledArgs[6], Is.Null);

            var reenabledArgs = new object[] { true, false, 5L, 4.0, 1.0f, true, null };
            Assert.That((bool)allowCapture.Invoke(gate, reenabledArgs), Is.True);
            Assert.That(reenabledArgs[6] as string, Does.Contain("transport does not support drop stats; adaptation is inactive"));
        }
    }
}
