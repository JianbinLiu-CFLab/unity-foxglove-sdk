// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunDeclarationModelTests
    {
        [Fact]
        public void TerunAttributeDefaultsToPublishFlow()
        {
            var attr = new TerunAttribute("/phase157/default");

            Assert.Equal(TerunFlow.Publish, attr.Mode);
        }

        [Fact]
        public void GenerationMemberConstructorsInferOmittedAndExplicitJsonEncodingPresence()
        {
            var omitted = new[]
            {
                new TerunGenerationMember(
                    ns: "Demo",
                    className: "Defaults",
                    memberName: "_first",
                    memberKind: "field",
                    rawTypeName: "System.Int32",
                    isValueType: true,
                    isArray: false,
                    elementTypeName: "",
                    topic: "/phase184/defaults/first",
                    hz: -1f,
                    schemaName: "",
                    policy: 1,
                    tolerance: 0f,
                    hostKind: "UnitTest",
                    rawMemberOrder: 0,
                    conditionalSymbols: ""),
                new TerunGenerationMember(
                    ns: "Demo",
                    className: "Defaults",
                    memberName: "_second",
                    memberKind: "field",
                    rawObservedTypeName: "System.Int32",
                    emissionTypeName: "int",
                    isValueType: true,
                    isArray: false,
                    elementTypeName: "",
                    topic: "/phase184/defaults/second",
                    hz: -1f,
                    schemaName: "",
                    policy: 1,
                    tolerance: 0f,
                    hostKind: "UnitTest",
                    rawMemberOrder: 1,
                    conditionalSymbols: ""),
                new TerunGenerationMember(
                    ns: "Demo",
                    className: "Defaults",
                    memberName: "_third",
                    memberKind: "field",
                    rawObservedTypeName: "System.Int32",
                    emissionTypeName: "int",
                    canonicalType: "int32",
                    isValueType: true,
                    isArray: false,
                    elementTypeName: "",
                    topic: "/phase184/defaults/third",
                    hz: -1f,
                    schemaName: "",
                    policy: 1,
                    tolerance: 0f,
                    hostKind: "UnitTest",
                    rawMemberOrder: 2,
                    conditionalSymbols: "")
            };
            var explicitJson = new TerunGenerationMember(
                ns: "Demo",
                className: "Defaults",
                memberName: "_json",
                memberKind: "field",
                rawTypeName: "System.Int32",
                isValueType: true,
                isArray: false,
                elementTypeName: "",
                topic: "/phase184/defaults/json",
                hz: -1f,
                schemaName: "",
                policy: 1,
                tolerance: 0f,
                hostKind: "UnitTest",
                rawMemberOrder: 3,
                conditionalSymbols: "",
                encoding: TerunGenerationDescriptorConstants.JsonEncoding);

            Assert.All(omitted, member =>
            {
                Assert.Equal(TerunGenerationDescriptorConstants.InheritEncoding, member.Encoding);
                Assert.Equal(TerunNamedArgumentPresence.None, member.NamedArgumentPresence);
                Assert.False(member.HasNamedArgument(TerunNamedArgumentPresence.Encoding));
            });
            Assert.Equal(TerunGenerationDescriptorConstants.JsonEncoding, explicitJson.Encoding);
            Assert.True(explicitJson.HasNamedArgument(TerunNamedArgumentPresence.Encoding));
            Assert.DoesNotContain(
                TerunGenerationModelValidator.Validate(
                    TerunGenerationModel.FromMembers(omitted.Append(explicitJson).ToArray())),
                diagnostic => diagnostic.Severity == "Error");
        }

        [Fact]
        public void SharedTopicMemberDefaultsAndBlankEncodingToInheritedContract()
        {
            var omitted = new FoxgloveSourceEmitter.TopicMember(
                "_omitted",
                "System.Int32",
                "/phase184/defaults/topic-member-omitted",
                10f,
                "");
            var blank = new FoxgloveSourceEmitter.TopicMember(
                "_blank",
                "System.Int32",
                "/phase184/defaults/topic-member-blank",
                10f,
                "",
                policy: (int)TerunPolicy.FixedRate,
                tolerance: 0f,
                encoding: " ");

            Assert.Equal(TerunGenerationDescriptorConstants.InheritEncoding, omitted.Encoding);
            Assert.Equal(TerunGenerationDescriptorConstants.InheritEncoding, blank.Encoding);
        }



        [Fact]
        public void GeneratedTopicMetadataDistinguishesInheritedAndExplicitPublishRates()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class PublishRates
    {
        [Terun(""/phase184/rate/inherited"")]
        public int Inherited;

        [Terun(""/phase184/rate/explicit"", Hz = 7f)]
        public int Explicit;

        [Terun(""/phase184/rate/mixed"")]
        public int MixedInherited;

        [Terun(""/phase184/rate/mixed"", Hz = 7f)]
        public int MixedExplicit;
    }
}");
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .Single(text => text.Contains("partial class PublishRates", StringComparison.Ordinal));
            var topicLines = generated
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.Contains("new FoxgloveLogTopicInfo", StringComparison.Ordinal))
                .ToArray();
            var inherited = topicLines.Single(line =>
                line.Contains("\"/phase184/rate/inherited\"", StringComparison.Ordinal));
            var explicitRate = topicLines.Single(line =>
                line.Contains("\"/phase184/rate/explicit\"", StringComparison.Ordinal));
            var mixedRate = topicLines.Single(line =>
                line.Contains("\"/phase184/rate/mixed\"", StringComparison.Ordinal));

            Assert.Contains("hasExplicitHz: false", inherited, StringComparison.Ordinal);
            Assert.DoesNotContain("hasExplicitHz: false", explicitRate, StringComparison.Ordinal);
            Assert.Contains(", 7f,", mixedRate, StringComparison.Ordinal);
            Assert.DoesNotContain("hasExplicitHz: false", mixedRate, StringComparison.Ordinal);
        }

        [Fact]
        public void FreshDeclarationEnumsExposeOnlyNewNonZeroFlowAndPolicyValues()
        {
            var assembly = typeof(TerunAttribute).Assembly;
            var flowType = assembly.GetType("Terun.TerunFlow");
            var policyType = assembly.GetType("Terun.TerunPolicy");

            Assert.NotNull(flowType);
            Assert.NotNull(policyType);
            Assert.True(flowType.IsEnum);
            Assert.True(policyType.IsEnum);
            Assert.Equal(
                new[] { "Publish", "Subscribe", "PublishAndSubscribe" },
                Enum.GetNames(flowType));
            Assert.Equal(
                new[] { "FixedRate", "Change", "Trigger" },
                Enum.GetNames(policyType));
            Assert.Equal(1, Convert.ToInt32(Enum.Parse(flowType, "Publish")));
            Assert.Equal(2, Convert.ToInt32(Enum.Parse(flowType, "Subscribe")));
            Assert.Equal(3, Convert.ToInt32(Enum.Parse(flowType, "PublishAndSubscribe")));
            Assert.Equal(1, Convert.ToInt32(Enum.Parse(policyType, "FixedRate")));
            Assert.Equal(2, Convert.ToInt32(Enum.Parse(policyType, "Change")));
            Assert.Equal(4, Convert.ToInt32(Enum.Parse(policyType, "Trigger")));
        }

        [Fact]
        public void InvalidPolicyDiagnosticNamesTheSupportedPolicies()
        {
            var message = Diags.InvalidPolicy.MessageFormat.ToString();

            Assert.Contains("FixedRate", message, StringComparison.Ordinal);
            Assert.Contains("Change", message, StringComparison.Ordinal);
            Assert.Contains("Trigger", message, StringComparison.Ordinal);
            Assert.DoesNotContain("ChangeOrInterval", message, StringComparison.Ordinal);
            Assert.DoesNotContain("between 0 and 3", message, StringComparison.Ordinal);
        }

        [Fact]
        public void ShortSchedulingDeclarationGrammarCompiles()
        {
            var output = CreateCompilation(@"
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunFlow;
using static Terun.TerunPolicy;

namespace Demo
{
    public partial class SchedulingGrammar
    {
        private bool TelemetryEnabled => true;

        [Terun(""/phase184/change"", Policy = Change, Hz = 10f,
            Tolerance = 0.01f, OnlyIf = nameof(TelemetryEnabled))]
        private float _changed;

        [Terun(""/phase184/subscribe"", Mode = Subscribe, Hz = 20f,
            OnlyIf = nameof(TelemetryEnabled))]
        private int _subscribed;
    }
}");

            Assert.DoesNotContain(
                output.GetDiagnostics(),
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }

        [Fact]
        public void StaticImportDeclarationGrammarCompilesAllFlowsAndFixedRatePolicy()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunFlow;
using static Terun.TerunPolicy;

namespace Demo
{
    public partial class DeclarationGrammar
    {
        [Terun(""/phase183/default"")]
        private float _defaultValue;

        [Terun(""/phase183/publish"", Mode = Publish, Policy = FixedRate)]
        private float _publishedValue;

        [Terun(""/phase183/subscribe"", Mode = Subscribe, Policy = FixedRate)]
        private float _subscribedValue;

        [Terun(""/phase183/full-duplex"", Mode = PublishAndSubscribe,
            Policy = FixedRate, Encoding = TerunEncoding.Protobuf)]
        private float _sharedValue;
    }
}");

            Assert.DoesNotContain(result.Diagnostics, diagnostic =>
                diagnostic.Severity == DiagnosticSeverity.Error);
            var generated = string.Join(
                Environment.NewLine,
                result.GeneratedTrees.Select(tree => tree.GetText().ToString()));
            Assert.Contains("/phase183/publish", generated, StringComparison.Ordinal);
            Assert.Contains("/phase183/subscribe", generated, StringComparison.Ordinal);
            Assert.Contains("/phase183/full-duplex", generated, StringComparison.Ordinal);
        }

        [Fact]
        public void ChangeWithoutHzPublishesAndAppliesOnlyFreshSemanticChanges()
        {
            Assert.True(TerunUpdatePolicy.ShouldPublish(
                TerunPolicy.Change, 1d, false, false, 0d, 0d));
            Assert.False(TerunUpdatePolicy.ShouldPublish(
                TerunPolicy.Change, 2d, true, false, 1d, 0d));

            Assert.True(TerunUpdatePolicy.ShouldApply(
                TerunPolicy.Change, true, false, false, 3d, 0d, 0d));
            Assert.False(TerunUpdatePolicy.ShouldApply(
                TerunPolicy.Change, true, true, false, 3d, 1d, 0d));
            Assert.False(TerunUpdatePolicy.ShouldApply(
                TerunPolicy.Change, false, true, true, 3d, 1d, 0d));
        }

        [Fact]
        public void ChangeWithHzProvidesPublishHeartbeatAndFreshDuplicateRefresh()
        {
            Assert.True(TerunUpdatePolicy.ShouldPublish(
                TerunPolicy.Change, 3d, true, false, 1d, 2d));
            Assert.True(TerunUpdatePolicy.ShouldApply(
                TerunPolicy.Change, true, true, false, 3d, 1d, 2d));
            Assert.False(TerunUpdatePolicy.ShouldApply(
                TerunPolicy.Change, false, true, false, 4d, 1d, 2d));
        }

        [Fact]
        public void FixedRateAndTriggerRetainDirectionIndependentDecisions()
        {
            Assert.False(TerunUpdatePolicy.ShouldApply(
                TerunPolicy.FixedRate, false, true, false, 3d, 1d, 0d));
            Assert.True(TerunUpdatePolicy.ShouldApply(
                TerunPolicy.FixedRate, true, true, false, 3d, 1d, 0d));
            Assert.False(TerunUpdatePolicy.ShouldApply(
                TerunPolicy.Trigger, true, false, true, 1d, 0d, 0d));
        }

        [Fact]
        public void UpdatePolicyFailsClosedForUnknownPolicyAndNonFiniteClock()
        {
            Assert.False(TerunUpdatePolicy.ShouldPublish(
                (TerunPolicy)0, 1d, false, true, 0d, 0d));
            Assert.False(TerunUpdatePolicy.ShouldApply(
                (TerunPolicy)99, true, false, true, 1d, 0d, 0d));
            Assert.False(TerunUpdatePolicy.ShouldPublish(
                TerunPolicy.FixedRate, double.NaN, false, true, 0d, 0d));
            Assert.False(TerunUpdatePolicy.ShouldApply(
                TerunPolicy.FixedRate, true, false, true, double.PositiveInfinity, 0d, 0d));
        }

        [Fact]
        public void TerunEncodingMembersAndValuesRemainStable()
        {
            var values = Enum.GetValues(typeof(TerunEncoding))
                .Cast<TerunEncoding>()
                .ToArray();

            Assert.Equal(
                new[]
                {
                    TerunEncoding.Protobuf,
                    TerunEncoding.JSON,
                    (TerunEncoding)3
                },
                values);
            Assert.Equal(0, (int)(TerunEncoding)0);
            Assert.Equal(1, (int)TerunEncoding.Protobuf);
            Assert.Equal(2, (int)TerunEncoding.JSON);
            Assert.Equal(3, (int)(TerunEncoding)3);
        }

    }
}
