// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 171 remote gateway native binding boundary checks.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Phase", "171")]
    [Trait("Domain", "Architecture")]
    public sealed partial class RemoteGatewayBindingShapeTests
    {
        private const string RuntimeRoot = "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime";

        [Fact]
        public void QosProfileDeclaresExactlyOneByteReliabilityField()
        {
            var source = Text(RuntimeRoot + "/Native/RemoteGatewayNativeMethods.cs");
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var qos = root.DescendantNodes()
                .OfType<StructDeclarationSyntax>()
                .Single(node => node.Identifier.ValueText == "FoxgloveQosProfile");

            var fields = qos.Members.OfType<FieldDeclarationSyntax>().ToArray();
            Assert.Single(fields);
            Assert.Equal("FoxgloveReliability", fields[0].Declaration.Type.ToString());
            Assert.Equal("Reliability", fields[0].Declaration.Variables.Single().Identifier.ValueText);

            var reliability = root.DescendantNodes()
                .OfType<EnumDeclarationSyntax>()
                .Single(node => node.Identifier.ValueText == "FoxgloveReliability");
            Assert.Equal("byte", reliability.BaseList.Types.Single().Type.ToString());
        }

        [Fact]
        public void ManagedGatewayLayoutsMatchExpectedX64Snapshot()
        {
            Assert.Equal(8, IntPtr.Size);

            var compilation = CreateRuntimeCompilation("RemoteGatewayLayoutProbe");
            using var image = new MemoryStream();
            var emit = compilation.Emit(image);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            image.Position = 0;
            var assembly = AssemblyLoadContext.Default.LoadFromStream(image);
            var native = assembly.GetType(
                "Unity.FoxgloveSDK.RemoteGateway.Native.RemoteGatewayNativeMethods",
                throwOnError: true)!;
            var qos = native.GetNestedType("FoxgloveQosProfile", BindingFlags.NonPublic)!;
            var stringType = native.GetNestedType("FoxgloveString", BindingFlags.NonPublic)!;
            var callbacks = native.GetNestedType("FoxgloveGatewayCallbacks", BindingFlags.NonPublic)!;
            var options = native.GetNestedType("FoxgloveGatewayOptions", BindingFlags.NonPublic)!;

            Assert.Equal(1, Marshal.SizeOf(qos));
            Assert.Equal(0, Marshal.OffsetOf(qos, "Reliability").ToInt32());
            Assert.Equal(16, Marshal.SizeOf(stringType));
            Assert.Equal(104, Marshal.SizeOf(callbacks));
            Assert.Equal(224, Marshal.SizeOf(options));
            Assert.Equal(48, Marshal.OffsetOf(options, "Capabilities").ToInt32());
            Assert.Equal(56, Marshal.OffsetOf(options, "SupportedEncodings").ToInt32());
            Assert.Equal(112, Marshal.OffsetOf(options, "QosClassifier").ToInt32());
            Assert.Equal(120, Marshal.OffsetOf(options, "SuppressVideoTranscodeContext").ToInt32());
            Assert.Equal(128, Marshal.OffsetOf(options, "SuppressVideoTranscode").ToInt32());
            Assert.Equal(136, Marshal.OffsetOf(options, "FetchAssetContext").ToInt32());
            Assert.Equal(144, Marshal.OffsetOf(options, "FetchAsset").ToInt32());
            Assert.Equal(152, Marshal.OffsetOf(options, "FoxgloveApiUrl").ToInt32());
            Assert.Equal(168, Marshal.OffsetOf(options, "FoxgloveApiTimeoutSecs").ToInt32());
            Assert.Equal(176, Marshal.OffsetOf(options, "MessageBacklogSize").ToInt32());
            Assert.Equal(184, Marshal.OffsetOf(options, "ParameterHandler").ToInt32());
            Assert.Equal(192, Marshal.OffsetOf(options, "VideoEncoder").ToInt32());
            Assert.Equal(200, Marshal.OffsetOf(options, "MaxDataTrackMessageSize").ToInt32());
            Assert.Equal(208, Marshal.OffsetOf(options, "PointCloudCompressionContext").ToInt32());
            Assert.Equal(216, Marshal.OffsetOf(options, "PointCloudCompression").ToInt32());
        }

        [Fact]
        public void RuntimeSourcesCompileWithMinimalUnitySurface()
        {
            var compilation = CreateRuntimeCompilation("RemoteGatewayRuntimeProbe");

            var errors = compilation.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.ToString())
                .ToArray();

            Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
        }

        [Fact]
        public void CallbackDisposeReleasesSelfHandleRoot()
        {
            var weakReference = (WeakReference)InvokeBehaviorProbe("DisposeCallbacks");

            ForceCollection();

            Assert.False(weakReference.IsAlive);
        }

        [Fact]
        public void ContextNewExceptionCleansStagedOwnershipAndBlocksRetryStorm()
        {
            var result = InvokeBehaviorProbe("ContextNewThrows");

            AssertStartupFailure(
                result,
                expectedContextNewCalls: 1,
                expectedGatewayStartCalls: 0,
                expectedContextFreeCalls: 0,
                expectedGatewayStopCalls: 0,
                expectCallback: false);
        }

        [Fact]
        public void GatewayStartExceptionCleansStagedOwnershipAndBlocksRetryStorm()
        {
            var result = InvokeBehaviorProbe("GatewayStartThrows");

            AssertStartupFailure(
                result,
                expectedContextNewCalls: 1,
                expectedGatewayStartCalls: 1,
                expectedContextFreeCalls: 1,
                expectedGatewayStopCalls: 0,
                expectCallback: true);
        }

        [Fact]
        public void GatewayStartErrorResultCleansStagedOwnershipAndBlocksRetryStorm()
        {
            var result = InvokeBehaviorProbe("GatewayStartReturnsError");

            AssertStartupFailure(
                result,
                expectedContextNewCalls: 1,
                expectedGatewayStartCalls: 1,
                expectedContextFreeCalls: 1,
                expectedGatewayStopCalls: 0,
                expectCallback: true);
        }

        [Fact]
        public void GatewayStartErrorWithHandleStopsBeforeFreeingContext()
        {
            var result = InvokeBehaviorProbe("GatewayStartReturnsErrorWithHandle");

            AssertStartupFailure(
                result,
                expectedContextNewCalls: 1,
                expectedGatewayStartCalls: 1,
                expectedContextFreeCalls: 1,
                expectedGatewayStopCalls: 1,
                expectCallback: true);
        }

        [Fact]
        public void ConnectionStatusFailureAfterHandleStopsBeforeFreeingContext()
        {
            var result = InvokeBehaviorProbe("ConnectionStatusThrowsAfterHandle");

            AssertStartupFailure(
                result,
                expectedContextNewCalls: 1,
                expectedGatewayStartCalls: 1,
                expectedContextFreeCalls: 1,
                expectedGatewayStopCalls: 1,
                expectCallback: true);
        }

        [Fact]
        public void MirrorAttachFailureAfterHandleStopsBeforeFreeingContext()
        {
            var result = InvokeBehaviorProbe("MirrorAttachThrowsAfterHandle");

            AssertStartupFailure(
                result,
                expectedContextNewCalls: 1,
                expectedGatewayStartCalls: 1,
                expectedContextFreeCalls: 1,
                expectedGatewayStopCalls: 1,
                expectCallback: true);
        }
        [Fact]
        public void SinkIdFailureAfterHandleIsInjectableAndStopRemainsSingle()
        {
            var result = InvokeBehaviorProbe("SinkIdThrowsAfterHandle");

            Assert.True(ReadProperty<bool>(result, "FailureObserved"));
            Assert.Equal(1, ReadProperty<int>(result, "SinkIdCalls"));
            Assert.Equal(1, ReadProperty<int>(result, "GatewayStopCalls"));
        }
        [Fact]
        public void ManagerLookupRetriesAfterBoundedDiscoveryBackoff()
        {
            var result = InvokeBehaviorProbe("LateManagerDiscovery");

            Assert.False(ReadProperty<bool>(result, "FirstLookupSucceeded"));
            Assert.True(ReadProperty<bool>(result, "SecondLookupSucceeded"));
            Assert.Equal(1, ReadProperty<int>(result, "CallsBeforeManagerAppears"));
            Assert.Equal(2, ReadProperty<int>(result, "FindObjectOfTypeCalls"));
            Assert.Equal(60, ReadProperty<int>(result, "SuppressedLookupAttempts"));
        }

        [Fact]
        public void ConnectionStatusSurvivesUnsupportedEventQueueSaturation()
        {
            var result = InvokeBehaviorProbe("StatusSurvivesQueueSaturation");

            Assert.True(ReadProperty<bool>(result, "RetainedStatus"));
            Assert.Equal("Connected", ReadProperty<string>(result, "Status"));
            Assert.True(ReadProperty<bool>(result, "InitialStatusAccepted"));
            Assert.True(ReadProperty<bool>(result, "ReplacementStatusAccepted"));
            Assert.True(ReadProperty<long>(result, "DroppedCount") >= 1);
            Assert.True(ReadProperty<int>(result, "PeakCount") <= 2);
            Assert.Equal(0, ReadProperty<int>(result, "RemainingCount"));
        }

        [Fact]
        public void CapacityOneReservesTheOnlySlotForConnectionStatus()
        {
            var result = InvokeBehaviorProbe("CapacityOneStatusReservation");

            Assert.True(ReadProperty<bool>(result, "StatusAccepted"));
            Assert.False(ReadProperty<bool>(result, "WorkAccepted"));
            Assert.Equal("Connected", ReadProperty<string>(result, "Status"));
            Assert.Equal(1, ReadProperty<int>(result, "PeakCount"));
            Assert.Equal(1L, ReadProperty<long>(result, "DroppedCount"));
            Assert.Equal(0, ReadProperty<int>(result, "RemainingCount"));
        }

        [Fact]
        public void EventQueueReportsOverflowWhenItDropsOldestWork()
        {
            Assert.Equal(new uint[] { 2, 3 }, (uint[])InvokeBehaviorProbe("OverflowWorkQueue"));

            var result = InvokeBehaviorProbe("StatusSurvivesQueueSaturation");
            Assert.True(ReadProperty<bool>(result, "InitialStatusAccepted")
                || ReadProperty<bool>(result, "ReplacementStatusAccepted"));
            Assert.True(ReadProperty<long>(result, "DroppedCount") > 0);
            Assert.False(ReadProperty<bool>(result, "WorkReplacementAccepted"));

            var capacityOne = InvokeBehaviorProbe("CapacityOneStatusReservation");
            Assert.True(ReadProperty<bool>(capacityOne, "StatusAccepted"));
            Assert.False(ReadProperty<bool>(capacityOne, "WorkAccepted"));
            Assert.Equal("Connected", ReadProperty<string>(capacityOne, "Status"));
        }

        [Theory]
        [InlineData("GatewayStartSucceedsWithToken", false, true)]
        [InlineData("GatewayStartReturnsErrorWithToken", true, false)]
        [InlineData("GatewayStartThrowsWithToken", true, false)]
        public void DeviceTokenNeverAppearsInGatewayLogs(
            string probeMethod,
            bool expectFaulted,
            bool expectOwnedResources)
        {
            const string uniqueToken = "fg-probe-secret-token-7c4e9b2a1d80";
            var probe = BehaviorProbeAssembly.Value.GetType(
                "Unity.FoxgloveSDK.RemoteGateway.RemoteGatewayBehaviorProbe",
                throwOnError: true)!;
            var result = probe.GetMethod(probeMethod, BindingFlags.Public | BindingFlags.Static)!
                .Invoke(null, new object[] { uniqueToken })!;

            Assert.Equal(expectFaulted, ReadProperty<bool>(result, "StartupFaulted"));
            Assert.Equal(expectOwnedResources, ReadProperty<bool>(result, "HasOwnedResources"));
            var messages = ReadProperty<string[]>(result, "LoggedMessages");
            Assert.NotEmpty(messages);
            Assert.All(messages, message => Assert.DoesNotContain(uniqueToken, message, StringComparison.Ordinal));
        }

    }
}
