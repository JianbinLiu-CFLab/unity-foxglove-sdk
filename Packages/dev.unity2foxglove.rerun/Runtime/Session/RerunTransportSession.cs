// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Session
// Purpose: Owns one frozen Rerun Provider generation.

using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.Core;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Unity.FoxgloveSDK.Rerun
{
    internal sealed class RerunTransportSession :
        IFoxRunDeferredTransportSession,
        IFoxRunTransportStatusSource,
        IRerunProviderDiagnosticsSource,
        IFoxRunGeneratedTransportSession,
        IFoxRunIngressSession,
        IFoxRunPointCloudIngressAdmission,
        IFoxRunOrdinaryValueSession
    {
        internal sealed class SensorRejection
        {
            internal SensorRejection(Type valueType, string reason, long timestamp)
            {
                ValueType = valueType;
                Reason = reason;
                Timestamp = timestamp;
            }

            internal readonly Type ValueType;
            internal readonly string Reason;
            internal readonly long Timestamp;
        }

        /// <summary>How long a sensor rejection stays reported after it was last seen, in Stopwatch ticks.</summary>
        internal static readonly long SensorRejectionLifetime = Stopwatch.Frequency * 5;

        internal Func<long> Clock = Stopwatch.GetTimestamp;

        private sealed class RetiredFileBaseline
        {
            internal RetiredFileBaseline(bool healthy, long faulted)
            {
                Healthy = healthy;
                Faulted = faulted;
            }

            internal readonly bool Healthy;
            internal readonly long Faulted;
        }

        private readonly RerunSensorMapper _sensors = new RerunSensorMapper();
        private SensorRejection _sensorRejection;
        private readonly Func<bool> _ingressEnabled;
        private readonly RerunMappingRegistry _mappings;
        private readonly long _queueBudget;
        private readonly RerunIngressPointBudget _ingressPointBudget;
        private RerunOutputSessionOptions _pending;
        private RerunOutputSession _output;
        private RerunOutputSession _retired;
        private RetiredFileBaseline _retiredFileBaseline;
        private readonly RerunOutputSessionOptions _settings;
        private readonly object _lifecycleGate = new object();

        internal string RecordingPath { get; }

        internal bool IsRunning => _output?.IsRunning == true;

        public RerunProviderDiagnosticsSnapshot OutputDiagnostics =>
            new RerunProviderDiagnosticsSnapshot(Generation, _settings, _ingressPointBudget, _output ?? _retired);

        internal RerunOutputDiagnostics Diagnostics => OutputDiagnostics.File;

        internal RerunTransportSession(
            ulong generation,
            string applicationId,
            string rrdPath,
            int maximumQueueMessages,
            int maximumQueueMegabytes,
            int shutdownTimeoutMilliseconds)
            : this(
                generation,
                applicationId,
                rrdPath,
                maximumQueueMessages,
                (long)maximumQueueMegabytes * 1024L * 1024L,
                shutdownTimeoutMilliseconds)
        {
        }

        internal RerunTransportSession(
            ulong generation,
            string applicationId,
            string rrdPath,
            int maximumQueueMessages,
            long maximumQueueBytes,
            int shutdownTimeoutMilliseconds,
            bool deferStart = false,
            Func<bool> ingressEnabled = null,
            RerunIngressPointBudget ingressPointBudget = null,
            RerunMappingRegistry mappings = null,
            RerunOutputMode mode = RerunOutputMode.FileOnly,
            string endpoint = null,
            bool reconnect = true,
            RerunRecordingCompression compression = RerunRecordingCompression.None)
        {
            if (mode != RerunOutputMode.LiveOnly && string.IsNullOrWhiteSpace(rrdPath))
                throw new ArgumentException(
                    "Rerun RRD path cannot be empty.",
                    nameof(rrdPath));

            Generation = generation;
            _mappings = mappings?.Snapshot() ?? new RerunMappingRegistry();
            _ingressEnabled = ingressEnabled;
            _ingressPointBudget = ingressPointBudget ?? new RerunIngressPointBudget();
            var configuredPath = mode == RerunOutputMode.LiveOnly ? null : Path.IsPathRooted(rrdPath)
                ? rrdPath
                : Path.GetFullPath(Path.Combine(
                    UnityEngine.Application.dataPath,
                    "..",
                    rrdPath));
            RecordingPath = configuredPath == null ? string.Empty : CreateUniqueRecordingPath(configuredPath, generation);
            _settings = new RerunOutputSessionOptions
            {
                OutputMode = mode,
                GrpcEndpoint = endpoint,
                Reconnect = reconnect,
                MaximumLiveQueueMessages = maximumQueueMessages,
                MaximumLiveQueueBytes = maximumQueueBytes,
                ApplicationId = applicationId,
                RrdPath = RecordingPath,
                RecordingCompression = compression,
                MaximumQueueMessages = maximumQueueMessages,
                MaximumQueueBytes = maximumQueueBytes,
                ShutdownTimeoutMilliseconds = shutdownTimeoutMilliseconds
            };
            _pending = _settings;
            _queueBudget = mode == RerunOutputMode.LiveOnly
                ? Math.Min(maximumQueueBytes, _pending.MaximumLiveMessageBytes)
                : maximumQueueBytes;
            if (!deferStart)
                StartOutput();
        }

        public void StartOutput()
        {
            lock (_lifecycleGate)
            {
                if (_output != null)
                    return;
                var options = _pending;
                _pending = null;
                if (options != null)
                    _output = new RerunOutputSession(options);
            }
        }

        public FoxRunTransportId Id => new FoxRunTransportId(
            RerunTransportProvider.ProviderId);

        public FoxRunTransportCapabilities Capabilities =>
            FoxRunTransportCapabilities.Publish;

        public ulong Generation { get; }

        public string StableMapperId => RerunTransportProvider.ProviderId;

        public FoxRunTransportStatusSnapshot CaptureStatus(
            FoxRunTransportCapabilities selectedDirections)
        {
            var sinks = OutputDiagnostics;
            var retiredFile = Volatile.Read(ref _retiredFileBaseline);
            var file = sinks.File;
            var live = sinks.Live;
            int observed = sinks.Mode == RerunOutputMode.FileAndLive ? 2 : 1;
            bool hasFile = sinks.Mode != RerunOutputMode.LiveOnly;
            bool fileFailed = hasFile && (file.StopTimedOut
                || (retiredFile == null
                    ? !file.IsRunning && file.IsFaulted
                    : (!retiredFile.Healthy && file.IsFaulted) || file.Faulted > retiredFile.Faulted));
            int ready = hasFile && file.IsRunning ? 1 : 0;
            int failed = fileFailed ? 1 : 0;
            if (live.LiveState == RerunLiveState.Failed || sinks.LiveStopTimedOut) failed++;
            else if (live.LiveState == RerunLiveState.Connected && live.SentStoreInfoCount > 0) ready++;
            var state = failed == observed ? FoxRunTransportObservedState.Failed
                : ready == observed ? FoxRunTransportObservedState.Ready
                : ready > 0 || failed > 0 ? FoxRunTransportObservedState.Degraded
                : live.LiveState == RerunLiveState.Reconnecting ? FoxRunTransportObservedState.Reconnecting
                : live.IsRunning || IsRunning ? FoxRunTransportObservedState.Starting
                : FoxRunTransportObservedState.Stopped;
            var diagnostic = string.IsNullOrEmpty(sinks.LastError)
                ? (FoxRunTransportDiagnostic?)null
                : new FoxRunTransportDiagnostic(
                    hasFile && !string.IsNullOrEmpty(file.LastError) ? "RERUN_OUTPUT" : "RERUN_LIVE",
                    sinks.LastError);
            var current = CurrentSensorRejection;
            var rejection = current != null && Clock() - current.Timestamp <= SensorRejectionLifetime
                ? current.Reason
                : null;
            if (!diagnostic.HasValue && rejection != null)
                diagnostic = new FoxRunTransportDiagnostic("RERUN_SENSOR", rejection);
            var publishSelected =
                (selectedDirections & FoxRunTransportCapabilities.Publish) != 0;
            return new FoxRunTransportStatusSnapshot(
                Id,
                Generation,
                publishSelected
                    ? new FoxRunTransportDirectionStatus(
                        FoxRunTransportDirection.Publish,
                        selected: true,
                        state,
                        observedContractCount: observed,
                        readyContractCount: ready,
                        failedContractCount: failed,
                        diagnostic)
                    : FoxRunTransportDirectionStatus.Unselected(
                        FoxRunTransportDirection.Publish),
                FoxRunTransportDirectionStatus.Unselected(
                    FoxRunTransportDirection.Subscribe));
        }

        public FoxRunTransportPublishResult Publish(
            in FoxRunTransportPublishRoute route)
        {
            string entityPath;
            try
            {
                entityPath = RerunEntityPathMapper.MapTopic(route.Topic);
            }
            catch (ArgumentException exception)
            {
                return FoxRunTransportPublishResult.Rejected(exception.Message);
            }
            return PublishMapped(entityPath, in route);
        }

        internal FoxRunTransportPublishResult PublishMapped(
            string entityPath,
            in FoxRunTransportPublishRoute route)
        {
            var output = _output;
            if (output == null)
                return FoxRunTransportPublishResult.Unavailable(
                    "Rerun transport session has ended.");
            if (!route.DeliveryPolicy.Equals(FoxRunDeliveryPolicy.ProviderDefault))
                return FoxRunTransportPublishResult.Rejected("Rerun does not support a custom delivery policy.");
            if (!RerunTimelineBuilder.TryBuild(
                    route.LogTimeNs,
                    route.Sequence,
                    out var snapshot,
                    out var reason))
            {
                return FoxRunTransportPublishResult.Rejected(reason);
            }

            return RerunTransportEncoding.Write(output, entityPath, snapshot, in route);
        }

        public FoxRunTransportPublishResult TryAdmitPointCloud(int pointCount, int byteCount)
        {
            if (!IsRunning || _ingressEnabled?.Invoke() == false)
                return FoxRunTransportPublishResult.Unavailable("Rerun ingress is inactive.");
            if (!RerunPointCloudIngressMapper.FitsQueue(pointCount, _queueBudget))
                return FoxRunTransportPublishResult.Rejected("Point cloud exceeds the Rerun queue budget.");
            return _ingressPointBudget.TryConsume(pointCount, byteCount);
        }

        public FoxRunTransportPublishResult PublishIngress(in FoxRunIngressFrame frame)
        {
            var output = _output;
            if (frame.Generation != Generation || output?.IsRunning != true || _ingressEnabled?.Invoke() == false)
                return FoxRunTransportPublishResult.Unavailable("Rerun ingress is inactive.");
            var domain = frame.TimeDomain == FoxRunIngressTimeDomain.RosSimulation
                ? RerunTimeDomain.RosSimulation : RerunTimeDomain.UnixEpoch;
            if (!RerunTimelineBuilder.TryBuild(frame.SourceTimeNs, frame.Sequence, domain, out var time, out var reason))
                return FoxRunTransportPublishResult.Rejected(reason);
            return RerunIngressMapper.Write(output, in frame, time, _queueBudget);
        }

        public FoxRunTransportPublishResult PublishGenerated(
            in FoxRunGeneratedTransportPublishRequest request)
            => !IsRunning
                ? FoxRunTransportPublishResult.Unavailable("Rerun output is not running.")
                : RerunGeneratedTransportDispatch.Publish(this, in request);

        public bool HasOrdinaryDemand(Type valueType)
        {
            if (!IsRunning || _ingressEnabled?.Invoke() == false)
                return false;
            var reason = RerunSensorMapper.UnsupportedMode(valueType);
            if (reason == null)
                return true;
            Volatile.Write(ref _sensorRejection, new SensorRejection(valueType, reason, Clock()));
            return false;
        }

        public bool TryPublishOrdinaryValue(
            in FoxRunOrdinaryPayloadRequest request,
            out FoxRunTransportPublishResult result)
        {
            result = default;
            if (!RerunSensorMapper.Supports(request.Value?.GetType()))
                return false;

            var output = _output;
            if (output?.IsRunning != true || _ingressEnabled?.Invoke() == false)
                result = FoxRunTransportPublishResult.Unavailable("Rerun output is not running.");
            else if (!request.DeliveryPolicy.Equals(FoxRunDeliveryPolicy.ProviderDefault))
                result = FoxRunTransportPublishResult.Rejected("Rerun does not support a custom delivery policy.");
            else if (!RerunTimelineBuilder.TryBuild(request.LogTimeNs, request.Sequence, out var time, out var reason))
                result = FoxRunTransportPublishResult.Rejected(reason);
            else
                result = _sensors.Write(output, in request, time, _queueBudget);
            var valueType = request.Value.GetType();
            if (result.State == FoxRunTransportRouteResultState.Rejected)
                Volatile.Write(ref _sensorRejection, new SensorRejection(valueType, result.Reason, Clock()));
            else if (result.State == FoxRunTransportRouteResultState.Accepted)
                ClearSensorRejection(CurrentSensorRejection, valueType);
            return true;
        }

        internal SensorRejection CurrentSensorRejection => Volatile.Read(ref _sensorRejection);

        /// <summary>Clears <paramref name="observed"/> only if it is still current, so a newer rejection survives.</summary>
        internal void ClearSensorRejection(SensorRejection observed, Type valueType)
        {
            if (observed != null && observed.ValueType == valueType)
                Interlocked.CompareExchange(ref _sensorRejection, null, observed);
        }

        public bool TryMap(
            in FoxRunOrdinaryPayloadRequest request,
            out FoxRunOrdinaryPayloadContribution contribution,
            out string reason)
        {
            if (!request.DeliveryPolicy.Equals(FoxRunDeliveryPolicy.ProviderDefault))
            {
                contribution = default;
                reason = "Rerun does not support a custom delivery policy.";
                return false;
            }
            return _mappings.TryMap(request.Value, out contribution, out reason);
        }

        public FoxRunTransportSubscribeResult Subscribe(
            in FoxRunTransportSubscribeRoute route)
            => FoxRunTransportSubscribeResult.Rejected(
                "Rerun publish-only transport does not support Subscribe().");

        public void Dispose()
        {
            lock (_lifecycleGate)
            {
                _pending = null;
                var output = _output;
                if (output == null)
                    return;
                var before = output.Diagnostics;
                Volatile.Write(
                    ref _retiredFileBaseline,
                    new RetiredFileBaseline(before.IsRunning && !before.StopTimedOut, before.Faulted));
                _retired = output;
                _output = null;
                output.Dispose();
            }
        }

        private static string CreateUniqueRecordingPath(
            string configuredPath,
            ulong generation)
        {
            var lastChar = configuredPath[configuredPath.Length - 1];
            if (lastChar == Path.DirectorySeparatorChar
                || lastChar == Path.AltDirectorySeparatorChar)
            {
                throw new ArgumentException(
                    "Rerun RRD path must specify a file name, not a directory.",
                    nameof(configuredPath));
            }

            var fullPath = Path.GetFullPath(configuredPath);
            if (Directory.Exists(fullPath))
            {
                throw new ArgumentException(
                    "Rerun RRD path must specify a file name, not an existing directory.",
                    nameof(configuredPath));
            }

            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
                directory = Directory.GetCurrentDirectory();
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            if (string.IsNullOrWhiteSpace(stem))
            {
                throw new ArgumentException(
                    "Rerun RRD path must specify a non-empty file name.",
                    nameof(configuredPath));
            }

            var extension = Path.GetExtension(fullPath);
            if (string.IsNullOrEmpty(extension))
                extension = ".rrd";
            var timestamp = DateTime.UtcNow.ToString(
                "yyyyMMdd-HHmmssfff",
                CultureInfo.InvariantCulture);
            return Path.Combine(
                directory,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}.{1}-g{2}-{3}{4}",
                    stem,
                    timestamp,
                    generation,
                    Guid.NewGuid().ToString("N"),
                    extension));
        }
    }
}
