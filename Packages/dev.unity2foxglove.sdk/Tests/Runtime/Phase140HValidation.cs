// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 140H publish cadence diagnostics and fixed-time scheduler boundary validation.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates the Phase 140H publish cadence diagnostic boundary and drift-only fixed scheduler helper.
    /// </summary>
    public static class Phase140HValidation
    {
        private static int _passed;

        /// <summary>Runs all Phase 140H validation checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 140H: Publish cadence diagnostics and drift boundary ===");
            _passed = 0;

            ManagerOwnsPerTopicCadenceDiagnostics();
            PublishBoundaryRecordsJsonProtobufAndRos2();
            TransportRemainsTopicAgnostic();
            FixedSchedulerHelperIsDriftOnly();
            VirtualImuRemainsOutsideBaseSchedulerPath();
            ValidationRegistryExposesPhase140H();

            Console.WriteLine($"Phase 140H: {_passed} checks passed.");
        }

        private static void ManagerOwnsPerTopicCadenceDiagnostics()
        {
            var manager = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var diagnostics = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            Check(!manager.Contains("private sealed class PublishCadenceDiagnostics", StringComparison.Ordinal)
                  && !diagnostics.Contains("private sealed class PublishCadenceDiagnostics", StringComparison.Ordinal),
                "140H-1A: publish cadence implementation lives in Manager diagnostics state");
            Check(!diagnostics.Contains("Application.SetStackTraceLogType", StringComparison.Ordinal),
                "140H-1F: periodic cadence logs suppress per-summary stack traces without mutating global log settings");
        }

        private static void PublishBoundaryRecordsJsonProtobufAndRos2()
        {
            var publishing = PhaseValidationSourceHelpers.ReadFoxgloveManagerPublishingSources();
            Check(PhaseValidationSourceHelpers.SourceMethodContains(publishing, "public void PublishJson", "_runtime.PublishJson(channelId, message, logTimeNs);")
                  && PhaseValidationSourceHelpers.SourceMethodContains(publishing, "public void PublishJson", "RecordPublishCadence(topic, JsonEncoding);"),
                "140H-2A: JSON publish path records cadence after successful publish");
            var entry = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                PhaseValidationSourceHelpers.SourceMethod(publishing, "public void PublishProto("));
            Check(SyntaxFactory.AreEquivalent(entry.ExpressionBody?.Expression,
                      SyntaxFactory.ParseExpression(@"PublishProtoCore(topic, schemaName, payload, logTimeNs, ""public API"")"))
                  && PhaseValidationSourceHelpers.SourceMethodContains(publishing, "private void PublishProtoCore(", "_runtime.Publish(channelId, payload ?? System.Array.Empty<byte>(), logTimeNs);")
                  && PhaseValidationSourceHelpers.SourceMethodContains(publishing, "private void PublishProtoCore(", "RecordPublishCadence(topic, ProtobufEncoding);"),
                "140H-2B: protobuf publish path records cadence after successful publish");
            var providers = Read(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(
                      providers,
                      "public FoxRunTransportPublishResult PublishOrdinaryTransport(",
                      "return session.Publish(in route);")
                  && !PhaseValidationSourceHelpers.SourceMethodContains(
                      providers,
                      "public FoxRunTransportPublishResult PublishOrdinaryTransport(",
                      "RecordPublishCadence("),
                "140H-2C: optional Provider publish remains outside WebSocket cadence accounting");
            var unity = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_2020_3_OR_NEWER");
            Check(new[] { CSharpParseOptions.Default, unity }.All(options =>
                      !CSharpSyntaxTree.ParseText(publishing, options).GetRoot().DescendantNodes()
                          .OfType<SimpleNameSyntax>().Any(node =>
                              node.Identifier.ValueText is "PublishRos2" or "PublishRos2BridgeCdr"))
                  && !providers.Contains("RecordPublishCadence(", StringComparison.Ordinal),
                "140H-2D: core publish boundaries contain no ROS-specific cadence route");
        }

        private static void TransportRemainsTopicAgnostic()
        {
            var queue = Read("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsSendQueue.cs");
            Check(!queue.Contains("public string Topic", StringComparison.Ordinal)
                  && !queue.Contains("public uint ChannelId", StringComparison.Ordinal),
                "140H-3B: queued transport frames remain topic-agnostic");
            Check(!queue.Contains("PublishCadence", StringComparison.Ordinal)
                  && !queue.Contains("topic=", StringComparison.Ordinal),
                "140H-3C: per-topic cadence diagnostics are not implemented in transport");
        }

        private static void FixedSchedulerHelperIsDriftOnly()
        {
            var publisherBase = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(publisherBase, "protected bool ShouldPublishNow()", "Time.unscaledTimeAsDouble"),
                "140H-4A: existing render-clock scheduler helper remains unchanged");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(publisherBase, "protected bool ShouldPublishNowFixed()", "Time.fixedTimeAsDouble")
                  && PhaseValidationSourceHelpers.SourceMethodContains(publisherBase, "protected bool ShouldPublishNowFixed()", "FixedRatePublishScheduler.ShouldPublish(")
                  && PhaseValidationSourceHelpers.SourceMethodContains(publisherBase, "protected bool ShouldPublishNowFixed()", "ref _publishRateStateFixed"),
                "140H-4B: fixed-time scheduler helper uses independent fixed scheduler state");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(publisherBase, "protected virtual void OnEnable()", "_publishRateStateFixed = default;"),
                "140H-4C: fixed-time scheduler state resets independently on enable");
        }

        private static void VirtualImuRemainsOutsideBaseSchedulerPath()
        {
            var virtualImu = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            Check(!virtualImu.Contains("ShouldPublishNow()", StringComparison.Ordinal)
                  && !virtualImu.Contains("ShouldPublishNowFixed()", StringComparison.Ordinal),
                "140H-5B: VirtualImu is not accidentally moved onto base scheduler helpers");
        }

        private static void ValidationRegistryExposesPhase140H()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("Ci(\"--phase140h\", \"Phase 140H: publish cadence diagnostics and fixed-time scheduler boundary validation\", Phase140HValidation.Validate", StringComparison.Ordinal),
                "140H-6A: validation registry exposes --phase140h");
        }

        private static string Read(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase140H validation.");
            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
