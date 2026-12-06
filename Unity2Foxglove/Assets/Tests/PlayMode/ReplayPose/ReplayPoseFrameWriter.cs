using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    [DefaultExecutionOrder(-100)]
    public sealed class ReplayPoseFrameWriter : MonoBehaviour
    {
        private int _firstFrame = -1;
        private int _stamp;
        private Transform _driftTarget;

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

        private void LateUpdate()
        {
            var frame = Time.frameCount;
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
