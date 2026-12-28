// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Unity.FoxgloveSDK.SourceGenerators;
using System.Text;
using System.Threading.Tasks;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunTopicSinkRouterTests
    {
        [Theory]
        [InlineData("json")]
        [InlineData("msgpack")]
        public void ConveniencePublishUsesTheRegisteredContractEncoding(string encoding)
        {
            using var router = new TerunTopicSinkRouter();
            var sink = new RecordingSink("probe", new List<string>());
            router.AddSink(sink);
            var contract = new TerunTopicContract("/sample", "Value", encoding, "", "",
                TerunTopicVisibility.Exported, TerunTopicWriterPolicy.SingleWriter);
            var payload = encoding == "msgpack" ? new byte[] { 0x81, 0xa1, 0x76, 0x01 }
                : Encoding.UTF8.GetBytes("{\"v\":1}");
            Assert.True(router.Register(contract));
            router.Publish(contract, 13, payload, "source");
            Assert.Equal(encoding, Assert.Single(sink.PublishedContracts).Encoding);
            Assert.Same(Assert.Single(sink.Registered), Assert.Single(sink.PublishedContracts));
            Assert.Equal(payload, Assert.Single(sink.Published).Payload);
        }
    }

    public sealed partial class TerunInboundTests
    {
        [Theory]
        [InlineData("::1")]
        [InlineData("0:0:0:0:0:0:0:1")]
        [InlineData("127.0.0.2")]
        [InlineData("localhost")]
        [InlineData("0.0.0.0")]
        public void InboundLoopbackPolicyMatchesListenerAddress(string host)
        {
            var local = IPAddress.IsLoopback(TransportHostResolver.ResolveBindAddress(host));
            Assert.Equal(local, TerunInboundAuthorization.IsAuthorized(true, host, false, "", "", out _));
        }

        [Fact]
        public void MalformedListenerAddressDoesNotReceiveLoopbackPolicy()
        {
            Assert.Throws<FormatException>(() => TransportHostResolver.ResolveBindAddress("127.invalid"));
            Assert.False(TerunInboundAuthorization.IsLoopbackHost("127.invalid"));
        }

        [Fact]
        public async Task ReentrantRegisterDuringInitializationUsesOuterRegistration()
        {
            var router = new TerunInputRouter();
            var source = new ReentrantStreamInput();
            source.OnAcquire = () => router.Register(source);
            await Task.Run(() => router.Register(source)).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1, source.Acquires);
            Assert.Equal(1, router.Dispatch("/loop", Array.Empty<byte>(), "json", 1).StagedCount);
            router.Unregister(source);
            Assert.Equal(1, source.Clears);
        }

        [Fact]
        public async Task ReentrantUnregisterDuringStagingDefersReleaseUntilCallbackReturns()
        {
            var router = new TerunInputRouter();
            var source = new ReentrantStreamInput();
            router.Register(source);
            source.OnStage = () =>
            {
                router.Unregister(source);
                Assert.Equal(0, source.Clears);
                Assert.Equal(0, router.Dispatch("/loop", Array.Empty<byte>(), "json", 2).StagedCount);
            };
            var result = await Task.Run(() => router.Dispatch("/loop", Array.Empty<byte>(), "json", 1))
                .WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1, result.StagedCount);
            router.Unregister(source);
            Assert.Equal(1, source.Clears);
            Assert.Equal(TerunInputDispatchStatus.UnknownTopic,
                router.Dispatch("/loop", Array.Empty<byte>(), "json", 3).Status);
        }

        [Fact]
        public void FlushDefersSelfUnregisterUntilApplyReturns()
        {
            var router = new TerunInputRouter();
            var source = new ReentrantStreamInput();
            var clearsDuringFlush = -1;
            source.OnFlush = () =>
            {
                router.Unregister(source);
                clearsDuringFlush = source.Clears;
            };
            router.Register(source);
            Assert.Equal(1, router.Flush(0, 1));
            Assert.Equal(0, clearsDuringFlush);
            Assert.Equal(1, source.Clears);
            Assert.Equal(0, router.Flush(1, 1));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FlushSkipsRetiredSnapshotEntry(bool registerAgain)
        {
            var router = new TerunInputRouter();
            var first = new ReentrantStreamInput();
            var next = new ReentrantStreamInput();
            var calls = 0;
            next.OnFlush = () => calls++;
            first.OnFlush = () =>
            {
                first.OnFlush = null;
                router.Unregister(next);
                if (registerAgain)
                    router.Register(next);
            };
            router.Register(first);
            router.Register(next);
            router.Flush(0, 1);
            Assert.Equal(0, calls);
            router.Flush(1, 1);
            Assert.Equal(registerAgain ? 1 : 0, calls);
            router.Unregister(first);
            router.Unregister(next);
        }

        [Fact]
        public void GeneratedStreamReportsOnlyValuesActuallyStaged()
        {
            var compilation = CSharpCompilation.Create(
                "StreamAdmission_" + Guid.NewGuid().ToString("N"),
                new[] { CSharpSyntaxTree.ParseText(@"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}
public partial class Receiver
{
    [Terun(""/stream"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.JSON)]
    public TerunStream<int> Values = new TerunStream<int>();
    [Terun(""/reading"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.JSON)]
    public int Reading;
}") }, DynamicCompilationReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            using var image = new MemoryStream();
            var emit = output.Emit(image);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            image.Position = 0;
            var type = AssemblyLoadContext.Default.LoadFromStream(image).GetType("Receiver", true);
            var input = (IFoxgloveInputSource)Activator.CreateInstance(type);
            long ticks = 0;
            using var stream = new TerunStream<int>(
                new TerunStreamOptions(1, 1, 1, TerunStreamOverflowPolicy.DropNewest), () => ticks, 1);
            type.GetField("Values").SetValue(input, stream);
            var router = new TerunInputRouter();
            router.Register(input);
            TerunInputDispatchResult Stage(string json)
                => router.Dispatch("/stream", Encoding.UTF8.GetBytes(json), "json", ticks);

            Assert.Equal(1, Stage("{\"Values\":7}").StagedCount);
            Assert.Equal(0, Stage("{\"Values\":8}").StagedCount);
            Assert.Equal(1, stream.Stats.RateDropped);
            ticks++;
            Assert.Equal(0, Stage("{\"Values\":9}").StagedCount);
            Assert.Equal(1, stream.Stats.DroppedNewest);
            ticks++;
            Assert.Equal(0, Stage("invalid").StagedCount);
            var applied = new List<int>();
            Assert.Equal(1, stream.Drain(value => applied.Add(value)));
            Assert.Equal(new[] { 7 }, applied);
            int releases = 0;
            Assert.False(stream.TryEnqueueOwnedAfterAdmission(10, _ => releases++));
            Assert.Equal(1, releases);

            var reading = type.GetField("Reading");
            Assert.Equal(1, router.Dispatch("/reading", Encoding.UTF8.GetBytes("{\"Reading\":4}"), "json", 3).StagedCount);
            router.Unregister(input);
            router.Register(input);
            router.Flush(4, 10);
            Assert.Equal(0, reading.GetValue(input));
            Assert.Equal(1, router.Dispatch("/reading", Encoding.UTF8.GetBytes("{\"Reading\":8}"), "json", 5).StagedCount);
            router.Flush(5, 10);
            Assert.Equal(8, reading.GetValue(input));
            router.Unregister(input);
        }

        private sealed class ReentrantStreamInput : IFoxgloveInputSource, IFoxgloveOwnedInputSource
        {
            public Action OnAcquire;
            public Action OnStage;
            public Action OnFlush;
            public int Acquires;
            public int Clears;
            public int FoxgloveInput_TopicCount => 1;
            public FoxgloveInputTopicInfo FoxgloveInput_GetTopic(int index) =>
                InputTopic("/loop", TerunEncoding.JSON, isStream: true);
            public bool FoxgloveInput_TryAcquireOwned(int index, out string error)
            {
                Acquires++;
                OnAcquire?.Invoke();
                error = string.Empty;
                return true;
            }
            public bool FoxgloveInput_TryStage(int index, byte[] payload, string encoding, out string error)
            {
                OnStage?.Invoke();
                error = string.Empty;
                return true;
            }
            public int FoxgloveInput_Flush(double nowSeconds, int inheritedSubscribeRateHz)
            {
                OnFlush?.Invoke();
                return 1;
            }
            public void FoxgloveInput_ClearOwned(int index) => Clears++;
        }
    }
}
