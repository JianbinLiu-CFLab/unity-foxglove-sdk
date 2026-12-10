using System;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Google.Protobuf;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Proto = global::Foxglove;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("ReplaySceneAdapterContract")]
    public sealed class ReplaySceneAdapterContractTests
    {
        private const string BaseColor = "_BaseColor";
        private const string UnrelatedProperty = "_Cutoff";
        private static readonly Vector3 InitialScale = new(2f, 3f, 4f);
        private GameObject _root;
        private Material _material;
        private Action<ReplayMessageContext> _receive;
        private ulong _logTimeNs;

        [SetUp]
        public void StartReplaySceneAdapter()
        {
            _root = new GameObject("Replay scene adapter contract");
            _root.transform.SetLocalPositionAndRotation(new Vector3(3f, 7f, 11f), Quaternion.Euler(15f, 30f, 45f));
            var adapter = _root.AddComponent<FoxgloveReplayObjectAdapter>();
            var receive = typeof(FoxgloveReplayObjectAdapter).GetMethod("OnReplayMessage", BindingFlags.Instance | BindingFlags.NonPublic);
            _receive = (Action<ReplayMessageContext>)receive.CreateDelegate(typeof(Action<ReplayMessageContext>), adapter);
            _logTimeNs = 1;
        }

        [TearDown]
        public void ReleaseReplaySceneAdapter()
        {
            Object.DestroyImmediate(_root);
            Object.DestroyImmediate(_material);
        }

        [Test]
        public void ExplicitProtobufFrameTransformsWithJsonLikePrefixSetLocalPose()
        {
            var target = AddReplayContractTarget(new string('a', 34));
            var transform = new Proto.FrameTransform
            {
                Timestamp = new Google.Protobuf.WellKnownTypes.Timestamp { Seconds = 1_700_000_000, Nanos = 123_456_789 },
                ParentFrameId = "world",
                ChildFrameId = target.name,
                Translation = new Proto.Vector3 { X = 1.5, Y = -2.25, Z = 0.75 },
                Rotation = new Proto.Quaternion { X = 0.1, Y = 0.2, Z = 0.3, W = 0.9 }
            };
            var message = new Proto.FrameTransforms();
            message.Transforms.Add(transform);
            var payload = message.ToByteArray();
            Assert.That(payload[..2], Is.EqualTo(new byte[] { 0x0a, 0x7b }));
            Assert.That(Proto.FrameTransforms.Parser.ParseFrom(payload).Transforms[0], Is.EqualTo(transform));

            DeliverReplayContractPayload("PrOtObUf", "foxglove.FrameTransforms", "/tf", payload);

            var error = ReplayPoseError.Measure(new Vector3(1.5f, -2.25f, 0.75f),
                new Quaternion(0.1f, 0.2f, 0.3f, 0.9f), target.localPosition, target.localRotation);
            Assert.That(error.IsWithinTolerance, Is.True, $"Local pose was {target.localPosition}, {target.localRotation}");
        }

        [Test]
        public void ExplicitJsonRecoversAfterMalformedMessage()
        {
            var target = AddReplayContractTarget("replay_contract_json");
            LogAssert.Expect(LogType.Warning, new Regex(@"\[Foxglove Replay\].*replay channel 1 .*Newtonsoft\.Json\.JsonReaderException"));
            DeliverReplayContractPayload("json", "foxglove.FrameTransform", "/tf", Encoding.UTF8.GetBytes("["));
            Assert.That(target.localPosition, Is.EqualTo(Vector3.zero));

            DeliverReplayContractPayload("json", "foxglove.FrameTransform", "/tf", JsonReplayContractFrame(target.name, 3));
            Assert.That(target.localPosition, Is.EqualTo(new Vector3(3f, 0f, 0f)));
        }

        [Test]
        public void ExplicitProtobufRecoversAfterMalformedMessage()
        {
            var target = AddReplayContractTarget("replay_contract_proto");
            LogAssert.Expect(LogType.Warning, new Regex(@"\[Foxglove Replay\].*replay channel 1 .*Google\.Protobuf\.InvalidProtocolBufferException"));
            var json = Encoding.UTF8.GetBytes($"{{\"child_frame_id\":\"{target.name}\",\"translation\":{{\"x\":19}}}}");
            DeliverReplayContractPayload("protobuf", "foxglove.FrameTransform", "/tf", json);
            Assert.That(target.localPosition, Is.EqualTo(Vector3.zero));

            DeliverReplayContractPayload("protobuf", "foxglove.FrameTransform", "/tf", ProtoReplayContractFrame(target.name, 4));
            Assert.That(target.localPosition, Is.EqualTo(new Vector3(4f, 0f, 0f)));
        }

        [Test]
        public void MissingEncodingReadsLegacyJsonAndProtobuf()
        {
            var target = AddReplayContractTarget("replay_contract_legacy");
            DeliverReplayContractPayload("", "", "/tf", JsonReplayContractFrame(target.name, 5));
            Assert.That(target.localPosition, Is.EqualTo(new Vector3(5f, 0f, 0f)));

            DeliverReplayContractPayload("", "", "/tf", ProtoReplayContractFrame(target.name, 6));
            Assert.That(target.localPosition, Is.EqualTo(new Vector3(6f, 0f, 0f)));
        }

        [TestCase("json")]
        [TestCase("protobuf")]
        public void ScenePrimitivesApplyExplicitZeroDimensions(string encoding)
        {
            var (cube, model) = AddReplayContractScaleTargets();
            DeliverReplayContractDimensions(encoding, cube.name, model.name, "{\"x\":0,\"y\":0,\"z\":0}", new Proto.Vector3());

            Assert.That((cube.localScale, model.localScale), Is.EqualTo((Vector3.zero, Vector3.zero)), "Cube size and Model scale");
        }

        [TestCase("json")]
        [TestCase("protobuf")]
        public void ScenePrimitivesPreserveScaleWhenDimensionsAreMissing(string encoding)
        {
            var (cube, model) = AddReplayContractScaleTargets();
            DeliverReplayContractDimensions(encoding, cube.name, model.name, null, null);

            Assert.That((cube.localScale, model.localScale), Is.EqualTo((InitialScale, InitialScale)), "Cube size and Model scale");
        }

        [TestCase("{}")]
        [TestCase("{\"x\":0,\"z\":0}")]
        [TestCase("{\"x\":0,\"y\":null,\"z\":0}")]
        [TestCase("{\"x\":1,\"z\":3}")]
        public void JsonScenePrimitivesPreserveScaleWhenDimensionsAreIncomplete(string jsonVector)
        {
            var (cube, model) = AddReplayContractScaleTargets();
            DeliverReplayContractDimensions("json", cube.name, model.name, jsonVector, null);

            Assert.That((cube.localScale, model.localScale), Is.EqualTo((InitialScale, InitialScale)), "Cube size and Model scale");
        }

        [TestCase("json", false)]
        [TestCase("json", true)]
        [TestCase("protobuf", false)]
        [TestCase("protobuf", true)]
        public void ModelColorOverrideRestoresBaseline(string encoding, bool baselineFromPropertyBlock)
        {
            var renderer = AddReplayContractRenderer();
            var original = baselineFromPropertyBlock ? Color.cyan : _material.GetColor(BaseColor);
            var block = new MaterialPropertyBlock();
            if (baselineFromPropertyBlock)
            {
                block.SetColor(BaseColor, original);
                renderer.SetPropertyBlock(block);
            }

            DeliverReplayContractColors(encoding, renderer.name, false);
            Assert.That(ReadReplayContractColor(renderer, block), Is.EqualTo(original), "Model starts with override disabled");

            DeliverReplayContractColors(encoding, renderer.name, true);
            Assert.That(ReadReplayContractColor(renderer, block), Is.EqualTo(Color.red), "Model tint when override is enabled");
            block.SetFloat(UnrelatedProperty, 0.75f);
            renderer.SetPropertyBlock(block);

            DeliverReplayContractColors(encoding, renderer.name, false);
            Assert.That(ReadReplayContractColor(renderer, block), Is.EqualTo(original), "Disabling the tint restores the prior color");
            Assert.That(block.GetFloat(UnrelatedProperty), Is.EqualTo(0.75f));
            Assert.That(renderer.sharedMaterial, Is.SameAs(_material));
            Assert.That(_material.GetColor(BaseColor), Is.EqualTo(Color.green));
            Assert.That(block.HasColor(BaseColor), Is.EqualTo(baselineFromPropertyBlock));

            _material.SetColor(BaseColor, Color.yellow);
            Assert.That(ReadReplayContractColor(renderer, block), Is.EqualTo(baselineFromPropertyBlock ? original : Color.yellow),
                "Restored color inheritance follows changes to the shared material");
        }

        [TestCase("json")]
        [TestCase("protobuf")]
        public void ModelWithoutOverrideLeavesCubeColorOnTheSameTarget(string encoding)
        {
            var renderer = AddReplayContractRenderer();
            var block = new MaterialPropertyBlock();
            DeliverReplayContractColors(encoding, renderer.name, true);
            Assert.That(ReadReplayContractColor(renderer, block), Is.EqualTo(Color.red));

            DeliverReplayContractColors(encoding, renderer.name, false, withCube: true);
            Assert.That(ReadReplayContractColor(renderer, block), Is.EqualTo(new Color(0f, 0f, 1f, 0f)), "Cube blue with explicit zero alpha");
            Assert.That(renderer.transform.localScale, Is.EqualTo(new Vector3(8f, 9f, 10f)), "Model scale follows the Cube on the same target");
        }

        private Transform AddReplayContractTarget(string name)
        {
            var target = new GameObject(name).transform;
            target.SetParent(_root.transform, false);
            return target;
        }

        private (Transform cube, Transform model) AddReplayContractScaleTargets()
        {
            var cube = AddReplayContractTarget("replay_contract_cube");
            var model = AddReplayContractTarget("replay_contract_model");
            cube.localScale = InitialScale;
            model.localScale = InitialScale;
            return (cube, model);
        }

        private Renderer AddReplayContractRenderer()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(shader, Is.Not.Null);
            _material = new Material(shader);
            _material.SetColor(BaseColor, Color.green);
            var renderer = AddReplayContractTarget("replay_contract_renderer").gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _material;
            return renderer;
        }

        private void DeliverReplayContractDimensions(string encoding, string cubeId, string modelId, string jsonVector, Proto.Vector3 protoVector)
        {
            var size = jsonVector == null ? "" : $"\"size\":{jsonVector}";
            var scale = jsonVector == null ? "" : $"\"scale\":{jsonVector}";
            var json = $"{{\"entities\":[{{\"id\":\"{cubeId}\",\"cubes\":[{{{size}}}]}},{{\"id\":\"{modelId}\",\"models\":[{{{scale}}}]}}]}}";
            var cube = new Proto.SceneEntity { Id = cubeId, Cubes = { new Proto.CubePrimitive { Size = protoVector } } };
            var model = new Proto.SceneEntity { Id = modelId, Models = { new Proto.ModelPrimitive { Scale = protoVector } } };
            DeliverReplayContractScene(encoding, json, cube, model);
        }

        private void DeliverReplayContractColors(string encoding, string id, bool overrideColor, bool withCube = false)
        {
            var flag = overrideColor ? "true" : "false";
            var cubeJson = withCube ? ",\"cubes\":[{\"size\":{\"x\":5,\"y\":6,\"z\":7},\"color\":{\"r\":0,\"g\":0,\"b\":1,\"a\":0}}]" : "";
            var json = $"{{\"entities\":[{{\"id\":\"{id}\",\"models\":[{{\"scale\":{{\"x\":8,\"y\":9,\"z\":10}},\"override_color\":{flag},\"color\":{{\"r\":1,\"g\":0,\"b\":0,\"a\":1}}}}]{cubeJson}}}]}}";
            var entity = new Proto.SceneEntity { Id = id };
            entity.Models.Add(new Proto.ModelPrimitive
            {
                Scale = new Proto.Vector3 { X = 8, Y = 9, Z = 10 },
                Color = new Proto.Color { R = 1, A = 1 },
                OverrideColor = overrideColor
            });
            if (withCube)
            {
                entity.Cubes.Add(new Proto.CubePrimitive
                {
                    Size = new Proto.Vector3 { X = 5, Y = 6, Z = 7 },
                    Color = new Proto.Color { B = 1 }
                });
            }
            DeliverReplayContractScene(encoding, json, entity);
        }

        private void DeliverReplayContractScene(string encoding, string json, params Proto.SceneEntity[] entities)
        {
            var scene = new Proto.SceneUpdate();
            scene.Entities.AddRange(entities);
            var payload = encoding == "json" ? Encoding.UTF8.GetBytes(json) : scene.ToByteArray();
            DeliverReplayContractPayload(encoding, "foxglove.SceneUpdate", "/scene", payload);
        }

        private static Color ReadReplayContractColor(Renderer renderer, MaterialPropertyBlock block)
        {
            renderer.GetPropertyBlock(block);
            return block.HasColor(BaseColor) ? block.GetColor(BaseColor) : renderer.sharedMaterial.GetColor(BaseColor);
        }

        private static byte[] JsonReplayContractFrame(string id, int x)
            => Encoding.UTF8.GetBytes($"\n{{\"child_frame_id\":\"{id}\",\"translation\":{{\"x\":{x}}}}}");

        private static byte[] ProtoReplayContractFrame(string id, int x)
            => new Proto.FrameTransform { ChildFrameId = id, Translation = new Proto.Vector3 { X = x } }.ToByteArray();

        private void DeliverReplayContractPayload(string encoding, string schema, string topic, byte[] payload)
            => _receive(new ReplayMessageContext(1, topic, encoding, schema, encoding, _logTimeNs++, 1, payload, 1));
    }
}
