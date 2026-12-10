using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    public sealed class FoxRunHubProbeSource : MonoBehaviour, IFoxgloveLogSource,
        IFoxgloveInputSource, IFoxgloveOwnedInputSource
    {
        public const string InputTopic = "/phase223/input";
        private readonly FoxRunStream<byte> _stream = new();
        public readonly List<byte> Applied = new();
        public int LastFrame = -1;
        public int Publishes;
        public int DuplicateFrames;
        public int Staged;
        public int Released;
        public int Acquired;
        public int Cleared;

        public int FoxgloveLog_TopicCount => 1;
        public FoxgloveLogTopicInfo FoxgloveLog_GetTopic(int index)
            => new("/phase223/output", 0f, FoxRunPolicy.Change, 0f, FoxRunFlow.Publish,
                null, null, FoxRunEncoding.JSON, true, FoxRunDeliveryPolicy.ProviderDefault, false);
        public void FoxgloveLog_Publish(int index, FoxgloveManager manager, ulong nowNs)
        {
            if (LastFrame == Time.frameCount)
                DuplicateFrames++;
            LastFrame = Time.frameCount;
            Publishes++;
        }

        public int FoxgloveInput_TopicCount => 1;
        public FoxgloveInputTopicInfo FoxgloveInput_GetTopic(int index)
            => new(InputTopic, FoxRunEncoding.JSON, FoxRunFlow.Subscribe, null, null, true,
                true, FoxRunDeliveryPolicy.ProviderDefault, false, isStream: true);
        public bool FoxgloveInput_TryAcquireOwned(int index, out string error)
        {
            Acquired++;
            error = string.Empty;
            return true;
        }
        public bool FoxgloveInput_TryStage(int index, byte[] payload, string encoding, out string error)
        {
            Staged++;
            error = string.Empty;
            return _stream.TryEnqueueOwned(payload[0], _ => Released++);
        }
        public int FoxgloveInput_Flush(double now, int rate)
            => _stream.Drain(value => Applied.Add(value));
        public void FoxgloveInput_ClearOwned(int index)
        {
            Cleared++;
            _stream.Clear();
        }
    }
}
