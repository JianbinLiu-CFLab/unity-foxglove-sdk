// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Schemas/Ros2Msg/Generated
// Purpose: Manager-local Terun transport Provider for the ROS 2 sidecar.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using Google.Protobuf;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace Unity2Foxglove.Ros2Bridge
{

#if UNITY_5_3_OR_NEWER
    public sealed partial class Ros2BridgeTransportProvider
    {
        private sealed class Session :
            ITerunTransportSession,
            ITerunTransportStatusSource,
            ITerunGeneratedTransportSession,
            ITerunTransportSchemaContributor,
            ITerunOrdinaryValueSession,
            ITerunMcapDecoderContribution
        {
            private Ros2BridgeTransportProvider _owner;
            private Ros2BridgeRuntime _runtime;
            private Ros2BridgeGeneratedSubscriptionRuntime
                _subscriptions;
            private Ros2BridgeClockConnection _clock;
            private readonly int _sendTimeoutMs;
            private readonly ArrayPool<byte> _sendBuffers = Ros2BridgeSendBuffer.CreatePool();

            internal Session(
                Ros2BridgeTransportProvider owner,
                ulong generation,
                Ros2BridgeRuntime runtime,
                Ros2BridgeClockConnection clock,
                int sendTimeoutMs)
            {
                _owner = owner ?? throw new ArgumentNullException(nameof(owner));
                Generation = generation;
                _runtime = runtime
                           ?? throw new ArgumentNullException(nameof(runtime));
                _subscriptions =
                    new Ros2BridgeGeneratedSubscriptionRuntime(
                        runtime,
                        Id,
                        generation);
                _clock = clock ?? throw new ArgumentNullException(nameof(clock));
                _sendTimeoutMs = sendTimeoutMs;
            }

            public TerunTransportId Id { get; } =
                new TerunTransportId(ProviderId);

            public TerunTransportCapabilities Capabilities =>
                TerunTransportCapabilities.Publish
                | TerunTransportCapabilities.Subscribe;

            public ulong Generation { get; }
            public string StableMapperId => ProviderId + "/ordinary-cdr-v1";
            public string StableDecoderId => ProviderId + "/mcap-cdr-v1";

            public bool TryResolveSchema(
                in TerunTransportSchemaRequest request,
                out TerunTransportSchemaContribution contribution,
                out string reason)
            {
                if (!FoxgloveRos2MsgSchemaCatalog.TryGet(
                        request.LogicalSchemaName,
                        out var schema))
                {
                    contribution = default;
                    reason = "No bundled ROS 2 schema matches '"
                             + request.LogicalSchemaName
                             + "'.";
                    return false;
                }

                contribution = new TerunTransportSchemaContribution(
                    ProviderId + "/" + schema.SchemaName,
                    schema.SchemaName,
                    Ros2BridgeMcapCodecs.SchemaEncoding,
                    System.Text.Encoding.UTF8.GetBytes(schema.Content));
                reason = string.Empty;
                return true;
            }

            public bool TryMap(
                in TerunOrdinaryPayloadRequest request,
                out TerunOrdinaryPayloadContribution contribution,
                out string reason)
                => TryMap(in request, sendBuffer: null, out contribution, out reason);

            private static bool TryMap(
                in TerunOrdinaryPayloadRequest request,
                Ros2BridgeSendBuffer sendBuffer,
                out TerunOrdinaryPayloadContribution contribution,
                out string reason)
            {
                try
                {
                    return TryMapOrdinary(
                        in request,
                        sendBuffer,
                        out contribution,
                        out reason);
                }
                catch (Exception exception) when (
                    exception is ArgumentException
                    || exception is InvalidOperationException
                    || exception is NotSupportedException)
                {
                    contribution = default;
                    reason = Bound(exception.Message);
                    return false;
                }
            }

            public bool HasOrdinaryDemand(Type valueType) => MapsOrdinary(valueType);

            public bool TryPublishOrdinaryValue(
                in TerunOrdinaryPayloadRequest request,
                out TerunTransportPublishResult result)
            {
                result = PublishOrdinary(in request);
                return true;
            }

            /// <summary>Maps and publishes a value. Nobody else sees the mapped payload, so it is not copied.</summary>
            private TerunTransportPublishResult PublishOrdinary(
                in TerunOrdinaryPayloadRequest request)
            {
                var sendBuffer = new Ros2BridgeSendBuffer(_sendBuffers);
                if (!TryMap(in request, sendBuffer, out var contribution, out var reason))
                {
                    return TerunTransportPublishResult.Rejected(
                        Bound(reason));
                }

                var route = new TerunTransportPublishRoute(
                    request.StablePublisherId,
                    request.Topic,
                    contribution.LogicalSchemaName,
                    contribution.Payload,
                    request.LogTimeNs,
                    request.Sequence,
                    request.DeliveryPolicy,
                    contribution.MessageEncoding,
                    contribution.SchemaEncoding);
                return Publish(in route, _runtime, clockClaim: null, sendBuffer);
            }

            public IMcapMessageDecoderFactory CreateFactory()
                => new CompositeMcapDecoderFactory(
                    Ros2BridgeMcapCodecs.CreateFactories());

            internal Ros2BridgeStatsSnapshot GetStatsSnapshot()
                => _runtime?.GetStatsSnapshot()
                   ?? Ros2BridgeStatsSnapshot.Disabled;

            public TerunTransportStatusSnapshot CaptureStatus(
                TerunTransportCapabilities selectedDirections)
            {
                var runtime = _runtime;
                var subscriptions = _subscriptions;
                return Ros2BridgeTransportStatusMapper.Create(
                    Generation,
                    selectedDirections,
                    runtime?.LifecycleState
                    ?? Ros2BridgeRuntimeLifecycleState.Stopped,
                    runtime?.GetStatsSnapshot()
                    ?? Ros2BridgeStatsSnapshot.Disabled,
                    runtime?.HasInboundPipeline ?? false,
                    runtime?.GetPublisherObservationSnapshot()
                    ?? Ros2BridgePublisherObservationSnapshot.Empty,
                    subscriptions?.GetObservationSnapshot()
                    ?? Ros2BridgeSubscriptionObservationSnapshot.Empty,
                    runtime?.GetInboundStatsSnapshot());
            }

            public TerunTransportPublishResult PublishGenerated(
                in TerunGeneratedTransportPublishRequest request)
            {
                if (request.Source
                    is ITerunBridgeGeneratedPublishSource bridgeSource)
                {
                    try
                    {
                        if (!bridgeSource.TerunBridge_TryBuildPublish(
                                request.TopicIndex,
                                request.LogTimeNs,
                                out var route,
                                out var reason))
                        {
                            return TerunTransportPublishResult.Rejected(
                                Bound(reason));
                        }
                        if (!string.Equals(
                                route.Topic,
                                request.Topic,
                                StringComparison.Ordinal)
                            || route.LogTimeNs != request.LogTimeNs)
                        {
                            return TerunTransportPublishResult.Rejected(
                                "Generated Bridge route does not match the captured topic and timestamp.");
                        }

                        return Publish(in route);
                    }
                    catch (Exception exception)
                    {
                        return TerunTransportPublishResult.Failed(
                            Bound(exception.Message));
                    }
                }

                return PublishGeneratedOrdinary(in request);
            }

            private TerunTransportPublishResult
                PublishGeneratedOrdinary(
                    in TerunGeneratedTransportPublishRequest request)
            {
                ITerunGeneratedMemberAccess selected = null;
                for (var index = 0;
                     index
                     < request.Source.TerunTransport_MemberCount;
                     index++)
                {
                    var candidate =
                        request.Source.TerunTransport_GetMember(
                            index);
                    if (candidate == null
                        || !candidate.CanRead
                        || (candidate.Flow != TerunFlow.Publish
                            && candidate.Flow
                            != TerunFlow.PublishAndSubscribe)
                        || !string.Equals(
                            candidate.Topic,
                            request.Topic,
                            StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (selected != null)
                    {
                        return TerunTransportPublishResult.Rejected(
                            "ROS2 Bridge ordinary mapping requires exactly one generated member per topic.");
                    }
                    selected = candidate;
                }

                if (selected == null)
                {
                    return TerunTransportPublishResult.Rejected(
                        "The generated source has no readable Bridge member for this topic.");
                }

                object value;
                try
                {
                    value = selected.ReadBoxed();
                }
                catch (Exception exception)
                {
                    return TerunTransportPublishResult.Failed(
                        Bound(exception.Message));
                }
                if (value == null)
                {
                    return TerunTransportPublishResult.Rejected(
                        "ROS2 Bridge cannot map a null generated value.");
                }

                var ordinary =
                    new TerunOrdinaryPayloadRequest(
                        selected.StableMemberId,
                        request.Topic,
                        selected.LogicalSchemaName,
                        value,
                        request.LogTimeNs,
                        request.CaptureSequence,
                        selected.DeliveryPolicy);
                return PublishOrdinary(in ordinary);
            }

            public TerunTransportPublishResult Publish(
                in TerunTransportPublishRoute route)
                => Publish(in route, _runtime, clockClaim: null, sendBuffer: null);

            internal bool CanPublishClock => _clock?.IsConnected == true;

            internal TerunTransportPublishResult PublishClock(
                in TerunTransportPublishRoute route,
                ref Ros2BridgeClockClaim claim)
            {
                Ros2BridgeRuntime runtime = null;
                return _clock?.TrySelect(ref claim, out runtime) == false
                    ? TerunTransportPublishResult.Unavailable("The connection for /clock is not ready.")
                    : Publish(in route, runtime, claim, sendBuffer: null);
            }

            /// <param name="sendBuffer">Null if the caller can still change the payload, which is then copied.</param>
            private TerunTransportPublishResult Publish(
                in TerunTransportPublishRoute route,
                Ros2BridgeRuntime runtime,
                Ros2BridgeClockClaim clockClaim,
                Ros2BridgeSendBuffer sendBuffer)
            {
                if (runtime == null)
                {
                    return TerunTransportPublishResult.Unavailable(
                        "ROS2 Bridge session has ended.");
                }
                if (!string.Equals(
                        route.MessageEncoding,
                        Ros2BridgeMcapCodecs.MessageEncoding,
                        StringComparison.Ordinal))
                {
                    return TerunTransportPublishResult.Rejected(
                        "ROS2 Bridge accepts only exact 'cdr' payloads.");
                }
                if (string.IsNullOrWhiteSpace(route.LogicalSchemaName))
                {
                    return TerunTransportPublishResult.Rejected(
                        "ROS2 Bridge requires a canonical schema name.");
                }
                if (!string.IsNullOrEmpty(route.SchemaEncoding)
                    && !string.Equals(
                        route.SchemaEncoding,
                        Ros2BridgeMcapCodecs.SchemaEncoding,
                        StringComparison.Ordinal))
                {
                    return TerunTransportPublishResult.Rejected(
                        "ROS2 Bridge schema encoding must be exactly 'ros2msg'.");
                }

                try
                {
                    var payload = sendBuffer == null
                        ? route.Payload.ToArray()
                        : route.Payload;
                    Ros2CdrPayloadValidator.Validate(payload);
                    var qos = ResolveQos(route.DeliveryPolicy);
                    var readiness = runtime.PreparePublisher(
                        route.Topic,
                        route.LogicalSchemaName,
                        qos,
                        out var reason);
                    if (readiness == Ros2BridgePublisherReadiness.Rejected)
                    {
                        sendBuffer?.Release();
                        return TerunTransportPublishResult.Rejected(reason);
                    }

                    var frame = Ros2BridgeFrame.CreateOwned(
                        route.Topic,
                        route.LogicalSchemaName,
                        Ros2BridgeMcapCodecs.MessageEncoding,
                        route.LogTimeNs,
                        route.Sequence,
                        payload,
                        qos,
                        clockClaim,
                        sendBuffer);
                    return runtime.TryEnqueue(frame, out reason)
                        ? TerunTransportPublishResult.Accepted()
                        : TerunTransportPublishResult.Unavailable(reason);
                }
                catch (Exception exception) when (
                    exception is ArgumentException
                    || exception is InvalidOperationException)
                {
                    return TerunTransportPublishResult.Rejected(
                        Bound(exception.Message));
                }
                catch (Exception exception)
                {
                    return TerunTransportPublishResult.Failed(
                        Bound(exception.Message));
                }
            }

            public TerunTransportSubscribeResult Subscribe(
                in TerunTransportSubscribeRoute route)
            {
                var subscriptions = _subscriptions;
                return subscriptions == null
                    ? TerunTransportSubscribeResult.Unavailable(
                        "ROS2 Bridge session has ended.")
                    : subscriptions.Subscribe(in route);
            }

            internal int PumpInbound(int maxFrames)
                => _subscriptions?.Pump(maxFrames) ?? 0;

            public void Dispose()
            {
                var runtime = _runtime;
                _runtime = null;
                var subscriptions = _subscriptions;
                _subscriptions = null;
                var clock = _clock;
                _clock = null;
                var owner = _owner;
                _owner = null;
                try
                {
                    subscriptions?.Dispose();
                }
                finally
                {
                    try
                    {
                        clock?.Dispose();
                    }
                    finally
                    {
                        try
                        {
                            runtime?.Dispose();
                        }
                        finally
                        {
                            owner?.ReleaseSession(Generation);
                        }
                    }
                }
            }

            private static TerunResolvedQos ResolveQos(
                TerunDeliveryPolicy policy)
            {
                if (policy.Equals(TerunDeliveryPolicy.ProviderDefault))
                    return TerunResolvedQos.Default;

                var baseline = TerunResolvedQos.Default;
                var reliability = policy.Reliability switch
                {
                    TerunDeliveryReliability.Reliable =>
                        TerunQosReliability.Reliable,
                    TerunDeliveryReliability.BestEffort =>
                        TerunQosReliability.BestEffort,
                    TerunDeliveryReliability.SystemDefault =>
                        TerunQosReliability.SystemDefault,
                    _ => baseline.Reliability
                };
                var durability = policy.Durability switch
                {
                    TerunDeliveryDurability.TransientLocal =>
                        TerunQosDurability.TransientLocal,
                    TerunDeliveryDurability.SystemDefault =>
                        TerunQosDurability.SystemDefault,
                    _ => baseline.Durability
                };
                var history = policy.History switch
                {
                    TerunDeliveryHistory.KeepAll => TerunQosHistory.KeepAll,
                    TerunDeliveryHistory.SystemDefault =>
                        TerunQosHistory.SystemDefault,
                    _ => baseline.History
                };
                var depth = history == TerunQosHistory.KeepLast
                    ? policy.History == TerunDeliveryHistory.KeepLast
                        ? Math.Max(1, policy.Depth)
                        : baseline.Depth
                    : 0;
                var profile =
                    reliability == TerunQosReliability.SystemDefault
                    && durability == TerunQosDurability.SystemDefault
                    && history == TerunQosHistory.SystemDefault
                        ? TerunQosProfile.SystemDefault
                        : TerunQosProfile.Default;
                return new TerunResolvedQos(
                    profile,
                    reliability,
                    durability,
                    history,
                    depth);
            }
        }

    }
#endif
}
