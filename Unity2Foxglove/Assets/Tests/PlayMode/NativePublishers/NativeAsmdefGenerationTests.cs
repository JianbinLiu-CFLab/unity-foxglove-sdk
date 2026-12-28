using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    [Category("TerunAsmdef")]
    public sealed class NativeAsmdefGenerationTests
    {
        [Test]
        public void NativeSubscriberInAsmdefGetsABinding()
        {
            var gameObject = new GameObject("NativeAsmdefProbe");
            try
            {
                Component source = gameObject.AddComponent<NativeAsmdefProbeSource>();

                Assert.That(source, Is.InstanceOf<ITerunRos2SubscriptionSource>());
                Assert.That(((ITerunRos2SubscriptionSource)source).TerunRos2SubscriptionCount, Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }
    }
}
