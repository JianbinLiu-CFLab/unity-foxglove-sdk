// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Generic;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class FoxRunRos2NativeDirectoryReadinessTests
    {
        [Fact]
        public void CatalogIsUnavailableAfterEditorNativeDirectoryIsRejected()
        {
            FoxRunRos2CustomTypesupportCatalogRegistry.ResetForTests();
            try
            {
                var catalog = new NativeDirectoryCatalog();
                FoxRunRos2CustomTypesupportNativePluginBootstrap.RegisterEditorNativeDirectory(
                    catalog.GetType().Assembly,
                    () => throw new ArgumentException("The add-on contains a runtime-owned DLL."));
                FoxRunRos2CustomTypesupportCatalogRegistry.Register(catalog);

                Assert.Equal(
                    FoxRunRos2CustomTypesupportReadinessCode.NativePluginRegistrationFailed,
                    FoxRunRos2CustomTypesupportCatalogRegistry.Evaluate(
                        catalog.BaseRuntimePackageId, catalog.InterfaceDigest, "rmw_fastrtps_cpp").Code);

                FoxRunRos2CustomTypesupportCatalogRegistry.ResetForSubsystemRegistration();
                FoxRunRos2CustomTypesupportCatalogRegistry.Register(catalog);

                Assert.True(FoxRunRos2CustomTypesupportCatalogRegistry.Evaluate(
                    catalog.BaseRuntimePackageId, catalog.InterfaceDigest, "rmw_fastrtps_cpp").IsReady);
            }
            finally
            {
                FoxRunRos2CustomTypesupportCatalogRegistry.ResetForTests();
            }
        }

        private sealed class NativeDirectoryCatalog : IFoxRunRos2CustomTypesupportCatalog
        {
            public string SourcePackageId => FoxRunRos2InterfaceIdentity.UnityPackageId;
            public string RosPackageName => FoxRunRos2InterfaceIdentity.DefaultRosPackageName;
            public int InterfaceRevision => 1;
            public string InterfaceDigest => new string('a', 64);
            public string BaseRuntimePackageId => "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
            public string Platform => "win64";
            public IReadOnlyList<string> SupportedRmwImplementations { get; } = new[] { "rmw_fastrtps_cpp" };
            public IReadOnlyList<FoxRunRos2CustomTypesupportTypeMapEntry> TypeMap { get; } = new[]
            {
                new FoxRunRos2CustomTypesupportTypeMapEntry(
                    FoxRunRos2InterfaceIdentity.DefaultRosPackageName + "/msg/State",
                    FoxRunRos2InterfaceIdentity.DefaultRosPackageName + ".msg.State")
            };
        }
    }
}
#endif
