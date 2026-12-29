using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    /// <summary>Topic that goes to the outputs selected on the Manager. Counts every read.</summary>
    public sealed partial class SharedCaptureSource : MonoBehaviour
    {
        public const string Topic = "/tests/output/shared";
        public int Reads { get; private set; }

        [Terun(Topic, Policy = TerunPolicy.Trigger, Encoding = TerunEncoding.JSON)]
        private int SharedValue => ++Reads;
    }
}
