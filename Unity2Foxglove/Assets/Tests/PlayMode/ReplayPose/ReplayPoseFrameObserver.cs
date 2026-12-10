using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    internal readonly struct ReplayPoseFrame
    {
        internal readonly int Frame;
        internal readonly int WriterFrame;
        internal readonly int WriterStamp;
        internal readonly int ObserverStamp;
        internal readonly ReplayPoseReading[] Poses;
        internal readonly long Timestamp;

        internal ReplayPoseFrame(int frame, int writerFrame, int writerStamp, int observerStamp,
            ReplayPoseReading[] poses, long timestamp = 0)
        {
            Frame = frame;
            WriterFrame = writerFrame;
            WriterStamp = writerStamp;
            ObserverStamp = observerStamp;
            Poses = poses;
            Timestamp = timestamp;
        }

        private bool IsOrderedAt(int frame) =>
            Frame == frame && WriterFrame == Frame && WriterStamp > 0 && WriterStamp < ObserverStamp;

        internal static bool IsOrderedPair(IReadOnlyList<ReplayPoseFrame> frames, int seenFrame) =>
            frames.Count == 2 && frames[0].IsOrderedAt(seenFrame + 1) && frames[1].IsOrderedAt(seenFrame + 2)
            && frames[0].ObserverStamp < frames[1].WriterStamp;
    }

    [DefaultExecutionOrder(100)]
    public sealed class ReplayPoseFrameObserver : MonoBehaviour
    {
        private readonly List<ReplayPoseFrame> _frames = new(2);
        private int _firstFrame = -1;
        private ReplayPoseFrameWriter _writer;
        private Transform[] _targets;
        private Action _afterFirstRead;
        private Action<ReplayPoseFrame> _readinessObserver;

        internal IReadOnlyList<ReplayPoseFrame> Frames => _frames;

        internal void ArmReplayPoseObservation(
            int seenFrame, ReplayPoseFrameWriter writer, Transform[] targets, Action afterFirstRead)
        {
            _firstFrame = seenFrame + 1;
            _writer = writer;
            _targets = targets;
            _afterFirstRead = afterFirstRead;
            _frames.Clear();
        }

        internal void StopReplayPoseObservation()
        {
            _firstFrame = -1;
            _writer = null;
            _targets = null;
            _afterFirstRead = null;
            _readinessObserver = null;
        }

        internal void ObserveReplayReadinessFrames(ReplayPoseFrameWriter writer, Transform[] targets,
            Action<ReplayPoseFrame> observer)
        {
            _writer = writer;
            _targets = targets;
            _readinessObserver = observer;
        }

        private void LateUpdate()
        {
            var frame = Time.frameCount;
            if (_readinessObserver == null && (_firstFrame < 0 || (frame != _firstFrame && frame != _firstFrame + 1)))
                return;

            var timestamp = Stopwatch.GetTimestamp();
            var readings = Array.ConvertAll(_targets, target => new ReplayPoseReading(target));
            var sample = new ReplayPoseFrame(frame, _writer.WrittenFrame, _writer.WriterStamp,
                _writer.NextReplayPoseStamp(), readings, timestamp);
            if (_readinessObserver != null)
            {
                _readinessObserver(sample);
                return;
            }
            _frames.Add(sample);
            if (frame == _firstFrame)
                _afterFirstRead?.Invoke();
            if (_frames.Count == 2)
                StopReplayPoseObservation();
        }
    }
}
