using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    public sealed class TerunHubProbeSource : MonoBehaviour, IFoxgloveLogSource,
        IFoxgloveInputSource, IFoxgloveOwnedInputSource
    {
        public const string InputTopic = "/phase223/input";
        private readonly TerunStream<byte> _stream = new();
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
            => new("/phase223/output", 0f, TerunPolicy.Change, 0f, TerunFlow.Publish,
                null, null, TerunEncoding.JSON, true, TerunDeliveryPolicy.ProviderDefault, false);
        public void FoxgloveLog_Publish(int index, FoxgloveManager manager, ulong nowNs)
        {
            if (LastFrame == Time.frameCount)
                DuplicateFrames++;
            LastFrame = Time.frameCount;
            Publishes++;
        }

        public int FoxgloveInput_TopicCount => 1;
        public FoxgloveInputTopicInfo FoxgloveInput_GetTopic(int index)
            => new(InputTopic, TerunEncoding.JSON, TerunFlow.Subscribe, null, null, true,
                true, TerunDeliveryPolicy.ProviderDefault, false, isStream: true);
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
