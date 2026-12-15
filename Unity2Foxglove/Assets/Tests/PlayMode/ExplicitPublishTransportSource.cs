using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    /// <summary>
    /// Loaded-scene publish contract that explicitly selects one transport for
    /// its own trigger-only topic, without inheriting the Manager selection.
    /// </summary>
    public sealed class ExplicitPublishTransportSource : MonoBehaviour, IFoxgloveLogSource
    {
        public string TransportId = string.Empty;

        public int FoxgloveLog_TopicCount => 1;

        public FoxgloveLogTopicInfo FoxgloveLog_GetTopic(int index)
            => new("/tests/ordinary-demand/explicit", 0f, FoxRunPolicy.Trigger, 0f, FoxRunFlow.Publish,
                new[] { TransportId }, null, FoxRunEncoding.JSON, true, FoxRunDeliveryPolicy.ProviderDefault, false);

        public void FoxgloveLog_Publish(int index, FoxgloveManager manager, ulong nowNs)
        {
        }
    }
}
