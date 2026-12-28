using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    /// <summary>Topic that names its outputs itself. Counts every read.</summary>
    public sealed partial class ExplicitCaptureSource : MonoBehaviour
    {
        public const string Topic = "/tests/output/explicit";
        public int Reads { get; private set; }

        [Terun(Topic, Policy = TerunPolicy.Trigger, Encoding = TerunEncoding.JSON,
            PublishTransportIds = new[] { FoxgloveWebSocketTransport.Id, TransportOutputProbe.ExplicitId })]
        private int ExplicitValue => ++Reads;
    }
}
