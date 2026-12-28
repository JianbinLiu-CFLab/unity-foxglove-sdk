using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("TerunAsmdef")]
    public sealed class BridgeAsmdefGenerationTests
    {
        [Test]
        public void BridgeSubscriberInAsmdefGetsABinding()
        {
            var gameObject = new GameObject("BridgeAsmdefProbe");
            try
            {
                Component source = gameObject.AddComponent<BridgeAsmdefProbeSource>();

                Assert.That(source, Is.InstanceOf<ITerunBridgeGeneratedSubscribeSource>());
                Assert.That(((ITerunBridgeGeneratedSubscribeSource)source).TerunBridge_SubscribeBindingCount, Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }
    }
}
