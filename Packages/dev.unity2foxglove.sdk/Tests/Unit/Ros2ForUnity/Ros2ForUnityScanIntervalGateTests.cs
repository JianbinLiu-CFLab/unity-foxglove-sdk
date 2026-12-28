// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Executes the native discovery cadence at long Unity uptime.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace FoxgloveSdk.UnitTests.Ros2ForUnity
{
    [Trait("Phase", "187")]
    [Trait("Domain", "LongUptime")]
    public sealed class Ros2ForUnityScanIntervalGateTests
    {
        [Fact]
        public void NativeScanGateRetainsHalfSecondCadenceAtFloatPrecisionBoundary()
        {
            const double start = 8_388_608D;
            var nextScanAt = 0D;

            Assert.True(Ros2ForUnityNativeScanGate.TryAdvance(start, ref nextScanAt));
            Assert.Equal(start + 0.5D, nextScanAt);
            Assert.False(Ros2ForUnityNativeScanGate.TryAdvance(start + 0.25D, ref nextScanAt));
            Assert.True(Ros2ForUnityNativeScanGate.TryAdvance(start + 0.5D, ref nextScanAt));
            Assert.Equal(start + 1D, nextScanAt);
            Assert.False(Ros2ForUnityNativeScanGate.TryAdvance(start + 0.75D, ref nextScanAt));
        }

        [Fact]
        public void NativePublisherRetryGateSuppressesHotPathAttemptsUntilCooldown()
        {
            var nextAttemptAt = 0D;
            const double failureAt = 8_388_608D;

            Assert.True(Ros2ForUnityNativePublisherRetryGate.CanAttempt(failureAt, nextAttemptAt));
            Ros2ForUnityNativePublisherRetryGate.RecordFailure(failureAt, ref nextAttemptAt);

            Assert.False(Ros2ForUnityNativePublisherRetryGate.CanAttempt(failureAt, nextAttemptAt));
            Assert.False(Ros2ForUnityNativePublisherRetryGate.CanAttempt(
                failureAt + Ros2ForUnityNativePublisherRetryGate.CooldownSeconds - 0.001D,
                nextAttemptAt));
            Assert.True(Ros2ForUnityNativePublisherRetryGate.CanAttempt(
                failureAt + Ros2ForUnityNativePublisherRetryGate.CooldownSeconds,
                nextAttemptAt));

            Ros2ForUnityNativePublisherRetryGate.Reset(ref nextAttemptAt);
            Assert.True(Ros2ForUnityNativePublisherRetryGate.CanAttempt(0D, nextAttemptAt));
        }

        [Fact]
        public void ImuBridgeRechecksRuntimeHealthOnItsBoundedScanCadence()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuNativeBridge.cs");
            var syntax = CSharpSyntaxTree.ParseText(
                    source,
                    new CSharpParseOptions(preprocessorSymbols: new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN" }))
                .GetRoot();
            var update = syntax.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "Update");
            var invocations = update.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .ToArray();
            var scan = invocations.Single(invocation => invocation.Expression.ToString().EndsWith("TryAdvance"));
            var refresh = invocations.Single(invocation => invocation.Expression.ToString() == "RefreshBindings");

            Assert.True(invocations.Any(
                invocation => invocation.Expression.ToString() == "EnsureRos2UnityReady"
                              && invocation.SpanStart > scan.SpanStart
                              && invocation.SpanStart < refresh.SpanStart));
        }

        [Theory]
        [InlineData("Ros2ForUnityTransformNativeBridge.cs")]
        [InlineData("Ros2ForUnityPackedPointCloudBridge.cs")]
        [InlineData("Ros2ForUnityImuNativeBridge.cs")]
        [InlineData("Ros2ForUnityCameraNativeBridge.cs")]
        public void NativeBridgeUpdatePrewarmsRos2OnlyFromGuardedPlayMode(string bridgeFile)
        {
            var options = CSharpParseOptions.Default
                .WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN");
            var source = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/" + bridgeFile);
            var syntax = CSharpSyntaxTree.ParseText(source, options).GetRoot();
            var update = syntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update" && m.ParameterList.Parameters.Count == 0);
            var bridge = (ClassDeclarationSyntax)update.Parent;
            var rechecksWarmRuntime = bridge.Identifier.ValueText == "Ros2ForUnityImuNativeBridge";
            var scanGate = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Ros2ForUnityNativeScanGate.cs");
            var probe = @"using Unity2Foxglove.Ros2ForUnity.Native;
public sealed class NativeBridgePrewarmProbe
{
    private bool IsShuttingDown, _ros2RuntimeWasReady, healthy;
    private double _nextScanAt;
    private string calls = """";
    private sealed class OutputPolicy { public bool Enabled; }
    private readonly OutputPolicy Ros2NativeOutputPolicy = new OutputPolicy();
    private sealed class Clock { public double unscaledTimeAsDouble; }
    private readonly Clock Time = new Clock();
    private void ClearBindings() => calls += ""clear "";
    private void RefreshBindings() => calls += ""refresh "";
    private bool EnsureRos2UnityReady()
    {
        calls += ""ensure "";
        return _ros2RuntimeWasReady = healthy;
    }
    public static string Run(bool shutdown, bool enabled, bool ready, bool health, bool scanDue, double[] times)
    {
        var instance = new NativeBridgePrewarmProbe { IsShuttingDown = shutdown, _ros2RuntimeWasReady = ready,
            healthy = health, _nextScanAt = scanDue ? 0 : 2 };
        instance.Ros2NativeOutputPolicy.Enabled = enabled;
        var traces = new string[times.Length];
        for (int i = 0; i < times.Length; i++)
        {
            instance.Time.unscaledTimeAsDouble = times[i];
            instance.calls = """";
            instance.Update();
            traces[i] = instance.calls.TrimEnd();
        }
        return string.Join(""|"", traces);
    }
    private void Update() " + update.Body.ToFullString() + "}";

            var compilation = CSharpCompilation.Create("NativeBridgePrewarmProbe",
                new[] { CSharpSyntaxTree.ParseText(probe, options), CSharpSyntaxTree.ParseText(scanGate, options) },
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emit = compilation.Emit(image);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            var run = (Func<bool, bool, bool, bool, bool, double[], string>)Assembly.Load(image.ToArray())
                .GetType("NativeBridgePrewarmProbe", true).GetMethod("Run")
                .CreateDelegate(typeof(Func<bool, bool, bool, bool, bool, double[], string>));
            var once = new[] { 1.0 };
            var warmScan = rechecksWarmRuntime ? "ensure refresh" : "refresh";
            Assert.Equal("clear", run(true, true, false, true, true, once));
            Assert.Equal("clear", run(true, true, true, true, true, once));
            Assert.Equal("clear", run(true, true, true, true, false, once));
            Assert.Equal("clear", run(false, false, false, true, true, once));
            Assert.Equal("clear", run(false, false, true, true, true, once));
            Assert.Equal("clear", run(false, false, true, true, false, once));
            Assert.Equal("ensure", run(false, true, false, false, true, once));
            Assert.Equal("ensure", run(false, true, false, true, false, once));
            Assert.Equal("ensure refresh", run(false, true, false, true, true, once));
            Assert.Equal("", run(false, true, true, false, false, once));
            Assert.Equal(rechecksWarmRuntime ? "ensure" : "refresh", run(false, true, true, false, true, once));
            Assert.Equal(warmScan + "||" + warmScan, run(false, true, true, true, true, new[] { 1.0, 1.25, 1.5 }));
        }

        [Theory]
        [InlineData("Ros2ForUnityTransformNativeBridge.cs")]
        [InlineData("Ros2ForUnityPackedPointCloudBridge.cs")]
        [InlineData("Ros2ForUnityImuNativeBridge.cs")]
        [InlineData("Ros2ForUnityCameraNativeBridge.cs")]
        public void NativeBridgeCallbackGetterUsesReadyRuntimeOnly(string bridgeFile)
        {
            var options = CSharpParseOptions.Default
                .WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN");
            var source = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/" + bridgeFile);
            var syntax = CSharpSyntaxTree.ParseText(source, options).GetRoot();
            var getter = syntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "TryGetRos2Unity" && m.ParameterList.Parameters.Count == 1);
            var probe = @"
public sealed class ROS2UnityComponent { }
public sealed class NativeBridgeCallbackGetterProbe
{
    private bool IsShuttingDown, _ros2RuntimeWasReady, existing;
    private int ensureCalls, existingCalls;
    private bool EnsureRos2UnityReady() { ensureCalls++; return _ros2RuntimeWasReady = true; }
    private bool TryGetExistingRos2Unity(out ROS2UnityComponent ros2Unity)
    {
        existingCalls++;
        ros2Unity = existing ? new ROS2UnityComponent() : null;
        return ros2Unity != null;
    }
    public static string Run(bool shutdown, bool ready, bool hasExisting)
    {
        var p = new NativeBridgeCallbackGetterProbe { IsShuttingDown = shutdown, _ros2RuntimeWasReady = ready, existing = hasExisting };
        var ok = p.TryGetRos2Unity(out var comp);
        return (ok ? ""true"" : ""false"") + ""|"" + p.ensureCalls + ""|"" + p.existingCalls + ""|"" + (comp != null ? ""ok"" : ""null"");
    }
    private bool TryGetRos2Unity(out ROS2UnityComponent ros2Unity) " + getter.Body.ToFullString() + "}";

            var compilation = CSharpCompilation.Create("NativeBridgeCallbackGetterProbe",
                new[] { CSharpSyntaxTree.ParseText(probe, options) },
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emit = compilation.Emit(image);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            var run = (Func<bool, bool, bool, string>)Assembly.Load(image.ToArray())
                .GetType("NativeBridgeCallbackGetterProbe", true).GetMethod("Run")
                .CreateDelegate(typeof(Func<bool, bool, bool, string>));
            Assert.Equal("false|0|0|null", run(true, true, true));
            Assert.Equal("false|0|0|null", run(false, false, true));
            Assert.Equal("false|0|1|null", run(false, true, false));
            Assert.Equal("true|0|1|ok", run(false, true, true));
        }
    }
}
