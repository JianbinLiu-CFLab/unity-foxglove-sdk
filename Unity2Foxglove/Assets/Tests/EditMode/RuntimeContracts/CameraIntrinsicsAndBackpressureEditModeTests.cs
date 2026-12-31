// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/EditMode/Plan229Contracts
// Purpose: Unity EditMode behavioral tests for camera intrinsic fallback math and backpressure gate unsupported-stats handling.

using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.Camera;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.EditMode.Plan229Contracts
{
    public sealed class CameraIntrinsicsAndBackpressureEditModeTests
    {
        private const BindingFlags NonPublicInstanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly List<GameObject> _createdHostObjects = new List<GameObject>();

        [TearDown]
        public void CleanupCameraIntrinsicHostObjects()
        {
            for (var i = _createdHostObjects.Count - 1; i >= 0; i--)
            {
                if (_createdHostObjects[i] != null)
                    Object.DestroyImmediate(_createdHostObjects[i]);
            }

            _createdHostObjects.Clear();
        }

        [Test]
        public void CameraInfoFallbackDerivesHorizontalFocalLengthFromVerticalFovAndAspect()
        {
            var host = CreateCameraIntrinsicHostObject("CameraInfoFallbackHost");
            var publisher = host.AddComponent<FoxgloveCameraInfoPublisher>();
            SetCameraIntrinsicField(publisher, "_autoFromCamera", false);
            SetCameraIntrinsicField(publisher, "_widthOverride", 1920u);
            SetCameraIntrinsicField(publisher, "_heightOverride", 1080u);

            var wideFrame = (SensorCameraInfoFrame)InvokeCameraIntrinsicMethod(
                publisher,
                "BuildSensorCameraInfoFrame",
                123456789UL);

            Assert.That(wideFrame, Is.Not.Null);
            Assert.That(wideFrame.Width, Is.EqualTo(1920u));
            Assert.That(wideFrame.Height, Is.EqualTo(1080u));

            var expectedFy = 1080.0 / (2.0 * Math.Tan(60.0 * Math.PI / 360.0));
            var expectedFx = expectedFy * (1920.0 / 1080.0);
            Assert.That(wideFrame.K[4], Is.EqualTo(expectedFy).Within(1e-6));
            Assert.That(wideFrame.K[0], Is.EqualTo(expectedFx).Within(1e-6));
            Assert.That(wideFrame.K[2], Is.EqualTo(960.0).Within(1e-6));
            Assert.That(wideFrame.K[5], Is.EqualTo(540.0).Within(1e-6));
            Assert.That(wideFrame.P[0], Is.EqualTo(expectedFx).Within(1e-6));
            Assert.That(wideFrame.P[5], Is.EqualTo(expectedFy).Within(1e-6));
            Assert.That(wideFrame.K[0] / wideFrame.K[4], Is.EqualTo(1920.0 / 1080.0).Within(1e-6));

            SetCameraIntrinsicField(publisher, "_widthOverride", 800u);
            SetCameraIntrinsicField(publisher, "_heightOverride", 1200u);

            var tallFrame = (SensorCameraInfoFrame)InvokeCameraIntrinsicMethod(
                publisher,
                "BuildSensorCameraInfoFrame",
                123456790UL);

            var expectedTallFy = 1200.0 / (2.0 * Math.Tan(60.0 * Math.PI / 360.0));
            var expectedTallFx = expectedTallFy * (800.0 / 1200.0);
            Assert.That(tallFrame.K[4], Is.EqualTo(expectedTallFy).Within(1e-6));
            Assert.That(tallFrame.K[0], Is.EqualTo(expectedTallFx).Within(1e-6));
            Assert.That(tallFrame.K[0], Is.LessThan(tallFrame.K[4]));
        }

        [Test]
        public void CameraCalibrationFallbackDerivesHorizontalFocalLengthFromVerticalFovAndAspect()
        {
            var host = CreateCameraIntrinsicHostObject("CameraCalibrationFallbackHost");
            var camera = host.AddComponent<Camera>();
            camera.fieldOfView = 75f;
            var publisher = host.AddComponent<FoxgloveCameraCalibrationPublisher>();
            SetCameraIntrinsicField(publisher, "_autoFromCamera", true);
            SetCameraIntrinsicField(publisher, "_sourceCamera", camera);
            SetCameraIntrinsicField(publisher, "_widthOverride", 1280u);
            SetCameraIntrinsicField(publisher, "_heightOverride", 720u);

            var cameraDriven = (CameraCalibrationMessage)InvokeCameraIntrinsicMethod(
                publisher,
                "BuildCalibration",
                987654321UL);

            Assert.That(cameraDriven, Is.Not.Null);
            Assert.That(cameraDriven.Width, Is.EqualTo(1280u));
            Assert.That(cameraDriven.Height, Is.EqualTo(720u));

            var expectedCameraFy = 720.0 / (2.0 * Math.Tan(75.0 * Math.PI / 360.0));
            var expectedCameraFx = expectedCameraFy * (1280.0 / 720.0);
            Assert.That(cameraDriven.K[4], Is.EqualTo(expectedCameraFy).Within(1e-6));
            Assert.That(cameraDriven.K[0], Is.EqualTo(expectedCameraFx).Within(1e-6));
            Assert.That(cameraDriven.K[2], Is.EqualTo(640.0).Within(1e-6));
            Assert.That(cameraDriven.K[5], Is.EqualTo(360.0).Within(1e-6));
            Assert.That(cameraDriven.P[0], Is.EqualTo(expectedCameraFx).Within(1e-6));
            Assert.That(cameraDriven.P[5], Is.EqualTo(expectedCameraFy).Within(1e-6));
            Assert.That(cameraDriven.K[0] / cameraDriven.K[4], Is.EqualTo(1280.0 / 720.0).Within(1e-6));

            SetCameraIntrinsicField(publisher, "_autoFromCamera", false);
            SetCameraIntrinsicField(publisher, "_widthOverride", 1920u);
            SetCameraIntrinsicField(publisher, "_heightOverride", 1080u);

            var defaultFov = (CameraCalibrationMessage)InvokeCameraIntrinsicMethod(
                publisher,
                "BuildCalibration",
                987654322UL);

            var expectedDefaultFy = 1080.0 / (2.0 * Math.Tan(60.0 * Math.PI / 360.0));
            var expectedDefaultFx = expectedDefaultFy * (1920.0 / 1080.0);
            Assert.That(defaultFov.K[4], Is.EqualTo(expectedDefaultFy).Within(1e-6));
            Assert.That(defaultFov.K[0], Is.EqualTo(expectedDefaultFx).Within(1e-6));
            Assert.That(defaultFov.P[0], Is.EqualTo(expectedDefaultFx).Within(1e-6));
            Assert.That(defaultFov.P[5], Is.EqualTo(expectedDefaultFy).Within(1e-6));
        }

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

        private GameObject CreateCameraIntrinsicHostObject(string name)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            _createdHostObjects.Add(go);
            return go;
        }

        private static void SetCameraIntrinsicField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, NonPublicInstanceFlags);
            Assert.That(field, Is.Not.Null, "Missing field " + fieldName);
            field.SetValue(target, value);
        }

        private static object InvokeCameraIntrinsicMethod(object target, string methodName, params object[] args)
        {
            var method = target.GetType().GetMethod(methodName, NonPublicInstanceFlags);
            Assert.That(method, Is.Not.Null, "Missing method " + methodName);
            return method.Invoke(target, args);
        }
    }
}
