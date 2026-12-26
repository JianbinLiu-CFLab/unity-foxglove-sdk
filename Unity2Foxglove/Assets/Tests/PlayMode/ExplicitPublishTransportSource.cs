using Terun;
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
            => new("/tests/ordinary-demand/explicit", 0f, TerunPolicy.Trigger, 0f, TerunFlow.Publish,
                new[] { TransportId }, null, TerunEncoding.JSON, true, TerunDeliveryPolicy.ProviderDefault, false);

        public void FoxgloveLog_Publish(int index, FoxgloveManager manager, ulong nowNs)
        {
        }
    }
}
