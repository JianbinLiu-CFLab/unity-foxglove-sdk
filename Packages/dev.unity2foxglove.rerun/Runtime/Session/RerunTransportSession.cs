// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Session
// Purpose: Owns one frozen FileOnly Rerun Provider generation.

using System;
using System.Globalization;
using System.IO;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.Core;

namespace Unity.FoxgloveSDK.Rerun
{
    internal sealed class RerunTransportSession :
        IFoxRunTransportSession,
        IFoxRunTransportStatusSource,
        IFoxRunOrdinaryPayloadMapper
    {
        private RerunOutputSession _output;

        internal string RecordingPath { get; }

        internal bool IsRunning => _output?.IsRunning == true;

        internal RerunOutputDiagnostics Diagnostics =>
            _output?.Diagnostics ?? default(RerunOutputDiagnostics);

        internal RerunTransportSession(
            ulong generation,
            string applicationId,
            string rrdPath,
            int maximumQueueMessages,
            int maximumQueueMegabytes,
            int shutdownTimeoutMilliseconds)
        {
            Generation = generation;
            var configuredPath = Path.IsPathRooted(rrdPath)
                ? rrdPath
                : Path.GetFullPath(Path.Combine(
                    UnityEngine.Application.dataPath,
                    "..",
                    rrdPath));
            RecordingPath = CreateUniqueRecordingPath(configuredPath, generation);
            _output = new RerunOutputSession(
                new RerunOutputSessionOptions
                {
                    ApplicationId = applicationId,
                    RrdPath = RecordingPath,
                    MaximumQueueMessages = maximumQueueMessages,
                    MaximumQueueBytes = (long)maximumQueueMegabytes * 1024 * 1024,
                    ShutdownTimeoutMilliseconds = shutdownTimeoutMilliseconds
                });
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
            var diagnostics = _output?.Diagnostics
                              ?? default(RerunOutputDiagnostics);
            var state = diagnostics.IsFaulted
                ? FoxRunTransportObservedState.Failed
                : diagnostics.IsRunning
                    ? FoxRunTransportObservedState.Ready
                    : FoxRunTransportObservedState.Stopped;
            var diagnostic = string.IsNullOrEmpty(diagnostics.LastError)
                ? (FoxRunTransportDiagnostic?)null
                : new FoxRunTransportDiagnostic(
                    "RERUN_OUTPUT",
                    diagnostics.LastError);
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
                        observedContractCount: 1,
                        readyContractCount:
                            state == FoxRunTransportObservedState.Ready ? 1 : 0,
                        failedContractCount:
                            state == FoxRunTransportObservedState.Failed ? 1 : 0,
                        diagnostic)
                    : FoxRunTransportDirectionStatus.Unselected(
                        FoxRunTransportDirection.Publish),
                FoxRunTransportDirectionStatus.Unselected(
                    FoxRunTransportDirection.Subscribe));
        }

        public FoxRunTransportPublishResult Publish(
            in FoxRunTransportPublishRoute route)
        {
            if (_output == null)
                return FoxRunTransportPublishResult.Unavailable(
                    "Rerun transport session has ended.");
            if (!string.Equals(
                    route.MessageEncoding,
                    "scalar",
                    StringComparison.Ordinal)
                || route.Payload.Length != sizeof(double))
            {
                return FoxRunTransportPublishResult.Rejected(
                    "FileOnly Rerun P1 accepts scalar payloads only.");
            }

            var value = BitConverter.ToDouble(route.Payload.ToArray(), 0);
            if (!RerunTimelineBuilder.TryBuild(
                    route.LogTimeNs,
                    route.Sequence,
                    out var snapshot,
                    out var reason))
            {
                return FoxRunTransportPublishResult.Rejected(reason);
            }
            var accepted = _output.WriteScalar(
                RerunEntityPathMapper.MapTopic(route.Topic),
                value,
                snapshot);
            return accepted
                ? FoxRunTransportPublishResult.Accepted()
                : FoxRunTransportPublishResult.Unavailable(
                    _output.Diagnostics.LastError);
        }

        public bool TryMap(
            in FoxRunOrdinaryPayloadRequest request,
            out FoxRunOrdinaryPayloadContribution contribution,
            out string reason)
        {
            contribution = default;
            reason = string.Empty;
            if (!(request.Value is byte)
                && !(request.Value is sbyte)
                && !(request.Value is short)
                && !(request.Value is ushort)
                && !(request.Value is int)
                && !(request.Value is uint)
                && !(request.Value is long)
                && !(request.Value is ulong)
                && !(request.Value is float)
                && !(request.Value is double))
            {
                reason = "Rerun scalar mapper requires a numeric value.";
                return false;
            }
            var value = Convert.ToDouble(request.Value);
            contribution = new FoxRunOrdinaryPayloadContribution(
                "rerun.scalar.double",
                BitConverter.GetBytes(value),
                "scalar",
                string.Empty);
            return true;
        }

        public FoxRunTransportSubscribeResult Subscribe(
            in FoxRunTransportSubscribeRoute route)
            => FoxRunTransportSubscribeResult.Rejected(
                "Rerun publish-only transport does not support Subscribe().");

        public void Dispose()
        {
            var output = _output;
            _output = null;
            output?.Dispose();
        }

        private static string CreateUniqueRecordingPath(
            string configuredPath,
            ulong generation)
        {
            var fullPath = Path.GetFullPath(configuredPath);
            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
                directory = Directory.GetCurrentDirectory();
            var stem = Path.GetFileNameWithoutExtension(fullPath);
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
