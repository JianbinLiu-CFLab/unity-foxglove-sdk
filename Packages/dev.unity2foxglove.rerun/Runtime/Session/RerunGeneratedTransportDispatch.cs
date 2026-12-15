// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Session
// Purpose: Routes generated snapshots synchronously without decoding a WebSocket payload.

using System;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Rerun
{
    internal static class RerunGeneratedTransportDispatch
    {
        internal static FoxRunTransportPublishResult Publish(
            RerunTransportSession session, in FoxRunGeneratedTransportPublishRequest request)
        {
            var source = request.Source;
            var sequence = request.CaptureSequence;
            IFoxRunGeneratedMemberAccess first = null;
            var count = 0;
            FoxRunTransportPublishResult? failure = null;
            for (var index = 0; index < source.FoxRunTransport_MemberCount; index++)
            {
                var member = source.FoxRunTransport_GetMember(index);
                if (member == null || !member.CanRead
                    || (member.Flow != FoxRunFlow.Publish && member.Flow != FoxRunFlow.PublishAndSubscribe)
                    || !string.Equals(member.Topic, request.Topic, StringComparison.Ordinal))
                    continue;

                if (++count == 1)
                {
                    first = member;
                    continue;
                }

                if (count == 2)
                    Collect(PublishMember(session, first, request.LogTimeNs, sequence, true), ref failure);
                Collect(PublishMember(session, member, request.LogTimeNs, sequence, true), ref failure);
            }

            if (count == 0)
                return FoxRunTransportPublishResult.Rejected("No readable Rerun member for this topic.");
            if (count == 1)
                return PublishMember(session, first, request.LogTimeNs, sequence, false);
            return failure ?? FoxRunTransportPublishResult.Accepted();
        }

        private static void Collect(FoxRunTransportPublishResult result, ref FoxRunTransportPublishResult? failure)
        {
            if (result.State != FoxRunTransportRouteResultState.Accepted)
                failure ??= result;
        }

        private static FoxRunTransportPublishResult PublishMember(
            RerunTransportSession session, IFoxRunGeneratedMemberAccess member,
            ulong time, ulong sequence, bool grouped)
        {
            object value;
            try
            {
                value = member.ReadBoxed();
            }
            catch (Exception exception)
            {
                return FoxRunTransportPublishResult.Failed(exception.Message);
            }
            if (value == null)
                return FoxRunTransportPublishResult.Rejected("Cannot map a null Rerun member.");

            var topic = member.Topic;
            string groupedEntityPath = null;
            if (grouped)
            {
                var id = member.StableMemberId;
                try
                {
                    groupedEntityPath = RerunEntityPathMapper.MapGroupedMember(
                        topic, id.Substring(id.LastIndexOf('\n') + 1));
                }
                catch (ArgumentException exception)
                {
                    return FoxRunTransportPublishResult.Rejected(id + ": " + exception.Message);
                }
            }
            var ordinary = new FoxRunOrdinaryPayloadRequest(
                member.StableMemberId, topic, member.LogicalSchemaName, value, time, sequence, member.DeliveryPolicy);
            if (!session.TryMap(in ordinary, out var mapped, out var reason))
                return FoxRunTransportPublishResult.Rejected(member.StableMemberId + ": " + reason);

            var route = new FoxRunTransportPublishRoute(
                member.StableMemberId, topic, mapped.LogicalSchemaName, mapped.Payload, time, sequence,
                member.DeliveryPolicy, mapped.MessageEncoding, mapped.SchemaEncoding);
            return groupedEntityPath == null
                ? session.Publish(in route)
                : session.PublishMapped(groupedEntityPath, in route);
        }
    }
}
