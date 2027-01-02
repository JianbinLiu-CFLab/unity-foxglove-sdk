// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Translates inbound Foxglove client messages into Rerun-compatible samples (scalars, booleans, text, poses).

using System;
using System.Collections.Concurrent;
using System.Text.Json;

namespace Terun.Recorder
{
    /// <summary>
    /// Converts Foxglove inbound messages to Rerun-supported samples (Scalars, TextLog, Transform3D).
    /// Unsupported topics are recorded to MCAP only and reported once per topic.
    /// </summary>
    public sealed class ClientMessageTranslator
    {
        private const int MaxTrackedWarnedTopics = 4096;

        private readonly ConcurrentDictionary<string, byte> _warnedTopics =
            new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        private readonly object _warnGate = new object();
        private readonly Action<string> _warn;

        public ClientMessageTranslator(Action<string> warn = null)
        {
            _warn = warn ?? (msg => Console.Error.WriteLine($"[Terun.Recorder][Warning] {msg}"));
        }

        public bool TryTranslateForRerun(
            string topic,
            string encoding,
            byte[] payload,
            long timestampNs,
            out RecorderSample translated)
        {
            translated = null;
            var normalizedTopic = RecorderSample.NormalizeTopic(topic);

            if (!string.Equals((encoding ?? string.Empty).Trim(), "json", StringComparison.OrdinalIgnoreCase)
                || payload == null
                || payload.Length == 0)
            {
                WarnOnce(normalizedTopic, encoding);
                return false;
            }

            try
            {
                using var doc = JsonDocument.Parse(payload);
                var root = doc.RootElement;
                if (TryConvertElement(normalizedTopic, root, timestampNs, out translated))
                    return true;
            }
            catch (JsonException)
            {
                // Fall through to single-topic warning; raw payload stays preserved in MCAP.
            }

            WarnOnce(normalizedTopic, encoding);
            return false;
        }

        private static bool TryConvertElement(
            string topic,
            JsonElement root,
            long timestampNs,
            out RecorderSample sample)
        {
            sample = null;
            switch (root.ValueKind)
            {
                case JsonValueKind.Number:
                    if (root.TryGetDouble(out var num) && IsFinite(num))
                    {
                        sample = RecorderSample.CreateScalar(topic, num, timestampNs);
                        return true;
                    }
                    return false;

                case JsonValueKind.True:
                    sample = RecorderSample.CreateBoolean(topic, true, timestampNs);
                    return true;

                case JsonValueKind.False:
                    sample = RecorderSample.CreateBoolean(topic, false, timestampNs);
                    return true;

                case JsonValueKind.String:
                    sample = RecorderSample.CreateText(topic, root.GetString(), "INFO", timestampNs);
                    return true;

                case JsonValueKind.Object:
                    return TryConvertObject(topic, root, timestampNs, out sample);

                default:
                    return false;
            }
        }

        private static bool TryConvertObject(
            string topic,
            JsonElement obj,
            long timestampNs,
            out RecorderSample sample)
        {
            sample = null;

            if (TryReadPose(obj, out var tx, out var ty, out var tz, out var qx, out var qy, out var qz, out var qw))
            {
                sample = RecorderSample.CreatePose(topic, tx, ty, tz, qx, qy, qz, qw, timestampNs);
                return true;
            }

            if (obj.TryGetProperty("value", out var valEl))
            {
                if (valEl.ValueKind == JsonValueKind.Number && valEl.TryGetDouble(out var num) && IsFinite(num))
                {
                    sample = RecorderSample.CreateScalar(topic, num, timestampNs);
                    return true;
                }
                if (valEl.ValueKind == JsonValueKind.True || valEl.ValueKind == JsonValueKind.False)
                {
                    sample = RecorderSample.CreateBoolean(topic, valEl.GetBoolean(), timestampNs);
                    return true;
                }
            }

            if (TryReadStringProperty(obj, "text", out var text)
                || TryReadStringProperty(obj, "message", out text))
            {
                var level = TryReadStringProperty(obj, "level", out var lvl) ? lvl : "INFO";
                sample = RecorderSample.CreateText(topic, text, level, timestampNs);
                return true;
            }

            return false;
        }

        private static bool TryReadPose(
            JsonElement obj,
            out float tx, out float ty, out float tz,
            out float qx, out float qy, out float qz, out float qw)
        {
            tx = ty = tz = qx = qy = qz = 0f;
            qw = 1f;

            var hasPos = (obj.TryGetProperty("translation", out var posEl) || obj.TryGetProperty("position", out posEl))
                         && TryReadVec3(posEl, out tx, out ty, out tz);
            var hasRot = (obj.TryGetProperty("rotation", out var rotEl) || obj.TryGetProperty("orientation", out rotEl))
                         && TryReadQuat(rotEl, out qx, out qy, out qz, out qw);

            return hasPos && hasRot;
        }

        private static bool TryReadVec3(JsonElement el, out float x, out float y, out float z)
        {
            x = y = z = 0f;
            return el.ValueKind == JsonValueKind.Object
                   && TryReadFiniteFloat(el, "x", out x)
                   && TryReadFiniteFloat(el, "y", out y)
                   && TryReadFiniteFloat(el, "z", out z);
        }

        private static bool TryReadQuat(JsonElement el, out float x, out float y, out float z, out float w)
        {
            x = y = z = w = 0f;
            return el.ValueKind == JsonValueKind.Object
                   && TryReadFiniteFloat(el, "x", out x)
                   && TryReadFiniteFloat(el, "y", out y)
                   && TryReadFiniteFloat(el, "z", out z)
                   && TryReadFiniteFloat(el, "w", out w);
        }

        private static bool TryReadFiniteFloat(JsonElement el, string name, out float value)
        {
            value = 0f;
            if (!el.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Number)
                return false;
            if (!prop.TryGetSingle(out value))
                return false;
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool TryReadStringProperty(JsonElement obj, string name, out string value)
        {
            value = null;
            if (!obj.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
                return false;
            value = prop.GetString();
            return true;
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private void WarnOnce(string topic, string encoding)
        {
            if (_warnedTopics.Count >= MaxTrackedWarnedTopics && !_warnedTopics.ContainsKey(topic))
                return;
            if (_warnedTopics.TryAdd(topic, 0))
            {
                lock (_warnGate)
                {
                    _warn(
                        $"Topic '{topic}' (encoding='{encoding ?? "unknown"}') cannot be mapped to Rerun v1 archetypes (Scalars, TextLog, Transform3D); skipping Rerun output (recorded to MCAP if enabled).");
                }
            }
        }
    }
}
