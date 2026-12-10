// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Serializable]
    internal sealed class ReplayPoseReadinessTrace
    {
        public string workload;
        public string row;
        public string fixtureSha256;
        public long timestampFrequency = Stopwatch.Frequency;
        public long requestedNs;
        public long targetNs;
        public long sequence;
        public string scope;
        public string admissionId;
        public string replaySession;
        public int fixtureGeneration;
        public int batchCount;
        public string identity = "unscorable";
        public string identityProblem;
        public string verificationProblem;
        public int dispatchSeenFrame = -1;
        public int scriptDriftFrame = -1;
        public long postTick;
        public long deadlineTick;
        public long[] declarationTicks = new long[4];
        public bool postPendingAtM0;
        public int pollIntervalMs;
        public int writerWorkMs;
        public int postDelayMs;
        public ReplayPoseReadinessPose[] sentinels = Array.Empty<ReplayPoseReadinessPose>();
        public List<ReplayPoseReadinessExchange> http = new();
        public List<ReplayPoseReadinessFrame> frames = new();
        public List<ReplayPoseReadinessFrame> verificationFrames = new();

        internal long RecordExchange(string stage, ReplayPoseCursor cursor, string requestBody = null)
        {
            var observed = Stopwatch.GetTimestamp();
            http.Add(new ReplayPoseReadinessExchange
            {
                stage = stage,
                requestedTick = cursor.RequestTimestamp,
                responseTick = cursor.ResponseTimestamp,
                observedTick = observed,
                status = cursor.Status,
                requestBody = requestBody,
                body = cursor.Response
            });
            return observed;
        }
    }

    [Serializable]
    internal sealed class ReplayPoseReadinessExchange
    {
        public string stage;
        public long requestedTick;
        public long responseTick;
        public long observedTick;
        public int status;
        public string requestBody;
        public string body;
    }

    [Serializable]
    internal sealed class ReplayPoseReadinessFrame
    {
        public long tick;
        public int frame;
        public int writerFrame;
        public int writerStamp;
        public int observerStamp;
        public double frameTimeMs;
        public long priorMainThreadNs;
        public long priorGcBytes;
        public ReplayPoseReadinessPose[] poses;

        internal ReplayPoseReadinessFrame(ReplayPoseFrame reading, double frameMs = -1,
            long mainThreadNs = -1, long gcBytes = -1)
        {
            tick = reading.Timestamp;
            frame = reading.Frame;
            writerFrame = reading.WriterFrame;
            writerStamp = reading.WriterStamp;
            observerStamp = reading.ObserverStamp;
            frameTimeMs = frameMs;
            priorMainThreadNs = mainThreadNs;
            priorGcBytes = gcBytes;
            poses = Array.ConvertAll(reading.Poses, pose => new ReplayPoseReadinessPose(pose));
        }
    }

    [Serializable]
    internal sealed class ReplayPoseReadinessPose
    {
        public int target;
        public int parent;
        public Vector3 position;
        public Quaternion rotation;

        internal ReplayPoseReadinessPose(ReplayPoseReading reading)
        {
            target = reading.TargetId;
            parent = reading.ParentId;
            position = reading.Position;
            rotation = reading.Rotation;
        }
    }
}
