// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Phase185-D full-duplex MessagePack integration coverage.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Schemas.MsgPack;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed class TerunMessagePackDuplexTests
    {
        [Fact]
        [Trait("Phase", "185-D")]
        public void GeneratedMessagePackDuplexUsesExistingOriginSuppressionSurface()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "Value",
                "System.Int32",
                "/phase185/duplex",
                10f,
                string.Empty,
                policy: (int)TerunPolicy.Change,
                tolerance: 0f,
                mode: (int)TerunFlow.PublishAndSubscribe,
                canonicalType: "int32",
                encoding:
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                typeShape: TerunTypeShape.Canonical("int32"),
                subscribeTransportId:
                    FoxgloveWebSocketTransport.Id,
                namedArgumentPresence:
                    TerunNamedArgumentPresence.SubscribeTransportId
                    | TerunNamedArgumentPresence.Encoding);

            var generated = FoxgloveSourceEmitter.EmitClass(
                "Demo",
                "MessagePackDuplex",
                new[] { member });

            Assert.Contains(
                "IFoxglovePublishOriginSource",
                generated,
                StringComparison.Ordinal);
            Assert.Contains(
                "ITerunRemoteOwnershipSource",
                generated,
                StringComparison.Ordinal);
            Assert.Contains(
                "TerunOrigin_TryGetRemoteApplied",
                generated,
                StringComparison.Ordinal);
            Assert.Contains(
                "__TerunMarkRemoteApplied_0();",
                generated,
                StringComparison.Ordinal);
            Assert.Contains(
                "if (explicitTrigger) return true;",
                generated,
                StringComparison.Ordinal);
            Assert.Contains(
                "case 0: return __TerunCanPublishOrigin_0();",
                generated,
                StringComparison.Ordinal);
            Assert.Contains(
                "if (!__terunRemoteOwned_0) return true;",
                generated,
                StringComparison.Ordinal);
        }

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
        [Fact]
        [Trait("Phase", "185-D")]
        public void RemoteMessagePackApplyDoesNotMirrorButLaterLocalMutationPublishesOnce()
        {
            var compilation = CSharpCompilation.Create(
                "Phase185MessagePackDuplex_" + Guid.NewGuid().ToString("N"),
                new[]
                {
                    CSharpSyntaxTree.ParseText(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    public partial class MessagePackDuplex
    {
        [Terun(""/phase185/duplex"", Mode = TerunFlow.PublishAndSubscribe,
            Encoding = TerunEncoding.MessagePack, Policy = TerunPolicy.Change,
            Hz = 10f)]
        public int Value;
    }
}")
                },
                DynamicCompilationReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver =
                CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver.RunGeneratorsAndUpdateCompilation(
                compilation,
                out var output,
                out _);
            using var image = new MemoryStream();
            var emit = output.Emit(image);

            Assert.True(
                emit.Success,
                "Generated MessagePack duplex fixture failed to compile: "
                + string.Join(
                    "; ",
                    emit.Diagnostics.Select(diagnostic => diagnostic.ToString())));

            image.Position = 0;
            var assembly = AssemblyLoadContext.Default.LoadFromStream(image);
            var receiverType = assembly.GetType(
                "Demo.MessagePackDuplex",
                throwOnError: true);
            var receiver = Activator.CreateInstance(receiverType);
            var input = Assert.IsAssignableFrom<IFoxgloveInputSource>(receiver);
            var transactional =
                Assert.IsAssignableFrom<IFoxgloveTransactionalInputSource>(
                    receiver);
            var policy = Assert.IsAssignableFrom<IFoxgloveLogPolicySource>(
                receiver);
            var origin = Assert.IsAssignableFrom<IFoxglovePublishOriginSource>(
                receiver);
            var remote = Assert.IsAssignableFrom<ITerunRemoteOwnershipSource>(
                receiver);
            var value = receiverType.GetField("Value");
            Assert.NotNull(value);

            value.SetValue(receiver, 1);
            Assert.False(remote.TerunOrigin_TryGetRemoteApplied(
                0,
                out _,
                out _));
            remote.TerunOrigin_MarkRemoteApplied(
                0,
                "unity2foxglove.ros2bridge",
                generation: 17);
            Assert.True(remote.TerunOrigin_TryGetRemoteApplied(
                0,
                out var remoteTransport,
                out var remoteGeneration));
            Assert.Equal(
                "unity2foxglove.ros2bridge",
                remoteTransport);
            Assert.Equal(17UL, remoteGeneration);
            remote.TerunOrigin_ClearRemoteApplied(
                0,
                "unity2foxglove.ros2bridge",
                generation: 16);
            Assert.True(remote.TerunOrigin_TryGetRemoteApplied(
                0,
                out _,
                out _));
            remote.TerunOrigin_ClearRemoteApplied(
                0,
                "unity2foxglove.r2fu",
                generation: 17);
            Assert.True(remote.TerunOrigin_TryGetRemoteApplied(
                0,
                out _,
                out _));
            remote.TerunOrigin_ClearRemoteApplied(
                0,
                "unity2foxglove.ros2bridge",
                generation: 17);
            Assert.False(remote.TerunOrigin_TryGetRemoteApplied(
                0,
                out _,
                out _));
            Assert.True(origin.FoxgloveLog_CanPublishOrigin(
                0,
                explicitTrigger: false));
            Assert.True(policy.FoxgloveLog_ShouldPublish(0, 0d));
            policy.FoxgloveLog_MarkPublished(0, 0d);

            Assert.True(
                transactional.FoxgloveInput_TryStageTransaction(
                    0,
                    Payload(4),
                    FoxgloveMsgPackReadLimits.ForPayloadBytes(1024),
                    out var error),
                error);
            Assert.Equal(1, input.FoxgloveInput_Flush(0.01d, 60));
            Assert.Equal(4, value.GetValue(receiver));
            Assert.True(remote.TerunOrigin_TryGetRemoteApplied(
                0,
                out remoteTransport,
                out remoteGeneration));
            Assert.Empty(remoteTransport);
            Assert.Equal(0UL, remoteGeneration);

            Assert.False(origin.FoxgloveLog_CanPublishOrigin(
                0,
                explicitTrigger: false));
            Assert.False(origin.FoxgloveLog_CanPublishOrigin(
                0,
                explicitTrigger: false));

            value.SetValue(receiver, 5);
            Assert.True(origin.FoxgloveLog_CanPublishOrigin(
                0,
                explicitTrigger: false));
            Assert.False(remote.TerunOrigin_TryGetRemoteApplied(
                0,
                out _,
                out _));
            Assert.True(policy.FoxgloveLog_ShouldPublish(0, 0.02d));
            policy.FoxgloveLog_MarkPublished(0, 0.02d);
            Assert.False(policy.FoxgloveLog_ShouldPublish(0, 0.03d));
        }
#endif

        private static byte[] Payload(int value)
        {
            using var writer = new FoxgloveMsgPackWriter();
            writer.WriteMapHeader(1);
            writer.WriteString("Value");
            writer.WriteInt32(value);
            return writer.ToArray();
        }

        private static MetadataReference[] DynamicCompilationReferences()
        {
            var locations = ((string)AppContext.GetData(
                                 "TRUSTED_PLATFORM_ASSEMBLIES")
                             ?? string.Empty)
                .Split(Path.PathSeparator)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Append(typeof(TerunEncoding).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            return locations
                .Select(path => MetadataReference.CreateFromFile(path))
                .ToArray();
        }
    }
}
