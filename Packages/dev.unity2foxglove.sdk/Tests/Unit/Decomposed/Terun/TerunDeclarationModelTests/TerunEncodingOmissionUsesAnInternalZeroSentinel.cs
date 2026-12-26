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
        public void TerunEncodingOmissionUsesAnInternalZeroSentinel()
        {
            var assembly = typeof(TerunAttribute).Assembly;
            var encodingType = assembly.GetType("Terun.TerunEncoding");

            Assert.NotNull(encodingType);
            Assert.True(encodingType.IsEnum);
            var regularEncoding = typeof(TerunAttribute).GetProperty("Encoding");
            var regularFieldNumber = typeof(TerunAttribute).GetProperty("ProtobufFieldNumber");
            var aggregateEncoding = typeof(TerunMessageAttribute).GetProperty("Encoding");
            var aggregateFieldNumber = typeof(TerunFieldAttribute).GetProperty("ProtobufFieldNumber");

            Assert.NotNull(regularEncoding);
            Assert.NotNull(regularFieldNumber);
            Assert.NotNull(aggregateEncoding);
            Assert.NotNull(aggregateFieldNumber);
            Assert.DoesNotContain("Inherit", Enum.GetNames(encodingType));
            Assert.Equal((TerunEncoding)0, regularEncoding.GetValue(new TerunAttribute("/phase175/regular")));
            Assert.Equal(0, regularFieldNumber.GetValue(new TerunAttribute("/phase175/regular")));
            Assert.Equal((TerunEncoding)0, aggregateEncoding.GetValue(new TerunMessageAttribute("/phase175/aggregate")));
            Assert.Equal(0, aggregateFieldNumber.GetValue(new TerunFieldAttribute()));
        }















        [Fact]
        public void SubscribeMembersStayOutOfGeneratedPublishDispatch()
        {
            var type = new TerunGenerationType(
                "Demo",
                "CommandInput",
                new[]
                {
                    new TerunGenerationMember(
                        "Demo", "CommandInput", "_status", "field", "System.String",
                        true, false, "", "/phase157/status", 10f, "",
                        0, 0f, "UnitTest", 0, ""),
                    new TerunGenerationMember(
                        "Demo", "CommandInput", "_incomingVelocity", "field", "UnityEngine.Vector3",
                        true, false, "", "/phase157/cmd_vel", 10f, "",
                        0, 0f, "UnitTest", 1, "",
                        mode: (int)TerunFlow.Subscribe)
                });

            var source = FoxgloveSourceEmitter.EmitClass(type);

            Assert.Contains("FoxgloveLog_TopicCount => 1", source, StringComparison.Ordinal);
            Assert.Contains("/phase157/status", source, StringComparison.Ordinal);
            Assert.Contains("FoxgloveInputTopicInfo(\"/phase157/cmd_vel\"", source, StringComparison.Ordinal);
            Assert.DoesNotContain("mgr.PublishJson(\"/phase157/cmd_vel\"", source, StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorLowersSubscribeModeWithoutPublishingTopic()
        {
            var source = @"
using UnityEngine;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class CommandInput
    {
        [Terun(""/phase157/status"")]
        private string _status;

        [Terun(""/phase157/cmd_vel"", Mode = TerunFlow.Subscribe)]
        private Vector3 _incomingVelocity;
    }
}";
            var extracted = ExtractRoslynMemberData(
                source,
                "_incomingVelocity");
            var topic = Assert.Single(extracted.Topics);
            Assert.Null(topic.SubscribeTransportId);
            Assert.True(
                topic.GeneratesWebSocketCodec(topic.Mode));

            var result = RunGenerator(source);
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .SingleOrDefault(text => text.Contains("partial class CommandInput", StringComparison.Ordinal));

            Assert.True(
                generated != null,
                "Expected CommandInput generated source. Diagnostics: " +
                string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.ToString())));
            Assert.Contains("/phase157/status", generated, StringComparison.Ordinal);
            Assert.Contains("FoxgloveInputTopicInfo(\"/phase157/cmd_vel\"", generated, StringComparison.Ordinal);
            Assert.DoesNotContain("mgr.PublishJson(\"/phase157/cmd_vel\"", generated, StringComparison.Ordinal);
            Assert.DoesNotContain("router.Publish(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(1)", generated, StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorEmitsTypedSubscribeAssignment()
        {
            var source = @"
using UnityEngine;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class CommandInput
    {
        [Terun(""/phase157/cmd_vel"", Mode = TerunFlow.Subscribe)]
        private Vector3 _incomingVelocity;
    }
}";
            var result = RunGenerator(source);
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .Single(text => text.Contains("partial class CommandInput", StringComparison.Ordinal));

            Assert.Contains("partial class CommandInput : IFoxgloveInputSource", generated, StringComparison.Ordinal);
            Assert.Contains("int IFoxgloveInputSource.FoxgloveInput_TopicCount => 1", generated, StringComparison.Ordinal);
            Assert.Contains(
                "new FoxgloveInputTopicInfo(/phase157/cmd_vel",
                generated.Replace("\"", string.Empty, StringComparison.Ordinal),
                StringComparison.Ordinal);
            Assert.Contains("policy: TerunPolicy.FixedRate", generated, StringComparison.Ordinal);
            Assert.Contains("hasExplicitHz: false", generated, StringComparison.Ordinal);
            Assert.Contains("string.Equals(encoding, \"protobuf\", global::System.StringComparison.OrdinalIgnoreCase)", generated, StringComparison.Ordinal);
            Assert.Contains("TerunInboundJson.TryRead(payload, \"incomingVelocity\", out global::UnityEngine.Vector3 __value", generated, StringComparison.Ordinal);
            Assert.Contains("TerunInboundProtobuf.TryRead", generated, StringComparison.Ordinal);
            Assert.Contains("__terunInputPending_0 = __value", generated, StringComparison.Ordinal);
            Assert.Contains("this._incomingVelocity = __terunInputPending_0", generated, StringComparison.Ordinal);
            Assert.Contains("IFoxgloveInputSource.FoxgloveInput_Flush", generated, StringComparison.Ordinal);
            Assert.DoesNotContain("IFoxgloveLogSource", generated, StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorEmitsPublishAndSubscribeOnBothSurfaces()
        {
            var source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class SharedState
    {
        [Terun(""/phase157/state"", Mode = TerunFlow.PublishAndSubscribe, Encoding = TerunEncoding.Protobuf)]
        private string _state;
    }
}";
            var result = RunGenerator(source);
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .Single(text => text.Contains("partial class SharedState", StringComparison.Ordinal));

            Assert.Contains("IFoxgloveLogSource", generated, StringComparison.Ordinal);
            Assert.Contains("IFoxgloveInputSource", generated, StringComparison.Ordinal);
            Assert.Contains("__terunInputPending_0 = __value", generated, StringComparison.Ordinal);
            Assert.Contains("this._state = __terunInputPending_0", generated, StringComparison.Ordinal);
            Assert.Contains("__TerunMarkRemoteApplied_0();", generated, StringComparison.Ordinal);
            Assert.Contains("if (!__terunRemoteOwned_0) return true;", generated, StringComparison.Ordinal);
            Assert.Contains("if (__remoteUnchanged) return false;", generated, StringComparison.Ordinal);
        }



        [Fact]
        public void TriggerMethodsAreDirectionSpecificAndExposeBulkOperations()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunFlow;
using static Terun.TerunPolicy;

namespace Demo
{
    public partial class DirectionalTriggers
    {
        [Terun(""/phase184/publish"", Policy = Trigger)]
        private int _outbound;

        [Terun(""/phase184/subscribe"", Mode = Subscribe, Policy = Trigger)]
        private int _inbound;

        [Terun(""/phase184/full-duplex"", Mode = PublishAndSubscribe,
            Policy = Trigger, Encoding = TerunEncoding.Protobuf)]
        private int _shared;
    }
}");
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .Single(text => text.Contains("partial class DirectionalTriggers", StringComparison.Ordinal));
            var methods = CSharpSyntaxTree.ParseText(generated)
                .GetRoot()
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .ToArray();

            AssertGeneratedBooleanMethod(methods, "Terun_Publish_outbound");
            Assert.DoesNotContain(methods, method =>
                method.Identifier.ValueText == "Terun_Apply_outbound");
            AssertGeneratedBooleanMethod(methods, "Terun_Apply_inbound");
            Assert.DoesNotContain(methods, method =>
                method.Identifier.ValueText == "Terun_Publish_inbound");
            AssertGeneratedBooleanMethod(methods, "Terun_Publish_shared");
            AssertGeneratedBooleanMethod(methods, "Terun_Apply_shared");
            AssertGeneratedBooleanMethod(methods, "Terun_PublishAll");
            AssertGeneratedBooleanMethod(methods, "Terun_ApplyAll");
            Assert.DoesNotContain(methods, method =>
                method.Identifier.ValueText.StartsWith("Terun_Trigger_", StringComparison.Ordinal));
            Assert.DoesNotContain(methods, method =>
                method.Identifier.ValueText == "Terun_TriggerAll");
        }

        [Fact]
        public void RoslynGeneratorReadsTerunFlowFromSemanticConstant()
        {
            var source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class CommandInput
    {
        private const TerunFlow Inbound = TerunFlow.Subscribe;

        [Terun(""/phase157/cmd_vel"", Mode = Inbound)]
            private float _incomingVelocity;
    }
}";
            var result = RunGenerator(source);
            Assert.DoesNotContain(
                result.Diagnostics,
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .SingleOrDefault(text => text.Contains("partial class CommandInput", StringComparison.Ordinal));

            Assert.True(
                generated != null,
                "Expected CommandInput generated source. Diagnostics: " +
                string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.ToString())));
            Assert.Contains("FoxgloveInputTopicInfo(\"/phase157/cmd_vel\"", generated, StringComparison.Ordinal);
            Assert.DoesNotContain("mgr.PublishJson(\"/phase157/cmd_vel\"", generated, StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorEmitsPrimitiveInboundAssignmentsWithValidTypeName()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class CommandInput
    {
        [Terun(""/phase157/target-speed"", Mode = TerunFlow.Subscribe)]
        private float requestedTargetSpeed;
    }
}");
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .Single(text => text.Contains("partial class CommandInput", StringComparison.Ordinal));

            Assert.Contains("TerunInboundJson.TryRead(payload, \"requestedTargetSpeed\", out float __value", generated, StringComparison.Ordinal);
            Assert.DoesNotContain("out global::float __value", generated, StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorScopesInboundAssignmentLocalsPerTopic()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class CommandInput
    {
        [Terun(""/phase157/shared-state"", Mode = TerunFlow.PublishAndSubscribe, Encoding = TerunEncoding.JSON)]
        private float sharedState;

        [Terun(""/phase157/target-speed"", Mode = TerunFlow.Subscribe)]
        private float requestedTargetSpeed;
    }
}");
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString().Replace("\r\n", "\n", StringComparison.Ordinal))
                .Single(text => text.Contains("partial class CommandInput", StringComparison.Ordinal));

            Assert.Contains("case 0:\n                    {", generated, StringComparison.Ordinal);
            Assert.Contains("case 1:\n                    {", generated, StringComparison.Ordinal);
            Assert.Contains("TerunInboundJson.TryRead(payload, \"requestedTargetSpeed\", out float __value", generated, StringComparison.Ordinal);
            Assert.Contains("TerunInboundJson.TryRead(payload, \"sharedState\", out float __value", generated, StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorAllowsBidirectionalDirectionalProfileEncodings()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class SharedState
    {
        [Terun(""/phase176/ambiguous-state"", Mode = TerunFlow.PublishAndSubscribe)]
        private float sharedState;
    }
}");

            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == "TERUN401");
            Assert.DoesNotContain(
                result.Diagnostics,
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            var descriptor = result.Results
                .Single()
                .GeneratedSources
                .Single(source => source.HintName == "TerunGeneratedDescriptorInfo.g.cs")
                .SourceText
                .ToString();
            Assert.Contains("\\\"encoding\\\":\\\"inherit\\\"", descriptor, StringComparison.Ordinal);
        }

    }
}
