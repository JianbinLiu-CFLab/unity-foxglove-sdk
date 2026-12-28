// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Player-safe fail-closed catalog readiness tests without AssetDatabase.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System.Collections.Generic;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Phase", "181-C")]
    [Trait("Domain", "CustomTypesupportCatalog")]
    public sealed class TerunRos2CustomTypesupportCatalogRegistryTests
    {
        private const string Runtime = "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
        private const string Digest = "f55758298bc45bd60d9ebb1cd92fac86d647c1574e04e16ddf72d3d7fb2531be";

        [Fact]
        public void OneExactCatalogIsReady()
        {
            Reset();
            TerunRos2CustomTypesupportCatalogRegistry.Register(ValidCatalog());

            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.Ready,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, Digest, "rmw_fastrtps_cpp").Code);
        }

        [Fact]
        public void AddOnNativePluginBootstrapIgnoresAMissingAssembly()
        {
            TerunRos2CustomTypesupportNativePluginBootstrap.Register(null);
        }

        [Fact]
        public void RevisionedCatalogUsesItsOwnVersionedRosPackageName()
        {
            Reset();
            const string rosPackageName = "terun_interfaces_v2";
            TerunRos2CustomTypesupportCatalogRegistry.Register(new Catalog(
                sourcePackageId: "dev.terun.ros2.interfaces",
                rosPackageName: rosPackageName,
                interfaceRevision: 2,
                interfaceDigest: Digest,
                baseRuntime: Runtime,
                platform: "win64",
                rmws: new[] { "rmw_fastrtps_cpp" },
                typeMap: new[]
                {
                    new TerunRos2CustomTypesupportTypeMapEntry(
                        rosPackageName + "/msg/SampleCustomStateE57FAE86F8FEEnvelope",
                        rosPackageName + ".msg.SampleCustomStateE57FAE86F8FEEnvelope")
                }));

            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.Ready,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, Digest, "rmw_fastrtps_cpp").Code);
        }

        [Fact]
        public void CatalogRosPackageNameMustUseTheSharedIdentityGrammar()
        {
            Reset();
            var rosPackageName = "a" + new string('b', 252) + "_v1";
            TerunRos2CustomTypesupportCatalogRegistry.Register(new Catalog(
                sourcePackageId: "dev.terun.ros2.interfaces",
                rosPackageName: rosPackageName,
                interfaceRevision: 1,
                interfaceDigest: Digest,
                baseRuntime: Runtime,
                platform: "win64",
                rmws: new[] { "rmw_fastrtps_cpp" },
                typeMap: new[]
                {
                    new TerunRos2CustomTypesupportTypeMapEntry(
                        rosPackageName + "/msg/SampleCustomStateE57FAE86F8FEEnvelope",
                        rosPackageName + ".msg.SampleCustomStateE57FAE86F8FEEnvelope")
                }));

            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.InvalidCatalog,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, Digest, "rmw_fastrtps_cpp").Code);
        }

        [Fact]
        public void MissingDuplicateMismatchAndMalformedCatalogsFailClosed()
        {
            Reset();
            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.MissingCatalog,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, Digest, "rmw_fastrtps_cpp").Code);

            TerunRos2CustomTypesupportCatalogRegistry.Register(ValidCatalog());
            TerunRos2CustomTypesupportCatalogRegistry.Register(ValidCatalog());
            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.DuplicateCatalog,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, Digest, "rmw_fastrtps_cpp").Code);

            Reset();
            TerunRos2CustomTypesupportCatalogRegistry.Register(ValidCatalog());
            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.RuntimeMismatch,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate("other.runtime", Digest, "rmw_fastrtps_cpp").Code);
            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.DigestMismatch,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, "other", "rmw_fastrtps_cpp").Code);
            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.UnsupportedRmw,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, Digest, "rmw_zenoh_cpp").Code);

            Reset();
            TerunRos2CustomTypesupportCatalogRegistry.Register(new Catalog(
                sourcePackageId: "",
                rosPackageName: "terun_interfaces_v1",
                interfaceRevision: 1,
                interfaceDigest: Digest,
                baseRuntime: Runtime,
                platform: "win64",
                rmws: new[] { "rmw_fastrtps_cpp" },
                typeMap: new[] { new TerunRos2CustomTypesupportTypeMapEntry("", "") }));
            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.InvalidCatalog,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, Digest, "rmw_fastrtps_cpp").Code);
        }

        [Fact]
        public void RegistrationAfterNativeSessionStopRemainsNonReady()
        {
            Reset();
            TerunRos2CustomTypesupportCatalogRegistry.MarkNativeSessionStopped();
            TerunRos2CustomTypesupportCatalogRegistry.Register(ValidCatalog());

            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.NativeSessionStopped,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, Digest, "rmw_fastrtps_cpp").Code);
        }

        [Fact]
        public void SubsystemRegistrationClearsCatalogAndStoppedSessionState()
        {
            Reset();
            TerunRos2CustomTypesupportCatalogRegistry.Register(ValidCatalog());
            TerunRos2CustomTypesupportCatalogRegistry.MarkNativeSessionStopped();

            TerunRos2CustomTypesupportCatalogRegistry.ResetForSubsystemRegistration();

            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.MissingCatalog,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, Digest, "rmw_fastrtps_cpp").Code);
            TerunRos2CustomTypesupportCatalogRegistry.Register(ValidCatalog());
            Assert.Equal(
                TerunRos2CustomTypesupportReadinessCode.Ready,
                TerunRos2CustomTypesupportCatalogRegistry.Evaluate(Runtime, Digest, "rmw_fastrtps_cpp").Code);
        }

        private static void Reset()
        {
            TerunRos2CustomTypesupportCatalogRegistry.ResetForTests();
        }

        private static ITerunRos2CustomTypesupportCatalog ValidCatalog()
        {
            return new Catalog(
                sourcePackageId: "dev.terun.ros2.interfaces",
                rosPackageName: "terun_interfaces_v1",
                interfaceRevision: 1,
                interfaceDigest: Digest,
                baseRuntime: Runtime,
                platform: "win64",
                rmws: new[] { "rmw_fastrtps_cpp" },
                typeMap: new[]
                {
                    new TerunRos2CustomTypesupportTypeMapEntry(
                        "terun_interfaces_v1/msg/SampleCustomStateE57FAE86F8FEEnvelope",
                        "terun_interfaces_v1.msg.SampleCustomStateE57FAE86F8FEEnvelope")
                });
        }

        private sealed class Catalog : ITerunRos2CustomTypesupportCatalog
        {
            public Catalog(
                string sourcePackageId,
                string rosPackageName,
                int interfaceRevision,
                string interfaceDigest,
                string baseRuntime,
                string platform,
                IReadOnlyList<string> rmws,
                IReadOnlyList<TerunRos2CustomTypesupportTypeMapEntry> typeMap)
            {
                SourcePackageId = sourcePackageId;
                RosPackageName = rosPackageName;
                InterfaceRevision = interfaceRevision;
                InterfaceDigest = interfaceDigest;
                BaseRuntimePackageId = baseRuntime;
                Platform = platform;
                SupportedRmwImplementations = rmws;
                TypeMap = typeMap;
            }

            public string SourcePackageId { get; }
            public string RosPackageName { get; }
            public int InterfaceRevision { get; }
            public string InterfaceDigest { get; }
            public string BaseRuntimePackageId { get; }
            public string Platform { get; }
            public IReadOnlyList<string> SupportedRmwImplementations { get; }
            public IReadOnlyList<TerunRos2CustomTypesupportTypeMapEntry> TypeMap { get; }
        }
    }
}
#endif
