using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    public sealed partial class BridgeAsmdefProbeSource : MonoBehaviour
    {
        [Terun(
            "/terun/asmdef/bridge",
            Mode = TerunFlow.Subscribe,
            SubscribeTransportId = Ros2BridgeTransportProvider.ProviderId)]
        private Foxglove.Log _incoming = new Foxglove.Log();
    }
}
