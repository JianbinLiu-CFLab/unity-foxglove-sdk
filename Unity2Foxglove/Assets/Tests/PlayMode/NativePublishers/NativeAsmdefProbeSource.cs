using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    public sealed partial class NativeAsmdefProbeSource : MonoBehaviour
    {
        [Terun(
            "/terun/asmdef/native",
            Mode = TerunFlow.Subscribe,
            SubscribeTransportId = TerunRos2TransportProvider.IdValue)]
        private std_msgs.msg.String _incoming;
    }
}
