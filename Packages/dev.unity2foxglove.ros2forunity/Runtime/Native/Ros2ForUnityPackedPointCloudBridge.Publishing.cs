// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native
// Purpose: Publishes the prepared PointCloud2 frames of one publisher and records timing and failures.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using ROS2;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal sealed partial class Ros2ForUnityPackedPointCloudBridge
    {
        private sealed partial class Binding
        {
            private readonly List<string> _unusedTopics = new List<string>();
            private ConcurrentQueue<IPublisherBase> _disposedPublishers = new ConcurrentQueue<IPublisherBase>();
            private Task _forgetPublishers = Task.CompletedTask;

            public void PrewarmPublishers(ROS2UnityComponent ros2Unity)
            {
                if (ros2Unity == null || _source == null || _owner.IsShuttingDown)
                    return;

                RemoveUnusedPublishers();
                if (!TryEnsurePublisher(ros2Unity, Topic, out _))
                    return;

                var deskewedTopic = ResolvePrewarmDeskewedTopic();
                if (!string.IsNullOrWhiteSpace(deskewedTopic)
                    && !string.Equals(deskewedTopic, Topic, StringComparison.Ordinal))
                {
                    TryEnsurePublisher(ros2Unity, deskewedTopic, out _);
                }

                PrewarmTfAnchorPublisher();
            }

            private void OnPackedPointCloudFrameReady(PackedPointCloudFrame frame)
            {
                if (frame == null || !Ros2NativeOutputPolicy.Enabled || _owner.IsShuttingDown)
                    return;

                var timingEnabled = ShouldLogPackedPointCloudTiming;
                var totalStart = BeginPackedPointCloudTiming(timingEnabled);
                if (!_owner.TryGetRos2Unity(out var ros2Unity))
                    return;

                var frameTopic = ResolveFrameTopic(frame);
                if (!IsKnownFrameTopic(frameTopic))
                {
                    if (!_warnedUnexpectedTopic)
                    {
                        _warnedUnexpectedTopic = true;
                        RecordPublishFailure(
                            "Ignoring unexpected dynamic PointCloud2 Native topic '" + frameTopic
                            + "' for configured topic '" + Topic + "'.");
                    }

                    return;
                }

                if (ShouldSkipZenohBackpressureFrame())
                {
                    if (timingEnabled)
                    {
                        LogPackedPointCloudPublishTiming(
                            frameTopic,
                            frame,
                            0D,
                            0D,
                            0D,
                            0D,
                            ElapsedPackedPointCloudMilliseconds(totalStart),
                            "zenohBackpressureSkip");
                    }

                    return;
                }

                var ensurePublisherStart = BeginPackedPointCloudTiming(timingEnabled);
                if (!TryEnsurePublisher(ros2Unity, frameTopic, out var publisher))
                {
                    if (timingEnabled)
                    {
                        LogPackedPointCloudPublishTiming(
                            frameTopic,
                            frame,
                            ElapsedPackedPointCloudMilliseconds(ensurePublisherStart),
                            0D,
                            0D,
                            0D,
                            ElapsedPackedPointCloudMilliseconds(totalStart),
                            "publisherUnavailable");
                    }

                    return;
                }

                var ensurePublisherMs = ElapsedPackedPointCloudMilliseconds(ensurePublisherStart);
                var tfAnchorMs = 0D;
                var buildMessageMs = 0D;
                var publishMs = 0D;
                var buildMessageStart = 0L;
                var publishStart = 0L;
                try
                {
                    var tfAnchorStart = BeginPackedPointCloudTiming(timingEnabled);
                    PublishTfAnchor(frame);
                    tfAnchorMs = ElapsedPackedPointCloudMilliseconds(tfAnchorStart);

                    buildMessageStart = BeginPackedPointCloudTiming(timingEnabled);
                    using var message = Ros2ForUnityPointCloud2MessageBuilder.Build(frame);
                    buildMessageMs = ElapsedPackedPointCloudMilliseconds(buildMessageStart);

                    publishStart = BeginPackedPointCloudTiming(timingEnabled);
                    publisher.Publish(message);
                    publishMs = ElapsedPackedPointCloudMilliseconds(publishStart);
                    UpdateZenohBackpressure(publishMs);
                    _warnedPublishFailure = false;
                    if (timingEnabled)
                    {
                        LogPackedPointCloudPublishTiming(
                            frameTopic,
                            frame,
                            ensurePublisherMs,
                            tfAnchorMs,
                            buildMessageMs,
                            publishMs,
                            ElapsedPackedPointCloudMilliseconds(totalStart),
                            "ok");
                    }
                }
                catch (Exception ex)
                {
                    if (timingEnabled)
                    {
                        if (buildMessageStart != 0L && buildMessageMs == 0D)
                            buildMessageMs = ElapsedPackedPointCloudMilliseconds(buildMessageStart);
                        if (publishStart != 0L && publishMs == 0D)
                            publishMs = ElapsedPackedPointCloudMilliseconds(publishStart);

                        LogPackedPointCloudPublishTiming(
                            frameTopic,
                            frame,
                            ensurePublisherMs,
                            tfAnchorMs,
                            buildMessageMs,
                            publishMs,
                            ElapsedPackedPointCloudMilliseconds(totalStart),
                            "failed");
                    }

                    RecordPublishFailure("ROS2 PointCloud2 publish failed for " + frameTopic + ": " + ex.Message);
                }
            }

            private void UpdateZenohBackpressure(double publishMs)
            {
                if (!_usesZenohRmw || publishMs < ZenohBackpressurePublishSlowThresholdMs)
                    return;

                _zenohBackpressureSuppressUntil =
                    Time.unscaledTimeAsDouble + ZenohBackpressureCooldownSeconds;
            }

            private static bool IsZenohRmwActive()
            {
                return string.Equals(
                    Environment.GetEnvironmentVariable("RMW_IMPLEMENTATION"),
                    "rmw_zenoh_cpp",
                    StringComparison.OrdinalIgnoreCase);
            }

            private bool TryEnsurePublisher(
                ROS2UnityComponent ros2Unity,
                string topic,
                out IPublisher<sensor_msgs.msg.PointCloud2> publisher)
            {
                publisher = null;
                if (_owner.IsShuttingDown)
                    return false;

                if (!IsKnownFrameTopic(topic))
                    return false;

                if (_node != null && _publishers.TryGetValue(topic, out publisher) && publisher != null)
                    return true;

                // The raw and the deskewed topic share the node. It is only removed after its last publisher,
                // so without one an earlier cleanup did not finish.
                if (_publishers.Count == 0 && (_node != null || _tfAnchorPublisher != null))
                {
                    CleanupRos2();
                    if (!CleanupComplete)
                        return false;
                }

                Exception lastException = null;
                for (var attempt = 0; attempt < MaxNodeCreateAttempts; attempt++)
                {
                    try
                    {
                        _node ??= ros2Unity.CreateNode(BuildNodeName(_source, attempt));
                        publisher = _node.CreateSensorPublisher<sensor_msgs.msg.PointCloud2>(topic);
                        _publishers[topic] = publisher;
                        _warnedPublishFailure = false;
                        LogReady(topic);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        lastException = ex;
                        // The other topic still works, so only this one is missing until a later scan can create it.
                        if (_publishers.Count > 0)
                            break;

                        CleanupRos2();

                        if (!CleanupComplete)
                            return false;

                        if (_owner.IsShuttingDown)
                            return false;
                    }
                }

                RecordPublishFailure(
                    "Unable to create ROS2 PointCloud2 publisher for " + topic + ": "
                    + (lastException == null ? "unknown failure" : lastException.Message));
                return false;
            }

            /// <summary>
            /// Disposes the publishers of topics that the settings no longer use. The node and its other publishers stay.
            /// ROS2Node.RemovePublisher would wait up to 250 ms on the main thread while a callback of the executor runs.
            /// The executor does not wait on publishers, so disposing one is safe at any time.
            /// </summary>
            private void RemoveUnusedPublishers()
            {
                _unusedTopics.Clear();
                foreach (var topic in _publishers.Keys)
                {
                    if (!IsKnownFrameTopic(topic))
                        _unusedTopics.Add(topic);
                }

                foreach (var topic in _unusedTopics)
                {
                    var publisher = _publishers[topic];
                    _publishers.Remove(topic);
                    _readyLoggedTopics.Remove(topic);
                    try
                    {
                        publisher.Dispose();
                    }
                    catch (Exception ex)
                    {
                        RecordPublishFailure("Unable to remove the ROS2 PointCloud2 publisher for " + topic + ": " + ex.Message);
                    }
                    _disposedPublishers.Enqueue(publisher);
                }

                ForgetDisposedPublishers();
            }

            /// <summary>
            /// Removes the disposed publishers from the node, which would keep a reference to each of them.
            /// This can wait for the executor, so it runs on another thread. The next scan tries again what is left.
            /// </summary>
            private void ForgetDisposedPublishers()
            {
                if (_disposedPublishers.IsEmpty || !_forgetPublishers.IsCompleted)
                    return;

                var node = _node;
                var publishers = _disposedPublishers;
                _forgetPublishers = Task.Run(() =>
                {
                    try
                    {
                        while (publishers.TryPeek(out var publisher) && node.RemovePublisher(publisher))
                            publishers.TryDequeue(out _);
                    }
                    catch (InvalidOperationException)
                    {
                        // The node is being released, and its publishers with it.
                    }
                });
            }

            private string ResolveFrameTopic(PackedPointCloudFrame frame)
            {
                if (frame != null && !string.IsNullOrWhiteSpace(frame.Topic))
                    return NormalizeTopic(frame.Topic);

                return Topic;
            }

            private string ResolvePrewarmDeskewedTopic()
            {
                if (_source == null || !_source.EnableMotionCompensatedPackedPointCloud)
                    return null;

                if (_source.MotionCompensationOutputPolicy == PointCloudMotionCompensationOutputPolicy.RawOnly)
                    return null;

                if (_source.MotionCompensationOutputPolicy == PointCloudMotionCompensationOutputPolicy.ReplaceOutput)
                    return Topic;

                return NormalizeTopic(_source.MotionCompensatedPackedPointCloudTopic);
            }

            private bool IsKnownFrameTopic(string topic)
            {
                if (string.Equals(topic, Topic, StringComparison.Ordinal))
                    return true;

                var deskewedTopic = ResolvePrewarmDeskewedTopic();
                return !string.IsNullOrWhiteSpace(deskewedTopic)
                       && string.Equals(topic, deskewedTopic, StringComparison.Ordinal);
            }

            private void LogReady(string topic)
            {
                if (_readyLoggedTopics.Contains(topic))
                    return;

                _readyLoggedTopics.Add(topic);
                Debug.LogFormat(
                    LogType.Log,
                    LogOption.NoStacktrace,
                    _source,
                    "[Foxglove][R2FU] PointCloud2 Native DDS ready: topic={0} tf={1}.",
                    new object[]
                    {
                        topic,
                        DescribeTfAnchor()
                    });
            }

            private void RecordPublishFailure(string message)
            {
                _publishFailureCount++;
                if (_warnedPublishFailure && _publishFailureCount % WarningIntervalFrames != 0)
                    return;

                _warnedPublishFailure = true;
                Debug.LogWarning("[Foxglove][R2FU] " + message);
            }

            private bool ShouldLogPackedPointCloudTiming
                => _source != null && _source.PerformanceDiagnosticsEnabled;

            private static long BeginPackedPointCloudTiming(bool enabled)
                => enabled ? Stopwatch.GetTimestamp() : 0L;

            private static double ElapsedPackedPointCloudMilliseconds(long startTimestamp)
                => startTimestamp == 0L
                    ? 0D
                    : (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;

            private static string FormatPackedPointCloudMilliseconds(double milliseconds)
                => milliseconds.ToString("F2", CultureInfo.InvariantCulture);

            private void LogPackedPointCloudPublishTiming(
                string topic,
                PackedPointCloudFrame frame,
                double tryEnsurePublisherMs,
                double tfAnchorMs,
                double buildMessageMs,
                double publishMs,
                double totalMs,
                string result)
            {
                if (!ShouldLogPackedPointCloudTiming)
                    return;

                Debug.LogFormat(
                    LogType.Log,
                    LogOption.NoStacktrace,
                    _source,
                    "[Foxglove][R2FU] PointCloud2 native publish timing: topic={0} points={1} bytes={2} deskewed={3} result={4} stageTryEnsurePublisherMs={5} stageTfAnchorMs={6} stageBuildMessageMs={7} stagePublishMs={8} stageTotalMs={9}",
                    new object[]
                    {
                        string.IsNullOrWhiteSpace(topic) ? "(none)" : topic,
                        frame == null ? 0 : frame.ValidCount,
                        frame == null || frame.Data == null ? 0 : frame.Data.Length,
                        frame != null && frame.IsMotionCompensatedVisualization ? "true" : "false",
                        string.IsNullOrWhiteSpace(result) ? "unknown" : result,
                        FormatPackedPointCloudMilliseconds(tryEnsurePublisherMs),
                        FormatPackedPointCloudMilliseconds(tfAnchorMs),
                        FormatPackedPointCloudMilliseconds(buildMessageMs),
                        FormatPackedPointCloudMilliseconds(publishMs),
                        FormatPackedPointCloudMilliseconds(totalMs)
                    });
            }
        }
    }
}
#endif
