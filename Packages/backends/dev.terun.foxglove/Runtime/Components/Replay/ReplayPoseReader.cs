// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Replay
// Purpose: Stateless JSON and protobuf pose/primitive parsing helpers for FoxgloveReplayObjectAdapter.

using System;
using System.Collections;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    internal static class ReplayPoseReader
    {
        private const int MaxReplayJsonPayloadBytes = 4 * 1024 * 1024;

        internal static JObject ParseJsonObject(byte[] payload)
        {
            if (payload.Length > MaxReplayJsonPayloadBytes)
                throw new InvalidOperationException(
                    $"Replay JSON payload exceeds {MaxReplayJsonPayloadBytes} bytes.");

            return JObject.Parse(Encoding.UTF8.GetString(payload));
        }

        internal static bool LooksLikeJsonObject(byte[] payload)
        {
            for (var i = 0; i < payload.Length; i++)
            {
                var b = payload[i];
                if (b == (byte)' ' || b == (byte)'\t' || b == (byte)'\r' || b == (byte)'\n')
                    continue;
                return b == (byte)'{';
            }

            return false;
        }

        internal static object ParseProtobuf(string typeName, byte[] payload)
            => ReplayProtobufParser.Parse(typeName, payload);

        internal static bool TryReadFramePose(JObject tf, out string childFrameId, out ReplayPoseSample pose)
        {
            childFrameId = (string)tf?["child_frame_id"];
            if (string.IsNullOrEmpty(childFrameId))
            {
                pose = default;
                return false;
            }

            var translation = tf["translation"];
            var rotation = tf["rotation"];
            pose = new ReplayPoseSample(
                translation != null,
                ReadJsonFloat(translation, "x", 0f),
                ReadJsonFloat(translation, "y", 0f),
                ReadJsonFloat(translation, "z", 0f),
                rotation != null,
                ReadJsonFloat(rotation, "x", 0f),
                ReadJsonFloat(rotation, "y", 0f),
                ReadJsonFloat(rotation, "z", 0f),
                ReadJsonFloat(rotation, "w", 1f));
            return pose.HasPosition || pose.HasRotation;
        }

        internal static bool TryReadFramePose(object tf, out string childFrameId, out ReplayPoseSample pose)
        {
            childFrameId = GetStringProperty(tf, "ChildFrameId");
            if (string.IsNullOrEmpty(childFrameId))
            {
                pose = default;
                return false;
            }

            var translation = GetPropertyValue(tf, "Translation");
            var rotation = GetPropertyValue(tf, "Rotation");
            pose = ToPoseSample(translation, rotation);
            return pose.HasPosition || pose.HasRotation;
        }

        internal static bool TryReadPrimitivePose(JObject pose, out ReplayPoseSample sample)
        {
            if (pose == null)
            {
                sample = default;
                return false;
            }

            var pos = pose["position"];
            var orient = pose["orientation"];
            sample = new ReplayPoseSample(
                pos != null,
                ReadJsonFloat(pos, "x", 0f),
                ReadJsonFloat(pos, "y", 0f),
                ReadJsonFloat(pos, "z", 0f),
                orient != null,
                ReadJsonFloat(orient, "x", 0f),
                ReadJsonFloat(orient, "y", 0f),
                ReadJsonFloat(orient, "z", 0f),
                ReadJsonFloat(orient, "w", 1f));
            return sample.HasPosition || sample.HasRotation;
        }

        internal static bool TryReadPrimitivePose(object pose, out ReplayPoseSample sample)
        {
            if (pose == null)
            {
                sample = default;
                return false;
            }

            sample = ToPoseSample(GetPropertyValue(pose, "Position"), GetPropertyValue(pose, "Orientation"));
            return sample.HasPosition || sample.HasRotation;
        }

        private static ReplayPoseSample ToPoseSample(object position, object rotation)
            => new(
                position != null,
                position != null ? GetFloatProperty(position, "X") : 0,
                position != null ? GetFloatProperty(position, "Y") : 0,
                position != null ? GetFloatProperty(position, "Z") : 0,
                rotation != null,
                rotation != null ? GetFloatProperty(rotation, "X") : 0,
                rotation != null ? GetFloatProperty(rotation, "Y") : 0,
                rotation != null ? GetFloatProperty(rotation, "Z") : 0,
                rotation != null ? GetFloatProperty(rotation, "W") : 1);

        internal static string GetFrameTransformProtoTypeName(string schemaName)
            => schemaName != null && schemaName.EndsWith(".FrameTransforms", StringComparison.OrdinalIgnoreCase)
                ? "Foxglove.FrameTransforms"
                : "Foxglove.FrameTransform";

        internal static object GetPropertyValue(object source, string propertyName)
            => source == null ? null : ReplayPropertyCache.Resolve(source.GetType(), propertyName, BindingFlags.Public | BindingFlags.Instance)?.GetValue(source);

        internal static string GetStringProperty(object source, string propertyName)
            => GetPropertyValue(source, propertyName) as string;

        internal static float GetFloatProperty(object source, string propertyName)
        {
            var value = GetPropertyValue(source, propertyName);
            return value == null ? 0f : Convert.ToSingle(value);
        }

        internal static bool IsRecoverableReplayException(Exception ex)
        {
            return !(ex is OutOfMemoryException)
                   && !(ex is StackOverflowException)
                   && !(ex is AccessViolationException)
                   && !(ex is AppDomainUnloadedException);
        }

        internal static object GetFirstItem(object collection)
        {
            var enumerable = collection as IEnumerable;
            if (enumerable == null) return null;
            foreach (var item in enumerable)
                return item;
            return null;
        }

        internal static Vector3 ToUnityVector(object value)
            => new Vector3(GetFloatProperty(value, "X"), GetFloatProperty(value, "Y"), GetFloatProperty(value, "Z"));

        internal static float ReadJsonFloat(JToken obj, string propertyName, float defaultValue)
            => obj is JObject map && map[propertyName] != null && map[propertyName].Type != JTokenType.Null
                ? (float)map[propertyName]
                : defaultValue;

        internal static string FormatReplayException(Exception ex)
            => ex.ToString();
    }
}
