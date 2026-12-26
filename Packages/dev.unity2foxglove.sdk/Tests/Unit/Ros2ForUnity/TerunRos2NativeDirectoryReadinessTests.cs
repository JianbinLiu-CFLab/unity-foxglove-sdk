// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Generic;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class TerunRos2NativeDirectoryReadinessTests
    {
        [Fact]
        public void CatalogIsUnavailableAfterEditorNativeDirectoryIsRejected()
        {
            TerunRos2CustomTypesupportCatalogRegistry.ResetForTests();
            try
            {
                var catalog = new NativeDirectoryCatalog();
                TerunRos2CustomTypesupportNativePluginBootstrap.RegisterEditorNativeDirectory(
                    catalog.GetType().Assembly,
                    () => throw new ArgumentException("The add-on contains a runtime-owned DLL."));
                TerunRos2CustomTypesupportCatalogRegistry.Register(catalog);

                Assert.Equal(
                    TerunRos2CustomTypesupportReadinessCode.NativePluginRegistrationFailed,
                    TerunRos2CustomTypesupportCatalogRegistry.Evaluate(
                        catalog.BaseRuntimePackageId, catalog.InterfaceDigest, "rmw_fastrtps_cpp").Code);

                TerunRos2CustomTypesupportCatalogRegistry.ResetForSubsystemRegistration();
                TerunRos2CustomTypesupportCatalogRegistry.Register(catalog);

                Assert.True(TerunRos2CustomTypesupportCatalogRegistry.Evaluate(
                    catalog.BaseRuntimePackageId, catalog.InterfaceDigest, "rmw_fastrtps_cpp").IsReady);
            }
            finally
            {
                TerunRos2CustomTypesupportCatalogRegistry.ResetForTests();
            }
        }

        private sealed class NativeDirectoryCatalog : ITerunRos2CustomTypesupportCatalog
        {
            public string SourcePackageId => TerunRos2InterfaceIdentity.UnityPackageId;
            public string RosPackageName => TerunRos2InterfaceIdentity.DefaultRosPackageName;
            public int InterfaceRevision => 1;
            public string InterfaceDigest => new string('a', 64);
            public string BaseRuntimePackageId => "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
            public string Platform => "win64";
            public IReadOnlyList<string> SupportedRmwImplementations { get; } = new[] { "rmw_fastrtps_cpp" };
            public IReadOnlyList<TerunRos2CustomTypesupportTypeMapEntry> TypeMap { get; } = new[]
            {
                new TerunRos2CustomTypesupportTypeMapEntry(
                    TerunRos2InterfaceIdentity.DefaultRosPackageName + "/msg/State",
                    TerunRos2InterfaceIdentity.DefaultRosPackageName + ".msg.State")
            };
        }
    }
}
#endif
