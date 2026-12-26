// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Locks generated member access and provider source contributions.

using System;
using System.Linq;
using System.Reflection;
using System.Text;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;
using static Unity.FoxgloveSDK.Tests.TerunTransportProviderTests;

namespace Unity.FoxgloveSDK.Tests
{
    public sealed class TerunTransportGeneratedAccessTests
    {
        [Fact]
        public void GeneratedCoreEmitsStableDirectProviderMemberAccess()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo",
                    "Source",
                    "_value",
                    "field",
                    "System.Int32",
                    "global::System.Int32",
                    true,
                    false,
                    "",
                    "/phase186/value",
                    10f,
                    "Demo.Value",
                    (int)TerunPolicy.FixedRate,
                    0f,
                    "UnitTest",
                    1,
                    "",
                    mode: (int)TerunFlow.PublishAndSubscribe)
            });
            var type = Assert.Single(model.Types);
            var member = Assert.Single(type.Members);
            var stableId = TerunGeneratedMemberIdentity.Build(
                type.DeclaringType,
                member.MemberKind,
                member.MemberName,
                member.Topic,
                member.Mode,
                member.JsonFieldName);
            var fingerprint =
                TerunGeneratedMemberIdentity.Fingerprint(stableId);

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("__TerunRead_value_" + fingerprint, source);
            Assert.Contains("__TerunWrite_value_" + fingerprint, source);
            Assert.Contains(
                "=> __terunCapture_0_0;",
                source);
            Assert.Contains("ITerunGeneratedTransportSource", source);
            Assert.Contains(
                "ITerunGeneratedTransportSource.TerunTransport_MemberCount => 1;",
                source);
            Assert.Contains(
                "ITerunGeneratedTransportSource.TerunTransport_GetMember(int index)",
                source);
            Assert.Contains(
                "new TerunGeneratedMemberAccess<int>",
                source);
            Assert.Contains(
                "\""
                + StringLiteralEmitter.CSharpStringLiteral(stableId)
                + "\"",
                source);
            Assert.Contains(
                "TerunTransport_GetCaptureSequence(int topicIndex)",
                source);
            Assert.DoesNotContain("System.Reflection", source);
            Assert.DoesNotContain("GetField(", source);
            Assert.DoesNotContain("GetProperty(", source);
        }

        [Fact]
        public void GeneratedProviderAccessUsesTheManifestLogicalSchemaFallback()
        {
            var member = new TerunGenerationMember(
                ns: "Demo",
                className: "Source",
                memberName: "_log",
                memberKind: "field",
                rawObservedTypeName: "Foxglove.Log",
                emissionTypeName: "global::Foxglove.Log",
                isValueType: false,
                isArray: false,
                elementTypeName: string.Empty,
                topic: "/phase186/log",
                hz: 10f,
                schemaName: string.Empty,
                policy: (int)TerunPolicy.Change,
                tolerance: 0f,
                hostKind: "UnitTest",
                rawMemberOrder: 0,
                conditionalSymbols: string.Empty,
                mode: (int)TerunFlow.PublishAndSubscribe,
                typeShape: TerunTypeShape.Object(
                    "Foxglove.Log",
                    Array.Empty<TerunTypeField>()),
                generatesWebSocketCodec: true,
                publishTransportIds: new[]
                {
                    FoxgloveWebSocketTransport.Id,
                    "unity2foxglove.ros2bridge"
                },
                subscribeTransportId: "unity2foxglove.ros2bridge");
            var model = TerunGenerationModel.FromMembers(new[] { member });
            var type = Assert.Single(model.Types);
            var manifest = TerunManifestBuilder.Build(
                new[]
                {
                    TerunManifestMember.FromGenerationMember(member)
                },
                manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var contracts = Assert.Single(
                manifest.Sections.Terun.Types).Contracts;

            Assert.All(
                contracts,
                contract => Assert.Equal(
                    "Foxglove.Log",
                    contract.LogicalSchemaName));
            var source = FoxgloveSourceEmitter.EmitClass(type);
            Assert.Matches(
                @"new TerunGeneratedMemberAccess<(?:global::)?Foxglove\.Log>\s*\(\s*""[^""]+"",\s*""/phase186/log"",\s*""Foxglove\.Log"",\s*\(TerunFlow\)3,",
                source);
        }

        [Fact]
        public void PhysicalProviderContributionUsesDeterministicIndependentFile()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                new TerunGenerationMember(
                    "Demo",
                    "Source",
                    "Value",
                    "field",
                    "System.Int32",
                    "global::System.Int32",
                    true,
                    false,
                    "",
                    "/phase186/value",
                    10f,
                    "Demo.Value",
                    (int)TerunPolicy.FixedRate,
                    0f,
                    "UnitTest",
                    1,
                    "")
            });
            var type = Assert.Single(model.Types);
            var contribution = new FakeEmitterContribution();

            var source =
                TerunTransportContributionSource.EmitSourceFile(
                    model,
                    type,
                    contribution);
            var name = TerunTransportContributionSource.SourceName(
                type.Namespace,
                type.ClassName,
                contribution);

            Assert.Equal(
                "Demo_Source_unity2foxglove_example_transport_Terun.g.cs",
                name);
            Assert.Contains("// <auto-generated/>", source);
            Assert.Contains(
                "// Optional transport contribution: unity2foxglove.example",
                source);
            Assert.Contains("#if !UNITY_EDITOR", source);
            Assert.Contains(
                "partial class Source { private const int ProviderMarker = 1; }",
                source);
        }
    }
}
