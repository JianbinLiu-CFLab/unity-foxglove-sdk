// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Diagnostics
// Purpose: Provides a stable provider diagnostic identity.

using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport;

namespace Unity.FoxgloveSDK.Rerun
{
    public interface IRerunProviderDiagnosticsSource
    {
        RerunProviderDiagnosticsSnapshot OutputDiagnostics { get; }
    }

    public readonly struct RerunProviderDiagnosticsSnapshot
    {
        internal RerunProviderDiagnosticsSnapshot(ulong generation, RerunOutputSessionOptions options,
            RerunIngressPointBudget budget, RerunOutputSession output)
        {
            ApplicationId = options.ApplicationId;
            RecordingPath = options.RrdPath;
            RecordingCompression = options.RecordingCompression;
            GrpcEndpoint = options.GrpcEndpoint;
            Reconnect = options.Reconnect;
            MaximumQueueMessages = options.MaximumQueueMessages;
            MaximumQueueBytes = options.MaximumQueueBytes;
            ShutdownTimeoutMilliseconds = options.ShutdownTimeoutMilliseconds;
            MaximumIngressPointsPerFrame = budget.Capacity;
            MaximumIngressPointsPerSecond = budget.PointsPerSecond;
            SessionGeneration = generation;
            Mode = options.OutputMode;
            File = output?.Diagnostics ?? default;
            Live = output?.LiveDiagnostics ?? default;
            LiveAccepted = output?.LiveAccepted ?? 0;
            LiveUnsent = output?.LiveUnsent ?? 0;
            LiveStopTimedOut = output?.LiveStopTimedOut ?? false;
        }

        public string ApplicationId { get; }
        public string RecordingPath { get; }
        public RerunRecordingCompression RecordingCompression { get; }
        public string GrpcEndpoint { get; }
        public bool Reconnect { get; }
        public int MaximumQueueMessages { get; }
        public long MaximumQueueBytes { get; }
        public int ShutdownTimeoutMilliseconds { get; }
        public int MaximumIngressPointsPerFrame { get; }
        public int MaximumIngressPointsPerSecond { get; }
        public ulong SessionGeneration { get; }
        public RerunOutputMode Mode { get; }
        public RerunOutputDiagnostics File { get; }
        public RerunTransportStatsSnapshot Live { get; }
        public long LiveAccepted { get; }
        public long LiveUnsent { get; }
        public bool LiveStopTimedOut { get; }
        public string LastError => !string.IsNullOrEmpty(File.LastError) ? File.LastError
            : LiveStopTimedOut ? "Live stream shutdown timed out." : Live.LastError ?? string.Empty;
    }

    public static class RerunProviderDiagnostics
    {
        public const string ProviderId = "unity2foxglove.rerun";
        public const string SubscribeUnsupported = "RERUN_SUBSCRIBE_UNSUPPORTED";
        public const string ScalarOnly = "RERUN_P1_SCALAR_ONLY";
    }
}
