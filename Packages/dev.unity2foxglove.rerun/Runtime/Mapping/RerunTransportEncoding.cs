// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Mapping
// Purpose: Packs and reads the bounded native values accepted by the FileOnly writer.

using System;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.Core;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun
{
    internal static class RerunTransportEncoding
    {
        internal const string TextSchema = "rerun.text.log";
        private const string ScalarSchema = "rerun.scalar.double";
        private const string PoseSchema = "rerun.transform3d";
        private const int MaxTextBytes = 64 * 1024;
        private const int PoseBytes = 7 * sizeof(float);
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static FoxRunOrdinaryPayloadContribution Scalar(double value)
            => new FoxRunOrdinaryPayloadContribution(
                ScalarSchema, BitConverter.GetBytes(value), "scalar", string.Empty);

        internal static FoxRunOrdinaryPayloadContribution Text(string text)
        {
            if (text.Length > MaxTextBytes || Utf8.GetByteCount(text) > MaxTextBytes)
                throw new ArgumentException("Rerun TextLog exceeds 64 KiB of UTF-8.");
            return new FoxRunOrdinaryPayloadContribution(
                TextSchema, Utf8.GetBytes(text), "text", string.Empty);
        }

        internal static FoxRunOrdinaryPayloadContribution RightHandedTransform(Pose pose)
        {
            if (!RerunFrameTransformConverter.IsValid(pose))
                throw new ArgumentException("Rerun expects a finite position and a unit quaternion.");
            var payload = new byte[PoseBytes];
            var p = pose.position;
            var q = pose.rotation;
            BitConverter.TryWriteBytes(payload.AsSpan(0), p.x);
            BitConverter.TryWriteBytes(payload.AsSpan(4), p.y);
            BitConverter.TryWriteBytes(payload.AsSpan(8), p.z);
            BitConverter.TryWriteBytes(payload.AsSpan(12), q.x);
            BitConverter.TryWriteBytes(payload.AsSpan(16), q.y);
            BitConverter.TryWriteBytes(payload.AsSpan(20), q.z);
            BitConverter.TryWriteBytes(payload.AsSpan(24), q.w);
            return new FoxRunOrdinaryPayloadContribution(PoseSchema, payload, "transform3d", string.Empty);
        }

        internal static FoxRunTransportPublishResult Write(
            RerunOutputSession output, string path, RerunTimelineSnapshot snapshot,
            in FoxRunTransportPublishRoute route)
        {
            var payload = route.Payload.Span;
            bool accepted;
            switch (route.MessageEncoding)
            {
                case "scalar" when payload.Length == sizeof(double):
                    accepted = output.WriteScalar(path, BitConverter.ToDouble(payload), snapshot);
                    break;
                case "text" when route.LogicalSchemaName == TextSchema && payload.Length <= MaxTextBytes:
                    string text;
                    try
                    {
                        text = Utf8.GetString(payload);
                    }
                    catch (DecoderFallbackException)
                    {
                        return FoxRunTransportPublishResult.Rejected("Invalid UTF-8 in Rerun TextLog.");
                    }
                    accepted = output.WriteTextLog(path, text, "INFO", snapshot);
                    break;
                case "transform3d" when route.LogicalSchemaName == PoseSchema && payload.Length == PoseBytes:
                    var p = new Vector3(BitConverter.ToSingle(payload), BitConverter.ToSingle(payload.Slice(4)),
                        BitConverter.ToSingle(payload.Slice(8)));
                    var q = new Quaternion(BitConverter.ToSingle(payload.Slice(12)), BitConverter.ToSingle(payload.Slice(16)),
                        BitConverter.ToSingle(payload.Slice(20)), BitConverter.ToSingle(payload.Slice(24)));
                    if (!RerunFrameTransformConverter.IsValid(new Pose(p, q)))
                        return FoxRunTransportPublishResult.Rejected("Invalid Rerun Transform3D.");
                    accepted = output.WriteTransform3D(path, p.x, p.y, p.z, q.x, q.y, q.z, q.w, snapshot);
                    break;
                default:
                    return FoxRunTransportPublishResult.Rejected("Invalid Rerun payload shape or encoding.");
            }

            if (accepted)
                return FoxRunTransportPublishResult.Accepted();
            var error = output.Diagnostics.LastError;
            return FoxRunTransportPublishResult.Unavailable(
                string.IsNullOrWhiteSpace(error) ? "Rerun output rejected this write." : error);
        }
    }
}
