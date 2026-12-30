// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity

using System;
using System.IO;
using Terun;
using Terun.Samples;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class TerunRos2InterfacePackagePreflightTests
    {
        [Fact]
        public void NoCustomContractIsExplicitlyNotRequired()
        {
            var result = TerunRos2InterfacePackagePreflight.Evaluate(
                Path.Combine(
                    FindRepoRoot(),
                    "build",
                    "Tests",
                    "Phase181",
                    "preflight-missing-" + Guid.NewGuid().ToString("N")),
                TerunGenerationModel.FromMembers(Array.Empty<TerunGenerationMember>()));

            Assert.Equal(TerunRos2InterfaceSourcePreflightState.NotRequired, result.State);
            Assert.Equal(TerunRos2InterfaceSourcePreflightDiagnosticCode.NoCustomContracts, result.DiagnosticCode);
            Assert.True(result.IsReady);
        }

        [Fact]
        public void MissingSourceAndMissingLockFailWithTypedActions()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var missing = TerunRos2InterfacePackagePreflight.Evaluate(packageRoot, BuildModel(typeof(SampleCustomState)));
                Assert.Equal(TerunRos2InterfaceSourcePreflightState.MissingSource, missing.State);
                Assert.Equal(TerunRos2InterfaceSourcePreflightDiagnosticCode.SourcePackageMissing, missing.DiagnosticCode);
                Assert.NotEmpty(missing.Contracts);

                Directory.CreateDirectory(packageRoot);
                var missingLock = TerunRos2InterfacePackagePreflight.Evaluate(packageRoot, BuildModel(typeof(SampleCustomState)));
                Assert.Equal(TerunRos2InterfaceSourcePreflightState.InvalidSource, missingLock.State);
                Assert.Equal(TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockMissing, missingLock.DiagnosticCode);
            });
        }

        [Fact]
        public void LockedCurrentSourceIsReadyForSeparateTypesupportBuild()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(SampleCustomState));
                TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);

                var result = TerunRos2InterfacePackagePreflight.Evaluate(packageRoot, model);

                Assert.Equal(TerunRos2InterfaceSourcePreflightState.ReadyForBuild, result.State);
                Assert.Equal(TerunRos2InterfaceSourcePreflightDiagnosticCode.None, result.DiagnosticCode);
                Assert.True(result.IsReady);
                Assert.Equal(TerunRos2InterfaceIdentity.DefaultRosPackageName, result.RosPackageName);
                Assert.Equal(12, result.ShortDigest.Length);
            });
        }

        [Fact]
        public void CheckedInStaticSourcePackagePassesTheSamePreflightAsACleanCheckout()
        {
            var repoRoot = FindRepoRoot();
            var packageRoot = Path.Combine(repoRoot, "Packages", "ros2", TerunRos2InterfaceIdentity.UnityPackageId);

            var result = TerunRos2InterfacePackagePreflight.Evaluate(
                packageRoot,
                BuildModel(typeof(SampleCustomState)),
                sampleMetadata: true);

            Assert.Equal(TerunRos2InterfaceSourcePreflightState.ReadyForBuild, result.State);
            Assert.Equal(TerunRos2InterfaceSourcePreflightDiagnosticCode.None, result.DiagnosticCode);
        }

        [Fact]
        public void AdditionalContractsReusingTheLockedDtoDoNotInvalidateStaticSourceFiles()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, BuildModel(typeof(SampleCustomState)));

                var result = TerunRos2InterfacePackagePreflight.Evaluate(
                    packageRoot,
                    BuildModelWithSharedDtoContracts(typeof(SampleCustomState)));

                Assert.Equal(TerunRos2InterfaceSourcePreflightState.ReadyForBuild, result.State);
                Assert.Equal(TerunRos2InterfaceSourcePreflightDiagnosticCode.None, result.DiagnosticCode);
            });
        }

        [Fact]
        public void MissingMessageAndTamperedDigestAreDistinguished()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(SampleCustomState));
                var generated = TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);
                var payload = Path.Combine(packageRoot, "Ros2Package~", "msg", generated.Lock.Contracts[0].PayloadMessageName + ".msg");
                File.Delete(payload);

                var missing = TerunRos2InterfacePackagePreflight.Evaluate(packageRoot, model);
                Assert.Equal(TerunRos2InterfaceSourcePreflightState.StaleSource, missing.State);
                Assert.Equal(TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceFileMissing, missing.DiagnosticCode);

                TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);
                File.AppendAllText(payload, "# accidental edit\n");
                var tampered = TerunRos2InterfacePackagePreflight.Evaluate(packageRoot, model);
                Assert.Equal(TerunRos2InterfaceSourcePreflightState.InvalidSource, tampered.State);
                Assert.Equal(TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockInvalid, tampered.DiagnosticCode);
            });
        }

        [Fact]
        public void OutOfRangeLockIntegerReturnsTypedInvalidSource()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(SampleCustomState));
                TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);
                var lockPath = Path.Combine(
                    packageRoot,
                    "RuntimeSupport",
                    "terun-ros2-interface-lock.json");
                var source = File.ReadAllText(lockPath);
                var malformed = source.Replace(
                    "\"interfaceRevision\":1",
                    "\"interfaceRevision\":2147483648",
                    StringComparison.Ordinal);
                Assert.NotEqual(source, malformed);
                File.WriteAllText(lockPath, malformed);

                var result = TerunRos2InterfacePackagePreflight.Evaluate(
                    packageRoot,
                    model);

                Assert.Equal(
                    TerunRos2InterfaceSourcePreflightState.InvalidSource,
                    result.State);
                Assert.Equal(
                    TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockInvalid,
                    result.DiagnosticCode);
            });
        }

        [Fact]
        public void UnreadableRecordedMessageReturnsTypedInvalidSource()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(SampleCustomState));
                var generated = TerunRos2InterfacePackageWriter.Generate(
                    repoRoot,
                    packageRoot,
                    model);
                var payload = Path.Combine(
                    packageRoot,
                    "Ros2Package~",
                    "msg",
                    generated.Lock.Contracts[0].PayloadMessageName + ".msg");

                using (new FileStream(
                           payload,
                           FileMode.Open,
                           FileAccess.ReadWrite,
                           FileShare.None))
                {
                    var result = TerunRos2InterfacePackagePreflight.Evaluate(
                        packageRoot,
                        model);

                    Assert.Equal(
                        TerunRos2InterfaceSourcePreflightState.InvalidSource,
                        result.State);
                    Assert.Equal(
                        TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockInvalid,
                        result.DiagnosticCode);
                }
            });
        }

        [Fact]
        public void SchemaChangeRequiresAnExplicitRevisionRatherThanStaleOverwrite()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, BuildModel(typeof(SampleCustomState)));

                var result = TerunRos2InterfacePackagePreflight.Evaluate(packageRoot, BuildModel(typeof(SampleCustomStateV2)));

                Assert.Equal(TerunRos2InterfaceSourcePreflightState.RevisionRequired, result.State);
                Assert.Equal(TerunRos2InterfaceSourcePreflightDiagnosticCode.LockedSchemaChanged, result.DiagnosticCode);
                Assert.Contains("Restore the locked v1 DTO schema", result.Action, StringComparison.Ordinal);
            });
        }

        private static TerunGenerationModel BuildModel(Type dtoType)
        {
            var shape = TerunReflectionRos2CustomDtoShapeBuilder.Build(dtoType);
            return TerunGenerationModel.FromMembers(new[]
            {
                CreateMember(shape, "State", "/terun/sample_custom_state", 0)
            });
        }

        private static TerunGenerationModel BuildModelWithSharedDtoContracts(Type dtoType)
        {
            var shape = TerunReflectionRos2CustomDtoShapeBuilder.Build(dtoType);
            return TerunGenerationModel.FromMembers(new[]
            {
                CreateMember(shape, "NativePublish", "/phase181/custom/publish", 0),
                CreateMember(shape, "NativeSubscribe", "/phase181/custom/subscribe", 1),
                CreateMember(shape, "NativeBidirectional", "/phase181/custom/bidirectional", 2),
            });
        }

        private static TerunGenerationMember CreateMember(
            TerunRos2CustomDtoShape shape,
            string memberName,
            string topic,
            int rawMemberOrder)
            => new TerunGenerationMember(
                typeof(CustomInterfaceSampleFixture).Namespace,
                nameof(CustomInterfaceSampleFixture),
                memberName,
                "property",
                shape.FullyQualifiedTypeName,
                isValueType: false,
                isArray: false,
                elementTypeName: string.Empty,
                topic,
                hz: 10f,
                schemaName: string.Empty,
                policy: 0,
                tolerance: 0f,
                hostKind: "fixture",
                rawMemberOrder,
                conditionalSymbols: string.Empty,
                mode: (int)TerunFlow.PublishAndSubscribe,
                encoding: TerunGenerationDescriptorConstants.JsonEncoding,
                generatesWebSocketCodec: true,
                publishTransportIds: new[]
                {
                    TerunR2fuGenerationConstants.ProviderId,
                    TerunGenerationDescriptorConstants
                        .FoxgloveWebSocketTransportId
                },
                subscribeTransportId:
                    TerunR2fuGenerationConstants.ProviderId,
                namedArgumentPresence:
                    TerunNamedArgumentPresence.PublishTransportIds
                    | TerunNamedArgumentPresence.SubscribeTransportId
                    | TerunNamedArgumentPresence.Reliability
                    | TerunNamedArgumentPresence.Durability
                    | TerunNamedArgumentPresence.History
                    | TerunNamedArgumentPresence.Depth,
                reliability: "reliable",
                durability: "volatile",
                history: "keep-last",
                depth: 10);

        private static void WithTempPackage(Action<string, string> action)
        {
            var root = Path.Combine(
                FindRepoRoot(),
                "build",
                "Tests",
                "Phase181",
                "preflight-" + Guid.NewGuid().ToString("N"));
            var packageRoot = Path.Combine(root, "Packages", TerunRos2InterfaceIdentity.UnityPackageId);
            try
            {
                action(root, packageRoot);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void TemporaryPackageFixtureStaysInsideTheRepositoryBuildRoot()
        {
            WithTempPackage((root, _) =>
            {
                var expectedRoot = Path.Combine(FindRepoRoot(), "build", "Tests", "Phase181");
                Assert.StartsWith(expectedRoot, root, StringComparison.OrdinalIgnoreCase);
            });
        }

        private static string FindRepoRoot()
        {
            var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, ".gitattributes"))
                    && Directory.Exists(Path.Combine(directory.FullName, "Packages", "backends", "dev.terun.foxglove")))
                {
                    return directory.FullName;
                }
                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate the repository root for the Phase181 source-package preflight.");
        }
    }
}
