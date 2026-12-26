// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 51 regression coverage for maintainability, lifecycle,
// diagnostics, and optimization follow-up fixes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates Phase 51 maintainability and optimization closure.
    /// </summary>
    /// <remarks>Phase192 source sections: VerifySessionCachesPrioritizedTransportCapability.cs, RepoPath.cs</remarks>
    public static partial class Phase51Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 51: Maintainability and Optimization Closure ===");
            _passed = 0;

            VerifyMcapMagicCannotBeExternallyCorrupted();
            VerifyBinaryEncodingOversizedLengthsFailSafely();
            VerifyServiceCallTerminalStateIsIdempotent();
            VerifyServiceUnregisterRemovesHandler();
            VerifyServiceDrainUsesSingleOwnershipPass();
            VerifyServiceRegistryRejectsDuplicatePendingCallIds();
            VerifyServiceRegistryTracksPendingCountsWithoutLinqScan();
            VerifyServiceDrainFailsRegisteredServiceWithoutHandler();
            VerifyServiceRequestJsonParsedOnce();
            VerifyParameterSubscriptionSemantics();
            VerifyParameterBroadcastIncludesClientZero();
            VerifyAssetRegistryDoesIoOutsideLock();
            VerifyRuntimeStartRollbackAfterTransportFailure();
            VerifyClearSessionClearsTransientServiceCallsOnly();
            VerifyBinaryPriorityContracts();
            VerifySessionCachesPrioritizedTransportCapability();
            VerifyClientIdAllocationCannotWrapToZero();
            VerifySubscribeBroadcastFailuresAreCaught();
            VerifyRecordingControllerDetachesSessionAtomically();
            VerifyManagerDocumentsStopServerDetachOrder();
            VerifySessionGraphMetadataFlushIsSeparatedAndDirtyGated();
            VerifyRuntimeTickLockBoundaryIsDocumented();
            VerifyReplayTickSupportsCallerOwnedBuffer();
            VerifyMcapReplayAvoidsPendingHeadRemovalAndDeadSeekGuard();
            VerifyMcapReplayHistoryCapAvoidsRepeatedFullSort();
            VerifyMcapReplayUsesLoggerForCrcWarnings();
            VerifyMcapWriterAvoidsPerRecordToArray();
            VerifyMcapRecorderAvoidsChunkToArrayCopy();
            VerifyMcapRecorderAllChannelWriteStatesTracksSeenInline();
            VerifyConnectionGraphSnapshotAvoidsLinqInsideLock();
            VerifySubscriptionRegistryRemoveChannelUsesReverseIndex();
            VerifyUnityAllocationFixes();
            VerifySourceEmitterUsesThisAccess();
            VerifyFoxRunMixedPolicyDiagnostic();
            VerifyFileOrganizationDecisionIsRecorded();

            Console.WriteLine($"Phase 51: {_passed} checks passed.");
        }

        private static void VerifyMcapMagicCannotBeExternallyCorrupted()
        {
            var externalMagic = McapWriter.Magic;
            externalMagic[0] = 0x00;

            using var ms = new MemoryStream();
            using (var writer = new McapWriter(ms, leaveOpen: true))
                writer.WriteMagic();

            var bytes = ms.ToArray();
            Check(bytes.Length >= McapWriter.MagicLength && bytes[0] == 0x89,
                "51A-1: mutating McapWriter.Magic from caller code cannot corrupt future writes");
            Check(McapBinaryReader.MatchesMagic(bytes, 0),
                "51A-2: magic matcher uses immutable internal magic bytes");
            // 51A-3 migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyBinaryEncodingOversizedLengthsFailSafely()
        {
            var serviceFrame = new byte[13];
            serviceFrame[0] = ClientOpcode.ServiceCallRequest;
            BinaryEncoding.WriteU32LE(serviceFrame, 9, 0xFFFFFFF8U);
            Check(!ThrowsAny(() => BinaryEncoding.TryDecodeClientServiceCallRequest(
                    serviceFrame, out _, out _, out _, out _)),
                "51A-4: oversized service encoding length does not throw");
            Check(!BinaryEncoding.TryDecodeClientServiceCallRequest(serviceFrame, out _, out _, out _, out _),
                "51A-5: oversized service encoding length returns false");

            var playbackFrame = new byte[19];
            playbackFrame[0] = ClientOpcode.PlaybackControlRequest;
            BinaryEncoding.WriteU32LE(playbackFrame, 15, 0xFFFFFFF8U);
            Check(!ThrowsAny(() => BinaryEncoding.TryDecodePlaybackControlRequest(
                    playbackFrame, out _, out _, out _, out _, out _)),
                "51A-6: oversized playback request id length does not throw");
            Check(!BinaryEncoding.TryDecodePlaybackControlRequest(playbackFrame, out _, out _, out _, out _, out _),
                "51A-7: oversized playback request id length returns false");
            // 51A-8 migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests.
        }

        private static void VerifyServiceCallTerminalStateIsIdempotent()
        {
            var call = new FoxgloveServiceCall();
            call.Complete("json", new byte[] { 1 });
            call.Fail("late failure");
            call.Complete("json", new byte[] { 2 });

            Check(call.IsCompleted && call.FailureMessage == null
                  && call.ResponsePayload.Length == 1 && call.ResponsePayload[0] == 1,
                "51B-1: first service terminal state wins");
        }

        private static void VerifyServiceUnregisterRemovesHandler()
        {
            var registry = new FoxgloveServiceRegistry();
            var id = registry.Register(new ServiceDescriptor { Name = "/demo", Type = "demo" },
                _ => JToken.Parse("{}"));
            Check(registry.GetHandler(id) != null, "51B-2: registered service handler is visible before unregister");
            Check(registry.Unregister(id), "51B-3: service unregister reports success");
            Check(registry.GetHandler(id) == null, "51B-4: unregister removes service handler delegate");
        }

        private static void VerifyServiceDrainUsesSingleOwnershipPass()
        {
            // 51B-5 migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
            // 51B-6 migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests.
        }

        private static void VerifyServiceRegistryRejectsDuplicatePendingCallIds()
        {
            var registry = new FoxgloveServiceRegistry();
            var firstPayload = Encoding.UTF8.GetBytes("{\"first\":true}");
            var secondPayload = Encoding.UTF8.GetBytes("{\"second\":true}");

            Check(registry.TryEnqueue(1, 10, 7, "json", firstPayload, out var first, out var firstError)
                  && first != null && firstError == null,
                "51B-6a: first service call enqueue succeeds");
            Check(!registry.TryEnqueue(2, 10, 7, "json", secondPayload, out var duplicate, out var duplicateError)
                  && duplicate == null && duplicateError.Contains("Duplicate", StringComparison.OrdinalIgnoreCase),
                "51B-6b: duplicate service call id for the same client is rejected");

            registry.CompleteResponse(7, 10, "json", Encoding.UTF8.GetBytes("{}"));
            var drained = registry.DrainCompleted();
            Check(drained.Count == 1
                  && drained[0].ServiceId == 1
                  && Encoding.UTF8.GetString(drained[0].Payload).Contains("first"),
                "51B-6c: duplicate enqueue cannot overwrite the original pending call");
        }

        private static void VerifyServiceRegistryTracksPendingCountsWithoutLinqScan()
        {
            // 51B-6d migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests.
            // 51B-6e migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyServiceDrainFailsRegisteredServiceWithoutHandler()
        {
            var transport = new Phase51FakeTransport();
            var services = new FoxgloveServiceRegistry();
            var serviceId = services.Register(new ServiceDescriptor { Name = "/phase51/no_handler", Type = "phase51.NoHandler" });
            var session = new FoxgloveSession("phase51", transport, new FixedClock(10),
                new DefaultSchemaRegistry(), null, new FoxgloveParameterStore(), services);

            transport.RaiseBinary(3, BuildServiceCallFrame(serviceId, 777, "{}"));
            Check(services.GetPendingCalls().Count == 1,
                "51B-6f: registered service without handler can receive a pending call");

            session.DrainServiceCalls();

            var failure = transport.SentText
                .Select(t => JObject.Parse(t.Text))
                .FirstOrDefault(j => j["op"]?.ToString() == "serviceCallFailure");
            Check(failure != null && failure["message"]?.ToString().Contains("No handler", StringComparison.OrdinalIgnoreCase) == true,
                "51B-6g: service drain immediately fails calls with no registered handler");
            Check(services.GetPendingCalls().Count == 0,
                "51B-6h: no-handler service failures are removed from the pending queue during drain");
        }

        private static void VerifyServiceRequestJsonParsedOnce()
        {
            // 51B-6i..6k and positive check in 51B-6l migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests.
            // Negative check in 51B-6l migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyParameterSubscriptionSemantics()
        {
            var subs = new ParameterSubscriptionRegistry();
            subs.Subscribe(10, null);
            subs.Subscribe(10, new[] { "/only" });
            Check(subs.IsSubscribed(10, "/other"),
                "51B-7: named subscribe after subscribe-all keeps all-subscription semantics");

            subs.Unsubscribe(10, new[] { "/only" });
            Check(subs.IsSubscribed(10, "/other"),
                "51B-8: named unsubscribe does not erase subscribe-all semantics");

            subs.Unsubscribe(10, null);
            Check(!subs.IsSubscribed(10, "/other"),
                "51B-9: empty unsubscribe clears all parameter subscriptions");
        }

        private static void VerifyParameterBroadcastIncludesClientZero()
        {
            var transport = new Phase51FakeTransport();
            var parameters = new FoxgloveParameterStore();
            parameters.Register("/phase51", JToken.FromObject(1), "number", true);
            var session = new FoxgloveSession("phase51", transport, new FixedClock(1),
                new DefaultSchemaRegistry(), null, parameters, new FoxgloveServiceRegistry());

            transport.RaiseText(0, JsonConvert.SerializeObject(new SubscribeParameterUpdates
            {
                ParameterNames = new List<string> { "/phase51" }
            }));
            session.BroadcastParameterValues(new[] { "/phase51" });

            Check(transport.SentText.Any(t => t.ClientId == 0 && t.Text.Contains("phase51")),
                "51B-10: runtime-originated parameter broadcasts can reach client id 0");
        }

        private static void VerifyAssetRegistryDoesIoOutsideLock()
        {
            // 51B-11 migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyRuntimeStartRollbackAfterTransportFailure()
        {
            var transport = new ThrowingStartTransport();
            var runtime = new FoxgloveRuntime(transport, new FixedClock(1), new DefaultSchemaRegistry());

            Check(Throws<InvalidOperationException>(() => runtime.Start("phase51", "127.0.0.1", 0)),
                "51B-12: failing transport Start propagates the startup failure");
            Check(runtime.Session == null && !runtime.IsRunning,
                "51B-13: failed runtime Start rolls back active session state");
            Check(transport.HandlerBalance == 0,
                "51B-14: failed runtime Start disposes session event subscriptions");

            transport.ThrowOnStart = false;
            runtime.Start("phase51", "127.0.0.1", 0);
            Check(runtime.Session != null && runtime.IsRunning,
                "51B-15: runtime can start successfully after rollback");
            runtime.Dispose();
            // 51B-15c migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyClearSessionClearsTransientServiceCallsOnly()
        {
            var registry = new FoxgloveServiceRegistry();
            var id = registry.Register(new ServiceDescriptor { Name = "/phase51", Type = "phase51" },
                _ => JToken.Parse("{}"));
            registry.Enqueue(id, 99, 7, "json", Encoding.UTF8.GetBytes("{}"));

            var session = new FoxgloveSession("phase51", new Phase51FakeTransport(), new FixedClock(1),
                new DefaultSchemaRegistry(), null, new FoxgloveParameterStore(), registry);
            session.ClearSession();

            Check(registry.GetById(id) != null,
                "51B-16: ClearSession keeps runtime-owned service definitions");
            Check(registry.GetPendingCalls().Count == 0,
                "51B-17: ClearSession removes transient pending service calls");
        }

        private static void VerifyBinaryPriorityContracts()
        {
            var transport = new Phase51FakeTransport();
            var services = new FoxgloveServiceRegistry();
            var serviceId = services.Register(new ServiceDescriptor { Name = "/phase51", Type = "phase51" },
                _ => JToken.Parse("{\"ok\":true}"));
            var session = new FoxgloveSession("phase51", transport, new FixedClock(10),
                new DefaultSchemaRegistry(), null, new FoxgloveParameterStore(), services);

            transport.RaiseBinary(3, BuildServiceCallFrame(serviceId, 123, "{}"));
            session.DrainServiceCalls();
            Check(transport.ControlBinary.Count == 1 && transport.DataBinary.Count == 0,
                "51B-18: service responses use reliable control binary priority");

            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/data", Encoding = "json" });
            transport.RaiseText(3, JsonConvert.SerializeObject(new SubscribeMessage
            {
                Subscriptions = new List<Subscription> { new Subscription { Id = 44, ChannelId = 1 } }
            }));
            session.Publish(1, Encoding.UTF8.GetBytes("{}"), 10);
            Check(transport.DataBinary.Count == 1,
                "51B-19: live MessageData publish uses data binary priority");
            // 51B-20 migrated to BinaryEncodingServicesReplayAndDescriptorContractsTests.
        }
    }
}
