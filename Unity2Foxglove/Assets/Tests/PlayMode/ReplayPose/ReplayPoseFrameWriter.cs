using System;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    [DefaultExecutionOrder(-100)]
    public sealed class ReplayPoseFrameWriter : MonoBehaviour
    {
        private int _firstFrame = -1;
        private int _stamp;
        private Transform _driftTarget;
        private Action<int> _readinessWriter;

        internal int WrittenFrame { get; private set; } = -1;
        internal int WriterStamp { get; private set; }

        internal void ArmReplayPoseFrames(int firstFrame, Transform driftTarget)
        {
            _firstFrame = firstFrame;
            _stamp = 0;
            _driftTarget = driftTarget;
            WrittenFrame = -1;
            WriterStamp = 0;
        }

        internal int NextReplayPoseStamp() => ++_stamp;

        internal void SetReplayReadinessWriter(Action<int> writer) => _readinessWriter = writer;

        private void LateUpdate()
        {
            var frame = Time.frameCount;
            if (_readinessWriter != null)
            {
                _readinessWriter(frame);
                WrittenFrame = frame;
                WriterStamp = NextReplayPoseStamp();
                return;
            }
            if (_firstFrame < 0 || (frame != _firstFrame && frame != _firstFrame + 1))
                return;

            if (frame == _firstFrame + 1 && _driftTarget != null)
                _driftTarget.localPosition += Vector3.right * 0.020f;

            WrittenFrame = frame;
            WriterStamp = NextReplayPoseStamp();
            if (frame == _firstFrame + 1)
            {
                _firstFrame = -1;
                _driftTarget = null;
            }
        }
    }
}
