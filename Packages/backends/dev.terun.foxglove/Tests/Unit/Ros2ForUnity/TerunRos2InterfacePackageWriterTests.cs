// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Terun;
using Terun.Samples;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class TerunRos2InterfacePackageWriterTests
    {
        [Fact]
        public void RendererProducesDeterministicPayloadEnvelopeAndPortableRosPackageFiles()
        {
            var rendered = TerunRos2InterfacePackageRenderer.Render(
                BuildModel(typeof(SampleCustomState)),
                sampleMetadata: true);

            Assert.True(rendered.HasCustomContracts);
            Assert.Equal(TerunRos2InterfaceIdentity.DefaultRosPackageName, rendered.Lock.RosPackageName);
            Assert.Contains(rendered.Files, file => file.RelativePath == "package.json");
            Assert.Contains(rendered.Files, file => file.RelativePath == "Ros2Package~/package.xml");
            Assert.Contains(rendered.Files, file => file.RelativePath == "Ros2Package~/CMakeLists.txt");
            Assert.Contains(
                "Sample source-only",
                rendered.GetText("package.json"),
                StringComparison.Ordinal);
            Assert.Contains(
                "generate their own interface package",
                rendered.GetText("README.md"),
                StringComparison.OrdinalIgnoreCase);
            var payload = Assert.Single(rendered.Files, file => file.Text.Contains("int32 count", StringComparison.Ordinal));
            var envelope = Assert.Single(rendered.Files, file => file.RelativePath.EndsWith("Envelope.msg", StringComparison.Ordinal));
            Assert.Contains("int32 count", payload.Text, StringComparison.Ordinal);
            Assert.Contains("bool terun_has_message", payload.Text, StringComparison.Ordinal);
            Assert.Contains("builtin_interfaces/Time terun_stamp", envelope.Text, StringComparison.Ordinal);
            Assert.Contains("terun_origin_id", envelope.Text, StringComparison.Ordinal);
            Assert.Contains("rosidl_default_generators", rendered.GetText("Ros2Package~/CMakeLists.txt"), StringComparison.Ordinal);
            Assert.Contains("ament_cmake", rendered.GetText("Ros2Package~/package.xml"), StringComparison.Ordinal);
            Assert.DoesNotContain(
                "ros2Custom",
                TerunGenerationDescriptorJsonWriter.Write(
                    BuildModel(typeof(SampleCustomState))),
                StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void RenderedRosPackageDeclaresTheAmentBuildType()
        {
            var rendered = TerunRos2InterfacePackageRenderer.Render(BuildModel(typeof(SampleCustomState)));

            var package = XDocument.Parse(rendered.GetText("Ros2Package~/package.xml")).Root;

            Assert.Equal("ament_cmake", package?.Element("export")?.Element("build_type")?.Value);
        }

        [Fact]
        public void GenericRendererPreservesTheV1DigestWhenOnlySampleMetadataDiffers()
        {
            var rendered = TerunRos2InterfacePackageRenderer.Render(BuildModel(typeof(SampleCustomState)));

            Assert.Equal(
                "0820db3e235f6e8772d672663d24add12b193c04a67f4d81ddb15892b08cd80a",
                rendered.InterfaceDigest);
            Assert.Contains(
                "Deterministic source-only ROS2 interface package",
                rendered.GetText("package.json"),
                StringComparison.Ordinal);
            Assert.DoesNotContain("Sample source-only", rendered.GetText("package.json"), StringComparison.Ordinal);
        }

        [Fact]
        public void LegacyV1PackageRegeneratesWithoutRevisionWhenTheWireSchemaIsUnchanged()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(SampleCustomState));
                var first = TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);

                Assert.Equal(
                    "0820db3e235f6e8772d672663d24add12b193c04a67f4d81ddb15892b08cd80a",
                    first.Lock.InterfaceDigest);

                var preflight = TerunRos2InterfacePackagePreflight.Evaluate(packageRoot, model);
                Assert.Equal(TerunRos2InterfaceSourcePreflightState.ReadyForBuild, preflight.State);
                Assert.True(preflight.IsReady);

                var second = TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);
                Assert.False(second.Changed);
                Assert.Equal(first.Lock.InterfaceDigest, second.Lock.InterfaceDigest);
            });
        }

        [Fact]
        public void RendererRejectsIdentityThatGeneratedConsumersCannotBind()
        {
            Assert.Throws<TerunRos2InterfaceRenderException>(() =>
                TerunRos2InterfacePackageRenderer.Render(
                    BuildModel(typeof(SampleCustomState)),
                    "project_interfaces_v1"));
            Assert.Throws<TerunRos2InterfaceRenderException>(() =>
                TerunRos2InterfacePackageRenderer.Render(
                    BuildModel(typeof(SampleCustomState)),
                    "terun_interfaces_v2"));
        }

        [Fact]
        public void RendererSharesOneEnvelopeFileAcrossContractsUsingTheSameDto()
        {
            var rendered = TerunRos2InterfacePackageRenderer.Render(BuildModelWithSharedDtoContracts(typeof(SampleCustomState)));
            var envelopePath = "Ros2Package~/msg/SampleCustomStateE57FAE86F8FEEnvelope.msg";

            Assert.Equal(3, rendered.Lock.Contracts.Count);
            Assert.Single(rendered.Files, file => string.Equals(file.RelativePath, envelopePath, StringComparison.Ordinal));
            Assert.Single(rendered.Lock.Contracts.Select(contract => contract.EnvelopeMessageName).Distinct(StringComparer.Ordinal));
            Assert.Single(rendered.Lock.Contracts.Select(contract => contract.EnvelopeDigest).Distinct(StringComparer.Ordinal));
        }

        [Fact]
        public void RendererRejectsReferenceOrUnsupportedNestedSequenceElements()
        {
            var root = TerunReflectionRos2CustomDtoShapeBuilder.Build(
                typeof(Phase184NestedSequenceState));
            Assert.False(root.IsSupported);
            Assert.Contains(
                root.Diagnostics,
                diagnostic => diagnostic.Contains("reference elements", StringComparison.Ordinal));
        }

        [Fact]
        public void RendererAndCheckedInStaticPackageMatchTheExactGoldenUtf8LfFiles()
        {
            var rendered = TerunRos2InterfacePackageRenderer.Render(
                BuildModel(typeof(SampleCustomState)),
                sampleMetadata: true);
            var repoRoot = FindRepoRoot();
            AssertGoldenEquals(
                Path.Combine(repoRoot, "Packages", "backends", "dev.terun.foxglove", "Tests", "Unit", "Terun", "Fixtures", "CustomInterfaceGolden"),
                rendered.Files);
            AssertGoldenEquals(
                Path.Combine(repoRoot, "Packages", "ros2", TerunRos2InterfaceIdentity.UnityPackageId),
                rendered.Files);
        }

        [Fact]
        public void IdenticalGenerationPreservesExistingMetadataAndProducesNoDiff()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(SampleCustomState));
                var first = TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);
                var retainedMeta = Path.Combine(packageRoot, "RuntimeSupport", "retained.asset.meta");
                Directory.CreateDirectory(Path.GetDirectoryName(retainedMeta));
                File.WriteAllText(retainedMeta, "fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\n");
                var before = Snapshot(packageRoot);

                var second = TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);

                Assert.True(first.Changed);
                Assert.False(second.Changed);
                Assert.Equal(before, Snapshot(packageRoot));
                Assert.Contains("0123456789abcdef", File.ReadAllText(retainedMeta), StringComparison.Ordinal);
            });
        }

        [Fact]
        public void SchemaChangeRequiresExplicitMonotonicRevisionBeforeAnyReplacement()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, BuildModel(typeof(SampleCustomState)));
                var before = Snapshot(packageRoot);

                var error = Assert.Throws<TerunRos2InterfaceRevisionRequiredException>(() =>
                    TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, BuildModel(typeof(SampleCustomStateV2))));
                Assert.Contains("Restore the locked v1 DTO schema", error.Message, StringComparison.Ordinal);
                Assert.Equal(before, Snapshot(packageRoot));

                Assert.Throws<TerunRos2InterfaceRenderException>(() =>
                    TerunRos2InterfacePackageWriter.Generate(
                        repoRoot,
                        packageRoot,
                        BuildModel(typeof(SampleCustomStateV2)),
                        nextRevision: "terun_interfaces_v2"));
                Assert.Equal(before, Snapshot(packageRoot));
            });
        }

        [Fact]
        public void InitialOperatorPackageNameIsFrozenAsTheOnlyAllowedRevisionStem()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                Assert.Throws<TerunRos2InterfaceRenderException>(() =>
                    TerunRos2InterfacePackageWriter.Generate(
                        repoRoot,
                        packageRoot,
                        BuildModel(typeof(SampleCustomState)),
                        nextRevision: "project_interfaces_v1"));

                Assert.Throws<TerunRos2InterfaceRevisionRequiredException>(() =>
                    TerunRos2InterfacePackageWriter.Generate(
                        repoRoot,
                        packageRoot,
                        BuildModel(typeof(SampleCustomStateV2)),
                        nextRevision: "other_interfaces_v2"));

                Assert.Throws<TerunRos2InterfaceRevisionRequiredException>(() =>
                    TerunRos2InterfacePackageWriter.Generate(
                        repoRoot,
                        packageRoot,
                        BuildModel(typeof(SampleCustomStateV2)),
                        nextRevision: "project_interfaces_v2"));
            });
        }

        [Fact]
        public void InvalidAndMalformedInputsFailClosedWithoutChangingExistingPackage()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, BuildModel(typeof(SampleCustomState)));
                var before = Snapshot(packageRoot);
                File.WriteAllText(
                    Path.Combine(packageRoot, "RuntimeSupport", "terun-ros2-interface-lock.json"),
                    "{ bad lock");
                var malformed = Snapshot(packageRoot);

                Assert.Throws<TerunRos2InterfaceInvalidLockException>(() =>
                    TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, BuildModel(typeof(SampleCustomState))));
                Assert.Equal(malformed, Snapshot(packageRoot));

                Directory.Delete(packageRoot, recursive: true);
                Assert.Throws<TerunRos2InterfaceRenderException>(() =>
                    TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, BuildInvalidModel()));
                Assert.False(Directory.Exists(packageRoot));
                Assert.NotEmpty(before);
            });
        }

        [Fact]
        public void CancellationAndInterruptionLeaveThePreviousPackageByteIdentical()
        {
            WithTempPackage((repoRoot, packageRoot) =>
            {
                var model = BuildModel(typeof(SampleCustomState));
                TerunRos2InterfacePackageWriter.Generate(repoRoot, packageRoot, model);
                var before = Snapshot(packageRoot);

                Assert.Throws<OperationCanceledException>(() => TerunRos2InterfacePackageWriter.Generate(
                    repoRoot,
                    packageRoot,
                    BuildModel(typeof(SampleCustomStateV2)),
                    nextRevision: "terun_interfaces_v2",
                    isCancellationRequested: () => true));
                Assert.Equal(before, Snapshot(packageRoot));

                Assert.Throws<TerunRos2InterfaceRenderException>(() => TerunRos2InterfacePackageWriter.Generate(
                    repoRoot,
                    packageRoot,
                    BuildModel(typeof(SampleCustomStateV2)),
                    nextRevision: "terun_interfaces_v2",
                    beforeCommit: () => throw new IOException("simulated interruption")));
                Assert.Equal(before, Snapshot(packageRoot));
            });
        }

        private static TerunGenerationModel BuildModel(Type dtoType)
        {
            var shape = TerunReflectionRos2CustomDtoShapeBuilder.Build(dtoType);
            return TerunGenerationModel.FromMembers(new[]
            {
                CreateMember(shape, dtoType, "State", "/terun/sample_custom_state", rawMemberOrder: 0)
            });
        }

        private static TerunGenerationModel BuildModelWithSharedDtoContracts(Type dtoType)
        {
            var shape = TerunReflectionRos2CustomDtoShapeBuilder.Build(dtoType);
            return TerunGenerationModel.FromMembers(new[]
            {
                CreateMember(shape, dtoType, "NativeInput", "/phase181/native_input", rawMemberOrder: 0),
                CreateMember(shape, dtoType, "NativeOutput", "/phase181/native_output", rawMemberOrder: 1),
                CreateMember(shape, dtoType, "NativeInputWebSocketOutput", "/phase181/native_input_websocket_output", rawMemberOrder: 2)
            });
        }

        private static TerunGenerationMember CreateMember(
            TerunRos2CustomDtoShape shape,
            Type dtoType,
            string memberName,
            string topic,
            int rawMemberOrder)
        {
            return new TerunGenerationMember(
                typeof(CustomInterfaceSampleFixture).Namespace,
                nameof(CustomInterfaceSampleFixture),
                memberName,
                "property",
                dtoType.FullName,
                isValueType: false,
                isArray: false,
                elementTypeName: string.Empty,
                topic: topic,
                hz: 10f,
                schemaName: string.Empty,
                policy: 0,
                tolerance: 0f,
                hostKind: "fixture",
                rawMemberOrder: rawMemberOrder,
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
        }

        private static TerunGenerationModel BuildInvalidModel()
        {
            var invalidShape = new TerunRos2CustomDtoShape(
                "Fixture.Invalid",
                "invalid",
                "InvalidPayload",
                hasPublicParameterlessConstructor: true,
                isSupported: false,
                members: Array.Empty<TerunRos2CustomDtoMemberShape>(),
                diagnostics: new[] { "TERUN606|fixture" });
            var member = new TerunGenerationMember(
                "Fixture",
                "Invalid",
                "State",
                "property",
                "Fixture.Invalid",
                false,
                false,
                string.Empty,
                "/phase181/invalid",
                10f,
                string.Empty,
                0,
                0f,
                "fixture",
                0,
                string.Empty,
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
            return TerunGenerationModel.FromMembers(new[] { member });
        }

        private static IReadOnlyDictionary<string, byte[]> Snapshot(string root)
            => Directory.Exists(root)
                ? Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                    .ToDictionary(
                        path => Path.GetRelativePath(root, path).Replace('\\', '/'),
                        File.ReadAllBytes,
                        StringComparer.Ordinal)
                : new Dictionary<string, byte[]>(StringComparer.Ordinal);

        private static void AssertGoldenEquals(string root, IReadOnlyList<TerunRos2InterfaceRenderedFile> files)
        {
            // Unity may generate importer sidecars for fixture/package files.
            // They are intentionally retained by the writer, but are outside
            // the source-only ROS interface payload rendered by this test.
            var expected = Snapshot(root)
                .Where(pair => !pair.Key.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var actual = files.ToDictionary(
                file => file.RelativePath,
                file => TerunRos2InterfaceDigest.EncodeText(file.Text),
                StringComparer.Ordinal);
            Assert.Equal(expected.Keys.OrderBy(value => value, StringComparer.Ordinal), actual.Keys.OrderBy(value => value, StringComparer.Ordinal));
            foreach (var pair in expected)
                Assert.Equal(pair.Value, actual[pair.Key]);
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

            throw new DirectoryNotFoundException("Could not locate the repository root for the Phase181 golden package.");
        }

        private static void WithTempPackage(Action<string, string> action)
        {
            var root = Path.Combine(
                FindRepoRoot(),
                "build",
                "Tests",
                "Phase181",
                "writer-" + Guid.NewGuid().ToString("N"));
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
    }
}
