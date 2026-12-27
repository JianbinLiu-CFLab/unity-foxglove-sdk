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
    public static partial class Phase51Validation
    {
        private static void VerifySessionCachesPrioritizedTransportCapability()
        {
            var transport = new Phase51FakeTransport();
            var session = new FoxgloveSession("phase51", transport, new FixedClock(1), new DefaultSchemaRegistry());
            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/phase51/priority", Encoding = "json" });
            transport.RaiseConnected(7);
            transport.RaiseText(7, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":11,\"channelId\":1}]}");

            session.Publish(1, new byte[] { 1 }, 2);
            Check(transport.DataBinary.Count == 1 && transport.ControlBinary.Count == 0,
                "51B-20b: live publish uses the prioritized data queue");

            session.PublishReplay(1, new byte[] { 2 }, 3);
            Check(transport.DataBinary.Count == 2 && transport.ControlBinary.Count == 0,
                "51B-20c: replay publish uses the prioritized data queue");
        }

        private static void VerifyClientIdAllocationCannotWrapToZero()
        {
            // 51B-21 migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifySubscribeBroadcastFailuresAreCaught()
        {
            var transport = new Phase51ThrowingSendTransport();
            var session = new FoxgloveSession("phase51", transport, new FixedClock(1), new DefaultSchemaRegistry());
            session.RegisterChannel(new AdvertiseChannel { Id = 1, Topic = "/phase51/topic", Encoding = "json" });

            transport.RaiseText(7, "{\"op\":\"subscribeConnectionGraph\"}");
            transport.ThrowOnSendText = true;

            Check(!ThrowsAny(() => transport.RaiseText(7, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":11,\"channelId\":1}]}")),
                "51B-22: subscribe catches connection graph broadcast failures");
            Check(transport.SendTextThrowCount > 0,
                "51B-23: subscribe test exercised the throwing graph broadcast path");

            Check(!ThrowsAny(() => transport.RaiseText(7, "{\"op\":\"unsubscribe\",\"subscriptionIds\":[11]}")),
                "51B-24: unsubscribe catches connection graph broadcast failures");
        }

        private static void VerifyRecordingControllerDetachesSessionAtomically()
        {
            // 51B-25..26 retired under Plan 230-P2 (covered by RuntimeClockAndLifecycleTests).
        }

        private static void VerifyManagerDocumentsStopServerDetachOrder()
        {
            // 51B-27..28 retired under Plan 230-P2 (covered by RuntimeClockAndLifecycleTests).
        }

        private static void VerifySessionGraphMetadataFlushIsSeparatedAndDirtyGated()
        {
            // 51B-29 migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyRuntimeTickLockBoundaryIsDocumented()
        {
            // 51B-31..32 retired under Plan 230-P2 (covered by RuntimeClockAndLifecycleTests).
        }

        private static void VerifyReplayTickSupportsCallerOwnedBuffer()
        {
            // 51C-2 is covered behaviorally by ReplayCallbackAndSessionContractTests.
        }

        private static void VerifyMcapReplayAvoidsPendingHeadRemovalAndDeadSeekGuard()
        {
            // 51C-2d..2e migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyMcapReplayHistoryCapAvoidsRepeatedFullSort()
        {
            // 51C-2f migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyMcapReplayUsesLoggerForCrcWarnings()
        {
            // 51C-2h migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyMcapWriterAvoidsPerRecordToArray()
        {
            // 51C-2b migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyMcapRecorderAvoidsChunkToArrayCopy()
        {
            // 51C-3 is covered behaviorally by McapRecorderContractBehaviorTests and McapWriterAllocationTests.
        }

        private static void VerifyMcapRecorderAllChannelWriteStatesTracksSeenInline()
        {
            // 51C-3b is covered behaviorally by McapRecorderContractBehaviorTests.
        }

        private static void VerifyConnectionGraphSnapshotAvoidsLinqInsideLock()
        {
            // 51C-3c migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifySubscriptionRegistryRemoveChannelUsesReverseIndex()
        {
            // 51C-3f migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VerifyUnityAllocationFixes()
        {
            // 51C-4..7 retired under Plan 230-P2 (covered by RuntimeClockAndLifecycleTests).
        }

        private static void VerifySourceEmitterUsesThisAccess()
        {
            var emitted = FoxgloveSourceEmitter.EmitClass("", "Phase51Source", new[]
            {
                new FoxgloveSourceEmitter.TopicMember(
                    "Position",
                    "UnityEngine.Vector3",
                    "/phase51",
                    10f,
                    "",
                    FoxRunGenerationDescriptorConstants.InheritEncoding,
                    typeShape: FoxRunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3))),
                new FoxgloveSourceEmitter.TopicMember("_health", "System.Single", "/phase51/health", 10f, "")
            });

            Check(
                emitted.Contains("__foxRunCapture_0_0 = this.Position;")
                && emitted.Contains("__foxRunCapture_1_0 = this._health;")
                && emitted.Contains("[\"x\"] = __foxRunCapture_0_0.x")
                && emitted.Contains("[\"health\"] = __foxRunCapture_1_0"),
                "51D-1: generated capture uses explicit this. member access and serialization reuses the one-sample capture");
        }

        private static void VerifyFoxRunMixedPolicyDiagnostic()
        {
            // 51D-2 is covered behaviorally by FoxRunGeneratorDiagnosticsAndChunkingTests.
        }

        private static void VerifyFileOrganizationDecisionIsRecorded()
        {
            var sceneCubePublisher = RepoPath("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            var transformPublisher = RepoPath("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            Check(File.Exists(sceneCubePublisher) && File.Exists(sceneCubePublisher + ".meta")
                && File.Exists(transformPublisher) && File.Exists(transformPublisher + ".meta"),
                "51D-3: file organization decision preserves publisher file locations and Unity .meta files");
        }

        private static byte[] BuildServiceCallFrame(uint serviceId, uint callId, string json)
        {
            var enc = Encoding.UTF8.GetBytes("json");
            var payload = Encoding.UTF8.GetBytes(json);
            var frame = new byte[13 + enc.Length + payload.Length];
            frame[0] = ClientOpcode.ServiceCallRequest;
            BinaryEncoding.WriteU32LE(frame, 1, serviceId);
            BinaryEncoding.WriteU32LE(frame, 5, callId);
            BinaryEncoding.WriteU32LE(frame, 9, (uint)enc.Length);
            Buffer.BlockCopy(enc, 0, frame, 13, enc.Length);
            Buffer.BlockCopy(payload, 0, frame, 13 + enc.Length, payload.Length);
            return frame;
        }

        private static string ReadRepoText(string relativePath)
        {
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }
    }
}
