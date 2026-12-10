// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity

using System;
using System.IO;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Tests.FoxRun.Fixtures;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.FoxRun
{
    public sealed class FoxRunRos2InterfacePackagePreflightTests
    {
        [Fact]
        public void NoCustomContractIsExplicitlyNotRequired()
        {
            var result = FoxRunRos2InterfacePackagePreflight.Evaluate(
                Path.Combine(
                    FindRepoRoot(),
                    "build",
                    "Tests",
                    "Phase181",
                    "preflight-missing-" + Guid.NewGuid().ToString("N")),
                FoxRunGenerationModel.FromMembers(Array.Empty<FoxRunGenerationMember>()));

            Assert.Equal(FoxRunRos2InterfaceSourcePreflightState.NotRequired, result.State);
            Assert.Equal(FoxRunRos2InterfaceSourcePreflightDiagnosticCode.NoCustomContracts, result.DiagnosticCode);
            Assert.True(result.IsReady);
        }

        [Fact]
        public void MissingSourceAndMissingLockFailWithTypedActions()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var missing = FoxRunRos2InterfacePackagePreflight.Evaluate(packageRoot, BuildModel(typeof(Phase181State)));
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightState.MissingSource, missing.State);
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightDiagnosticCode.SourcePackageMissing, missing.DiagnosticCode);
                Assert.NotEmpty(missing.Contracts);

                Directory.CreateDirectory(packageRoot);
                var missingLock = FoxRunRos2InterfacePackagePreflight.Evaluate(packageRoot, BuildModel(typeof(Phase181State)));
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightState.InvalidSource, missingLock.State);
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockMissing, missingLock.DiagnosticCode);
            });
        }

        [Fact]
        public void LockedCurrentSourceIsReadyForSeparateTypesupportBuild()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(Phase181State));
                FoxRunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);

                var result = FoxRunRos2InterfacePackagePreflight.Evaluate(packageRoot, model);

                Assert.Equal(FoxRunRos2InterfaceSourcePreflightState.ReadyForBuild, result.State);
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightDiagnosticCode.None, result.DiagnosticCode);
                Assert.True(result.IsReady);
                Assert.Equal(FoxRunRos2InterfaceIdentity.DefaultRosPackageName, result.RosPackageName);
                Assert.Equal(12, result.ShortDigest.Length);
            });
        }

        [Fact]
        public void CheckedInStaticSourcePackagePassesTheSamePreflightAsACleanCheckout()
        {
            var repoRoot = FindRepoRoot();
            var packageRoot = Path.Combine(repoRoot, "Packages", FoxRunRos2InterfaceIdentity.UnityPackageId);

            var result = FoxRunRos2InterfacePackagePreflight.Evaluate(
                packageRoot,
                BuildModel(typeof(Phase181State)),
                sampleMetadata: true);

            Assert.Equal(FoxRunRos2InterfaceSourcePreflightState.ReadyForBuild, result.State);
            Assert.Equal(FoxRunRos2InterfaceSourcePreflightDiagnosticCode.None, result.DiagnosticCode);
        }

        [Fact]
        public void AdditionalContractsReusingTheLockedDtoDoNotInvalidateStaticSourceFiles()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                FoxRunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, BuildModel(typeof(Phase181State)));

                var result = FoxRunRos2InterfacePackagePreflight.Evaluate(
                    packageRoot,
                    BuildModelWithSharedDtoContracts(typeof(Phase181State)));

                Assert.Equal(FoxRunRos2InterfaceSourcePreflightState.ReadyForBuild, result.State);
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightDiagnosticCode.None, result.DiagnosticCode);
            });
        }

        [Fact]
        public void MissingMessageAndTamperedDigestAreDistinguished()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(Phase181State));
                var generated = FoxRunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);
                var payload = Path.Combine(packageRoot, "Ros2Package~", "msg", generated.Lock.Contracts[0].PayloadMessageName + ".msg");
                File.Delete(payload);

                var missing = FoxRunRos2InterfacePackagePreflight.Evaluate(packageRoot, model);
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightState.StaleSource, missing.State);
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightDiagnosticCode.SourceFileMissing, missing.DiagnosticCode);

                FoxRunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);
                File.AppendAllText(payload, "# accidental edit\n");
                var tampered = FoxRunRos2InterfacePackagePreflight.Evaluate(packageRoot, model);
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightState.InvalidSource, tampered.State);
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockInvalid, tampered.DiagnosticCode);
            });
        }

        [Fact]
        public void OutOfRangeLockIntegerReturnsTypedInvalidSource()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(Phase181State));
                FoxRunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);
                var lockPath = Path.Combine(
                    packageRoot,
                    "RuntimeSupport",
                    "foxrun-ros2-interface-lock.json");
                var source = File.ReadAllText(lockPath);
                var malformed = source.Replace(
                    "\"interfaceRevision\":1",
                    "\"interfaceRevision\":2147483648",
                    StringComparison.Ordinal);
                Assert.NotEqual(source, malformed);
                File.WriteAllText(lockPath, malformed);

                var result = FoxRunRos2InterfacePackagePreflight.Evaluate(
                    packageRoot,
                    model);

                Assert.Equal(
                    FoxRunRos2InterfaceSourcePreflightState.InvalidSource,
                    result.State);
                Assert.Equal(
                    FoxRunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockInvalid,
                    result.DiagnosticCode);
            });
        }

        [Fact]
        public void UnreadableRecordedMessageReturnsTypedInvalidSource()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(Phase181State));
                var generated = FoxRunRos2InterfacePackageWriter.Generate(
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
                    var result = FoxRunRos2InterfacePackagePreflight.Evaluate(
                        packageRoot,
                        model);

                    Assert.Equal(
                        FoxRunRos2InterfaceSourcePreflightState.InvalidSource,
                        result.State);
                    Assert.Equal(
                        FoxRunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockInvalid,
                        result.DiagnosticCode);
                }
            });
        }

        [Fact]
        public void SchemaChangeRequiresAnExplicitRevisionRatherThanStaleOverwrite()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                FoxRunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, BuildModel(typeof(Phase181State)));

                var result = FoxRunRos2InterfacePackagePreflight.Evaluate(packageRoot, BuildModel(typeof(Phase181StateV2)));

                Assert.Equal(FoxRunRos2InterfaceSourcePreflightState.RevisionRequired, result.State);
                Assert.Equal(FoxRunRos2InterfaceSourcePreflightDiagnosticCode.LockedSchemaChanged, result.DiagnosticCode);
                Assert.Contains("Restore the locked v1 DTO schema", result.Action, StringComparison.Ordinal);
            });
        }

        private static FoxRunGenerationModel BuildModel(Type dtoType)
        {
            var shape = FoxRunReflectionRos2CustomDtoShapeBuilder.Build(dtoType);
            return FoxRunGenerationModel.FromMembers(new[]
            {
                CreateMember(shape, "State", "/phase181/custom_state", 0)
            });
        }

        private static FoxRunGenerationModel BuildModelWithSharedDtoContracts(Type dtoType)
        {
            var shape = FoxRunReflectionRos2CustomDtoShapeBuilder.Build(dtoType);
            return FoxRunGenerationModel.FromMembers(new[]
            {
                CreateMember(shape, "NativePublish", "/phase181/custom/publish", 0),
                CreateMember(shape, "NativeSubscribe", "/phase181/custom/subscribe", 1),
                CreateMember(shape, "NativeBidirectional", "/phase181/custom/bidirectional", 2),
            });
        }

        private static FoxRunGenerationMember CreateMember(
            FoxRunRos2CustomDtoShape shape,
            string memberName,
            string topic,
            int rawMemberOrder)
            => new FoxRunGenerationMember(
                typeof(Phase181CustomInterfaceFixture).Namespace,
                nameof(Phase181CustomInterfaceFixture),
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
                mode: (int)FoxRunFlow.PublishAndSubscribe,
                encoding: FoxRunGenerationDescriptorConstants.JsonEncoding,
                generatesWebSocketCodec: true,
                publishTransportIds: new[]
                {
                    FoxRunR2fuGenerationConstants.ProviderId,
                    FoxRunGenerationDescriptorConstants
                        .FoxgloveWebSocketTransportId
                },
                subscribeTransportId:
                    FoxRunR2fuGenerationConstants.ProviderId,
                namedArgumentPresence:
                    FoxRunNamedArgumentPresence.PublishTransportIds
                    | FoxRunNamedArgumentPresence.SubscribeTransportId
                    | FoxRunNamedArgumentPresence.Reliability
                    | FoxRunNamedArgumentPresence.Durability
                    | FoxRunNamedArgumentPresence.History
                    | FoxRunNamedArgumentPresence.Depth,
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
            var packageRoot = Path.Combine(root, "Packages", FoxRunRos2InterfaceIdentity.UnityPackageId);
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
                    && Directory.Exists(Path.Combine(directory.FullName, "Packages", "dev.unity2foxglove.sdk")))
                {
                    return directory.FullName;
                }
                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate the repository root for the Phase181 source-package preflight.");
        }
    }
}
