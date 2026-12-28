using System;
using System.Linq;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Components.Publishing.MessagePack;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    /// <summary>
    /// This assembly references no Editor assembly, like a user-defined asmdef.
    /// </summary>
    [Category("TerunAsmdef")]
    public sealed class TerunAsmdefGenerationTests
    {
        private GameObject _object;

        [SetUp]
        public void CreateSource() => _object = new GameObject("TerunAsmdefProbe");

        [TearDown]
        public void DestroySource() => UnityEngine.Object.DestroyImmediate(_object);

        [Test]
        public void TerunMemberInAsmdefGetsAPublisher()
        {
            Component source = _object.AddComponent<TerunAsmdefProbeSource>();

            Assert.That(source, Is.InstanceOf<IFoxgloveLogSource>());
            var log = (IFoxgloveLogSource)source;
            Assert.That(log.FoxgloveLog_TopicCount, Is.EqualTo(1));
            Assert.That(log.FoxgloveLog_GetTopic(0).Topic, Is.EqualTo("/terun/asmdef/value"));
        }

        [Test]
        public void TerunServiceInAsmdefGetsADescriptor()
        {
            Component source = _object.AddComponent<TerunAsmdefProbeSource>();

            Assert.That(source, Is.InstanceOf<IFoxgloveServiceSource>());
            var names = ((IFoxgloveServiceSource)source).FoxgloveServices.Select(service => service.Name);
            Assert.That(names, Is.EqualTo(new[] { "/terun/asmdef/reset" }));
        }

        [TestCase(typeof(TerunAsmdefReading))]
        [TestCase(typeof(FoxgloveSystemInfoMessage))]
        public void FoxgloveSchemaTypeGetsAMessagePackCodec(Type type)
        {
            Assert.That(ComponentMessagePackCodecRegistry.TryGet(type, out var entry), Is.True);
            Assert.That(entry.IsAvailable, Is.True, entry.Diagnostic);
        }
    }
}
