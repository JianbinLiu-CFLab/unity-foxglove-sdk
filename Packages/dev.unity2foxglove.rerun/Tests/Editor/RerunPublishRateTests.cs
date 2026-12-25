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
    }
}
