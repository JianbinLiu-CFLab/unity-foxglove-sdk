// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks which publish rate a publisher uses.

using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunPublishRateTests
    {
        private const string PrefabPath = "Assets/RerunPublishRateTests.prefab";

        private GameObject _host;
        private RerunManager _manager;

        [SetUp]
        public void CreateHost()
        {
            _host = new GameObject("Rerun");
            _manager = _host.AddComponent<RerunManager>();
            _manager.DefaultPublishRateHz = 25f;
        }

        [TearDown]
        public void RemoveHost()
        {
            Object.DestroyImmediate(_host);
            AssetDatabase.DeleteAsset(PrefabPath);
        }

        private RerunTransformPublisher CreateFollowingPublisher()
        {
            var publisher = Undo.AddComponent<RerunTransformPublisher>(_host);
            publisher.Manager = _manager;
            return publisher;
        }

        [Test]
        public void NewComponentFollowsTheManager()
        {
            var publisher = CreateFollowingPublisher();
            Assert.AreEqual(RerunPublishRateSource.UseManagerDefault, publisher.PublishRateSource);
            Assert.AreEqual(25f, publisher.EffectivePublishRateHz);

            _manager.DefaultPublishRateHz = 5f;
            Assert.AreEqual(5f, publisher.EffectivePublishRateHz);
        }

        [Test]
        public void OldPrefabKeepsItsRate()
        {
            CreateFollowingPublisher().PublishRateHz = 30f;
            PrefabUtility.SaveAsPrefabAsset(_host, PrefabPath);
            var lines = File.ReadAllLines(PrefabPath);
            var oldLines = lines.Where(line => !line.Contains("_publishRateSource")).ToArray();
            Assert.AreEqual(lines.Length - 1, oldLines.Length);
            File.WriteAllLines(PrefabPath, oldLines);
            AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceUpdate);

            var loaded = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath).GetComponent<RerunTransformPublisher>();
            Assert.AreEqual(RerunPublishRateSource.OverrideLocal, loaded.PublishRateSource);
            Assert.AreEqual(30f, loaded.EffectivePublishRateHz);
        }

        [Test]
        public void RateSetInCodeWins()
        {
            var publisher = CreateFollowingPublisher();
            publisher.PublishRateHz = 4f;
            Assert.AreEqual(4f, publisher.EffectivePublishRateHz);

            publisher.PublishRateSource = RerunPublishRateSource.UseManagerDefault;
            Assert.AreEqual(25f, publisher.EffectivePublishRateHz);
        }

        [Test]
        public void PreflightShowsTheRateBeingEdited()
        {
            var serialized = new SerializedObject(CreateFollowingPublisher());
            Assert.AreEqual("Publish Rate: 25 Hz (~40 ms).", PreviewedRate(serialized));

            serialized.FindProperty("_publishRateSource").intValue = (int)RerunPublishRateSource.OverrideLocal;
            serialized.FindProperty("_publishRateHz").floatValue = 4f;
            Assert.AreEqual("Publish Rate: 4 Hz (~250 ms).", PreviewedRate(serialized));
        }

        [Test]
        public void PreflightShowsNoRateWhenTheManagerIsNotClear()
        {
            var publisher = CreateFollowingPublisher();
            publisher.Manager = null;
            var serialized = new SerializedObject(publisher);
            Assert.AreEqual("Publish Rate: 25 Hz (~40 ms).", PreviewedRate(serialized));

            var second = new GameObject("Second Rerun").AddComponent<RerunManager>();
            try
            {
                second.DefaultPublishRateHz = 5f;
                Assert.AreEqual("Publish Rate: set by the Manager.", PreviewedRate(serialized));
            }
            finally { Object.DestroyImmediate(second.gameObject); }
        }

        private static string PreviewedRate(SerializedObject serialized) => RerunInspectorDiagnostics
            .CollectPublisherDiagnostics(serialized, (RerunPublisherBase)serialized.targetObject)
            .Single(diagnostic => diagnostic.Message.StartsWith("Publish Rate:")).Message;
    }
}
