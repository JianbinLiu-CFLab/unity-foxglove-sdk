// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed partial class FoxRunRos2CustomPublisherBackendTests
    {
        [Theory]
        [InlineData(ROS2.NativeLibraryLoadStage.Probe, 2, "NativeLibraryLoadError.Probe.Win32_2", false)]
        [InlineData(ROS2.NativeLibraryLoadStage.Load, 126, "NativeLibraryLoadError.Load.Win32_126", false)]
        [InlineData(ROS2.NativeLibraryLoadStage.Identity, 0, "NativeLibraryLoadError.Identity.Win32_0", true)]
        public void ExactNativeLoadFailureReportsStageAndRestartGuidance(
            ROS2.NativeLibraryLoadStage stage, int win32Error, string failureKind, bool restartRequired)
        {
            var driver = new FakeNodeDriver
            {
                PublisherFailure = new TypeInitializationException(
                    typeof(TestEnvelope).FullName,
                    new ROS2.NativeLibraryLoadError(@"C:\private\custom.dll", stage, win32Error))
            };
            var owner = new Ros2ForUnityFoxRunNodeOwner(driver, () => true, new ManagedQosFactory());
            var publisher = owner.AcquirePublisherBackend();

            var registration = publisher.Register<TestEnvelope>(Contract(), FoxRunResolvedQos.Default);
            publisher.ReleaseNodeOwnership();
            owner.ReleaseHostOwnership();

            Assert.Equal(FoxRunRos2RegistrationError.NativeRuntimeSurfaceUnavailable, registration.Error);
            Assert.Equal(failureKind, registration.FailureKind);
            Assert.Equal(restartRequired, registration.Diagnostic.Contains("restart the Editor", StringComparison.Ordinal));
            Assert.DoesNotContain("private", registration.Diagnostic, StringComparison.Ordinal);
            Assert.Equal(1, driver.ReleaseNodeCount);
        }
    }
}
#endif
