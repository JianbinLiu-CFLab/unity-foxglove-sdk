// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Defines options for the headless Rerun output facade.

#nullable enable

using System;
using System.Threading;
using Unity.RerunSDK.Transport.Grpc;

namespace Unity.RerunSDK.Core
{
    public sealed class RerunOutputSessionOptions
    {
        public RerunOutputMode OutputMode { get; set; } = RerunOutputMode.FileOnly;
        public string GrpcEndpoint { get; set; } = "rerun+http://127.0.0.1:9876/proxy";
        public string? AuthToken { get; set; }
        public string? ExpectedServerCertSha256 { get; set; }
        public bool AllowInsecureRemoteEndpoint { get; set; }
        public bool Reconnect { get; set; } = true;
        public int ConnectTimeoutMilliseconds { get; set; } = 3000;
        public int ReconnectDelayMilliseconds { get; set; } = 1000;
        public int WriteTimeoutMilliseconds { get; set; } = 3000;
        public int MaximumLiveQueueMessages { get; set; } = 256;
        public long MaximumLiveQueueBytes { get; set; } = 16 * 1024 * 1024;
        public long MaximumLiveMessageBytes { get; set; } = 4 * 1024 * 1024;
        public string ApplicationId { get; set; } = "unity2rerun";
        public string RrdPath { get; set; } = string.Empty;
        /// <summary>Adds a number to the file name instead of replacing a file that exists.</summary>
        internal bool KeepExistingFiles { get; set; }
        public RerunRecordingCompression RecordingCompression { get; set; }
        /// <summary>Writes the Unity axis directions on the <c>world</c> entity of every output.</summary>
        public bool WriteViewCoordinates { get; set; }
        public int MaximumQueueMessages { get; set; } = 256;
        public long MaximumQueueBytes { get; set; } = 16 * 1024 * 1024;
        public int ShutdownTimeoutMilliseconds { get; set; } = 1000;
        /// <summary>The longest time a small row waits, so that the file stores it with other rows.</summary>
        internal int RowDelayMilliseconds { get; set; } = 200;

        /// <summary>Starts or finds a Viewer on a background thread and returns its endpoint.</summary>
        internal Func<CancellationToken, RerunGrpcEndpoint>? PrepareLiveEndpoint { get; set; }

        internal RerunOutputSessionOptions Snapshot() => (RerunOutputSessionOptions)MemberwiseClone();

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(ApplicationId))
                throw new ArgumentException(
                    "Application ID cannot be empty.",
                    nameof(ApplicationId));
            if (OutputMode != RerunOutputMode.FileOnly && OutputMode != RerunOutputMode.LiveOnly
                && OutputMode != RerunOutputMode.FileAndLive)
                throw new ArgumentOutOfRangeException(nameof(OutputMode));
            if (OutputMode != RerunOutputMode.FileOnly)
            {
                if (MaximumLiveQueueMessages <= 0)
                    throw new ArgumentOutOfRangeException(nameof(MaximumLiveQueueMessages));
                if (MaximumLiveQueueBytes < 1024)
                    throw new ArgumentOutOfRangeException(nameof(MaximumLiveQueueBytes));
                if (MaximumLiveMessageBytes < 1024)
                    throw new ArgumentOutOfRangeException(nameof(MaximumLiveMessageBytes));
            }
            if (OutputMode != RerunOutputMode.LiveOnly && string.IsNullOrWhiteSpace(RrdPath))
                throw new ArgumentException(
                    "RRD path cannot be empty.",
                    nameof(RrdPath));
            if (MaximumQueueMessages <= 0)
                throw new ArgumentOutOfRangeException(nameof(MaximumQueueMessages));
            if (MaximumQueueBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(MaximumQueueBytes));
            if (ShutdownTimeoutMilliseconds <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(ShutdownTimeoutMilliseconds));
        }
    }
}
