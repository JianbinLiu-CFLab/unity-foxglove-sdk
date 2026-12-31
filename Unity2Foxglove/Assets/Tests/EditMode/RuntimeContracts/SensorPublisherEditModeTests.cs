// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/EditMode/RuntimeContracts
// Purpose: Unity EditMode behavioral contract tests for PointCloud/Camera/IMU publishers.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Sensors.Lidar;
using UnityEngine;
using UnityEngine.Serialization;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.EditMode.RuntimeContracts
{
    public sealed class SensorPublisherEditModeTests
    {
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags NonPublicStatic = BindingFlags.Static | BindingFlags.NonPublic;

        private readonly List<GameObject> _createdObjects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (var i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                    Object.DestroyImmediate(_createdObjects[i]);
            }

            _createdObjects.Clear();
        }

        [Test]
        public void PointCloudPublisherExposesProtectedVirtualHookAndCachesPreparedDemand()
        {
            var hook = typeof(FoxglovePointCloudPublisher).GetMethod(
                "PublishPreparedFrame",
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(PointCloudFrame), typeof(ulong) },
                modifiers: null);
            Assert.That(hook, Is.Not.Null);
            Assert.That(hook.IsFamily, Is.True, "PublishPreparedFrame must be protected.");
            Assert.That(hook.IsVirtual && !hook.IsFinal, Is.True, "PublishPreparedFrame must be virtual.");

            var go = CreateObject("PointCloudDemandHost", active: false);
            var publisher = go.AddComponent<FoxglovePointCloudPublisher>();
            var state = GetField<object>(publisher, "_publishState");
            Assert.That(state, Is.Not.Null);
            var tryGetPreparedDemand = state.GetType().GetMethod(
                "TryGetPreparedDemand",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(tryGetPreparedDemand, Is.Not.Null);

            var initialArgs = new object[] { false, false };
            Assert.That((bool)tryGetPreparedDemand.Invoke(state, initialArgs), Is.False);

            InvokeNonPublic(publisher, "SetPreparedPublishDemand", true, false);
            var setArgs = new object[] { false, false };
            Assert.That((bool)tryGetPreparedDemand.Invoke(state, setArgs), Is.True);
            Assert.That((bool)setArgs[0], Is.True);
            Assert.That((bool)setArgs[1], Is.False);

            InvokeNonPublic(publisher, "ClearPreparedPublishDemand");
            var clearedArgs = new object[] { false, false };
            Assert.That((bool)tryGetPreparedDemand.Invoke(state, clearedArgs), Is.False);
        }

        [Test]
        public void CameraAndLegacyVideoPublishersEnforcePendingReadbackBoundsAndDeferredDrainCleanup()
        {
            // 1. FoxgloveCameraPublisher: [SerializeField, Min(1)] _maxPendingReadbacks + generation & deferred drain.
            var camMaxPendingField = typeof(FoxgloveCameraPublisher).GetField("_maxPendingReadbacks", NonPublicInstance);
            Assert.That(camMaxPendingField, Is.Not.Null);
            Assert.That(camMaxPendingField.GetCustomAttribute<SerializeField>(), Is.Not.Null);
            var camMinAttr = camMaxPendingField.GetCustomAttribute<MinAttribute>();
            Assert.That(camMinAttr, Is.Not.Null);
            Assert.That(camMinAttr.min, Is.GreaterThanOrEqualTo(1f));

            var camGo = CreateObject("CameraPublisherLifecycleHost", active: false);
            camGo.AddComponent<Camera>();
            var camPub = camGo.AddComponent<FoxgloveCameraPublisher>();
            SetField(camPub, "_pendingRequests", 1);
            var camGenBefore = GetField<int>(camPub, "_captureGeneration");

            InvokeNonPublic(camPub, "OnDisable");
            var camGenAfter = GetField<int>(camPub, "_captureGeneration");
            Assert.That(camGenAfter, Is.GreaterThan(camGenBefore));
            Assert.That(GetField<bool>(camPub, "_cleanupWhenReadbacksDrain"), Is.True);

            InvokeNonPublic(camPub, "CompletePendingReadback", camGenBefore);
            Assert.That(GetField<int>(camPub, "_pendingRequests"), Is.EqualTo(0));
            Assert.That(GetField<bool>(camPub, "_cleanupWhenReadbacksDrain"), Is.False);

            // 2. Legacy FoxgloveCompressedVideoCameraPublisher: same [SerializeField, Min(1)] + generation & deferred drain.
#pragma warning disable CS0618
            var legacyMaxPendingField = typeof(FoxgloveCompressedVideoCameraPublisher).GetField("_maxPendingReadbacks", NonPublicInstance);
            Assert.That(legacyMaxPendingField, Is.Not.Null);
            Assert.That(legacyMaxPendingField.GetCustomAttribute<SerializeField>(), Is.Not.Null);
            var legacyMinAttr = legacyMaxPendingField.GetCustomAttribute<MinAttribute>();
            Assert.That(legacyMinAttr, Is.Not.Null);
            Assert.That(legacyMinAttr.min, Is.GreaterThanOrEqualTo(1f));

            var legacyGo = CreateObject("LegacyVideoPublisherLifecycleHost", active: false);
            legacyGo.AddComponent<Camera>();
            var legacyPub = legacyGo.AddComponent<FoxgloveCompressedVideoCameraPublisher>();
            SetField(legacyPub, "_pendingRequests", 1);
            var legacyGenBefore = GetField<int>(legacyPub, "_captureGeneration");

            InvokeNonPublic(legacyPub, "OnDisable");
            var legacyGenAfter = GetField<int>(legacyPub, "_captureGeneration");
            Assert.That(legacyGenAfter, Is.GreaterThan(legacyGenBefore));
            Assert.That(GetField<bool>(legacyPub, "_cleanupWhenReadbacksDrain"), Is.True);

            InvokeNonPublic(legacyPub, "CompletePendingReadback");
            Assert.That(GetField<int>(legacyPub, "_pendingRequests"), Is.EqualTo(0));
            Assert.That(GetField<bool>(legacyPub, "_cleanupWhenReadbacksDrain"), Is.False);
#pragma warning restore CS0618
        }

        [TestCase("_publishPointCloud2NativeTfAnchor", "_publishPackedPointCloudTfAnchor")]
        [TestCase("_pointCloud2NativeTfParentFrame", "_packedPointCloudTfParentFrame")]
        [TestCase("_pointCloud2NativeTfChildFrame", "_packedPointCloudTfChildFrame")]
        [TestCase("_pointCloud2NativeTfTranslation", "_packedPointCloudTfTranslation")]
        [TestCase("_pointCloud2NativeTfRotationEuler", "_packedPointCloudTfRotationEuler")]
        [TestCase("_deskewedPointCloud2NativeTopic", "_deskewedPackedPointCloudTopic")]
        [TestCase("_deskewedPointCloud2NativeMaxPublishRateHz", "_deskewedPackedPointCloudMaxPublishRateHz")]
        public void RenamedPointCloudFieldKeepsItsFormerSerializedName(string former, string current)
        {
            var field = typeof(FoxglovePointCloudPublisher).GetField(current, NonPublicInstance);

            Assert.That(field, Is.Not.Null, "Missing field: " + current);
            Assert.That(field.IsDefined(typeof(SerializeField), false), Is.True);
            Assert.That(
                field.GetCustomAttributes<FormerlySerializedAsAttribute>().Select(alias => alias.oldName),
                Is.EqualTo(new[] { former }));
        }

        [Test]
        public void CameraTimingSnapshotsAreClearedWhenTheSubsystemsRestart()
        {
            var diagnostics = typeof(FoxgloveManager).Assembly.GetTypes()
                .Single(type => type.Name == "CameraTimingDiagnostics");
            var restart = diagnostics.GetMethods(NonPublicStatic).Single(method =>
                method.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>()?.loadType
                == RuntimeInitializeLoadType.SubsystemRegistration);
            var constructor = diagnostics.Assembly.GetTypes()
                .Single(type => type.Name == "CameraTimingSnapshot").GetConstructors().Single();
            var snapshot = constructor.Invoke(constructor.GetParameters()
                .Select(parameter => parameter.ParameterType == typeof(bool)
                    ? true
                    : Convert.ChangeType(1, parameter.ParameterType))
                .ToArray());
            var last = diagnostics.GetProperty("LastSnapshotOrDefault");
            bool HasFrame() => (bool)snapshot.GetType().GetProperty("HasFrame").GetValue(last.GetValue(null));

            diagnostics.GetMethod("Publish").Invoke(null, new[] { int.MaxValue, snapshot });
            Assert.That(HasFrame(), Is.True);

            restart.Invoke(null, null);

            Assert.That(HasFrame(), Is.False);
        }

        [Test]
        public void VirtualImuOnEnableClearsSamplingState()
        {
            var go = new GameObject("VirtualImuOnEnableTest");
            _createdObjects.Add(go);
            go.SetActive(false);

            var imu = go.AddComponent<VirtualImu>();
            var hasLastVelocity = typeof(VirtualImu).GetField("_hasLastVelocity", NonPublicInstance);
            var hasEpoch = typeof(VirtualImu).GetField("_hasEpoch", NonPublicInstance);
            var nextSampleIndex = typeof(VirtualImu).GetField("_nextSampleIndex", NonPublicInstance);
            Assert.That(hasLastVelocity, Is.Not.Null);
            Assert.That(hasEpoch, Is.Not.Null);
            Assert.That(nextSampleIndex, Is.Not.Null);

            hasLastVelocity.SetValue(imu, true);
            hasEpoch.SetValue(imu, true);
            nextSampleIndex.SetValue(imu, 42L);

            InvokeNonPublic(imu, "OnEnable");

            Assert.That((bool)hasLastVelocity.GetValue(imu), Is.False);
            Assert.That((bool)hasEpoch.GetValue(imu), Is.False);
            Assert.That((long)nextSampleIndex.GetValue(imu), Is.EqualTo(0L));
        }

        private GameObject CreateObject(string name, bool active)
        {
            var go = new GameObject(name);
            go.SetActive(active);
            _createdObjects.Add(go);
            return go;
        }

        private static void SetField(object target, string name, object value)
        {
            var field = FindField(target.GetType(), name);
            Assert.That(field, Is.Not.Null, "Missing field: " + name);
            field.SetValue(target, value);
        }

        private static T GetField<T>(object target, string name)
        {
            var field = FindField(target.GetType(), name);
            Assert.That(field, Is.Not.Null, "Missing field: " + name);
            return (T)field.GetValue(target);
        }

        private static FieldInfo FindField(Type type, string name)
        {
            while (type != null)
            {
                var field = type.GetField(name, NonPublicInstance);
                if (field != null)
                    return field;
                type = type.BaseType;
            }

            return null;
        }

        private static object InvokeNonPublic(object target, string methodName, params object[] args)
        {
            var method = target.GetType().GetMethod(methodName, NonPublicInstance);
            Assert.That(method, Is.Not.Null, "Missing method: " + methodName);
            return method.Invoke(target, args);
        }
    }
}
