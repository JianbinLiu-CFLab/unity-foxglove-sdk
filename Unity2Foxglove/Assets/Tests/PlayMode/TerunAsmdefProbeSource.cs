using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Protocol;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    [FoxgloveSchema("terun.asmdef.Reading")]
    public sealed class TerunAsmdefReading
    {
        public float Value;
    }

    public sealed class TerunAsmdefRequest
    {
        public float Value;
    }

    public sealed class TerunAsmdefResponse
    {
        public bool Ok;
    }

    public sealed partial class TerunAsmdefProbeSource : MonoBehaviour
    {
        [Terun("/terun/asmdef/value")] private float _value = 1f;

        [TerunService("/terun/asmdef/reset", Type = "terun.asmdef.Reset")]
        private TerunAsmdefResponse Reset(TerunAsmdefRequest request)
        {
            _value = request.Value;
            return new TerunAsmdefResponse { Ok = true };
        }
    }
}
