// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Numerics;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class CameraSensorProfileResolverTests
    {
        [Fact]
        public void ApplyDefaultsReplacesDefaultsAndPreservesCustomValues()
        {
            const string activeDefault = "/unity/sensor/camera/image/compressed";
            const string activeRawDefault = "/unity/sensor/camera/image";
            var profile = new StubCameraProfile(
                cameraFrameId: "rig_camera",
                cameraImageTopic: "/rig/camera/image/compressed");

            string emptyTopic = "  ";
            string emptyRaw = "";
            string emptyFrame = null;
            CameraSensorProfileResolver.ApplyDefaults(
                profile, activeDefault, activeRawDefault,
                ref emptyTopic, ref emptyRaw, ref emptyFrame);
            Assert.Equal("/rig/camera/image/compressed", emptyTopic);
            Assert.Equal("/rig/camera/image", emptyRaw);
            Assert.Equal("rig_camera", emptyFrame);

            string defaultTopic = activeDefault;
            string defaultRaw = activeRawDefault;
            string defaultFrame = "unity_camera";
            CameraSensorProfileResolver.ApplyDefaults(
                profile, activeDefault, activeRawDefault,
                ref defaultTopic, ref defaultRaw, ref defaultFrame);
            Assert.Equal("/rig/camera/image/compressed", defaultTopic);
            Assert.Equal("/rig/camera/image", defaultRaw);
            Assert.Equal("rig_camera", defaultFrame);

            string customTopic = "/custom/compressed";
            string customRaw = "/custom/raw";
            string customFrame = "custom_cam";
            CameraSensorProfileResolver.ApplyDefaults(
                profile, activeDefault, activeRawDefault,
                ref customTopic, ref customRaw, ref customFrame);
            Assert.Equal("/custom/compressed", customTopic);
            Assert.Equal("/custom/raw", customRaw);
            Assert.Equal("custom_cam", customFrame);

            string untouchedTopic = activeDefault;
            string untouchedRaw = activeRawDefault;
            string untouchedFrame = "unity_camera";
            CameraSensorProfileResolver.ApplyDefaults(
                sensorUnitProfile: null, activeDefault, activeRawDefault,
                ref untouchedTopic, ref untouchedRaw, ref untouchedFrame);
            Assert.Equal(activeDefault, untouchedTopic);
            Assert.Equal(activeRawDefault, untouchedRaw);
            Assert.Equal("unity_camera", untouchedFrame);
        }

        private sealed class StubCameraProfile : ISensorCameraProfile
        {
            public StubCameraProfile(string cameraFrameId, string cameraImageTopic)
            {
                CameraFrameId = cameraFrameId;
                CameraImageTopic = cameraImageTopic;
            }

            public string SensorFrameId => "rig_sensor";
            public string CameraFrameId { get; }
            public string CameraImageTopic { get; }
            public string CameraInfoTopic => "/rig/camera/camera_info";
            public Vector3 CameraToSensorTranslationMeters => Vector3.Zero;
            public Quaternion CameraToSensorRotation => Quaternion.Identity;
        }
    }
}
