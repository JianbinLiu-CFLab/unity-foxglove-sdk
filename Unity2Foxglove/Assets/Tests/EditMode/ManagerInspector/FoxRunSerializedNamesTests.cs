// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEditor;
using UnityEngine;

namespace Unity2Foxglove.Tests.EditMode.ManagerInspector
{
    /// <summary>Scenes and prefabs saved by version 1.9 hold the manager settings under their FoxRun names.</summary>
    [Category("TerunMigration")]
    public sealed class FoxRunSerializedNamesTests
    {
        private const string PrefabPath = "Assets/FoxRunSerializedNamesFixture.prefab";

        [TearDown]
        public void DeleteOldPrefab() => AssetDatabase.DeleteAsset(PrefabPath);

        [Test]
        public void ManagerSavedWithFoxRunNamesKeepsItsSettings()
        {
            using var manager = new SerializedObject(LoadManagerSavedAs(
                ("_defaultTerunEncoding", "_defaultFoxRunWireEncoding", "1"),
                ("_defaultTerunPublishEncoding", "_defaultFoxRunPublishEncoding", "3"),
                ("_defaultTerunSubscriptionEncoding", "_defaultFoxRunSubscriptionEncoding", "2"),
                ("_enableTerunInbound", "_enableFoxRunInbound", "0"),
                ("_allowRemoteTerunInboundWithSharedToken", "_allowRemoteFoxRunInboundWithSharedToken", "1"),
                ("_terunInboundMaxPayloadBytes", "_foxRunInboundMaxPayloadBytes", "4321"),
                ("_terunInboundMaxMessagesPerSecondPerTopic", "_foxRunInboundMaxMessagesPerSecondPerTopic", "17"),
                ("_terunDefaultSubscribeRateHz", "_foxRunDefaultSubscribeRateHz", "23"),
                ("_terunPublishTransportIds", "_foxRunPublishTransportIds", "\n  - first.transport\n  - second.transport"),
                ("_terunSubscribeTransportId", "_foxRunSubscribeTransportId", "second.transport"),
                ("_terunPolicySerializationVersion", "_foxRunPolicySerializationVersion", null)));

            Assert.That(manager.FindProperty("_defaultTerunEncoding").intValue, Is.EqualTo(1));
            Assert.That(manager.FindProperty("_defaultTerunPublishEncoding").intValue, Is.EqualTo(3));
            Assert.That(manager.FindProperty("_defaultTerunSubscriptionEncoding").intValue, Is.EqualTo(2));
            Assert.That(manager.FindProperty("_enableTerunInbound").boolValue, Is.False);
            Assert.That(manager.FindProperty("_allowRemoteTerunInboundWithSharedToken").boolValue, Is.True);
            Assert.That(manager.FindProperty("_terunInboundMaxPayloadBytes").intValue, Is.EqualTo(4321));
            Assert.That(manager.FindProperty("_terunInboundMaxMessagesPerSecondPerTopic").intValue, Is.EqualTo(17));
            Assert.That(manager.FindProperty("_terunDefaultSubscribeRateHz").intValue, Is.EqualTo(23));
            Assert.That(manager.FindProperty("_terunSubscribeTransportId").stringValue, Is.EqualTo("second.transport"));
            var transports = manager.FindProperty("_terunPublishTransportIds");
            Assert.That(transports.arraySize, Is.EqualTo(2));
            Assert.That(transports.GetArrayElementAtIndex(0).stringValue, Is.EqualTo("first.transport"));
            Assert.That(transports.GetArrayElementAtIndex(1).stringValue, Is.EqualTo("second.transport"));
        }

        [TestCase("_defaultTerunEncoding", "_defaultFoxRunEncoding", 3)]
        [TestCase("_terunDefaultSubscribeRateHz", "_foxRunDefaultApplyRateHz", 29)]
        public void ManagerSavedWithAnEarlierNameKeepsItsSetting(string current, string old, int value)
        {
            using var manager = new SerializedObject(LoadManagerSavedAs((current, old, value.ToString())));

            Assert.That(manager.FindProperty(current).intValue, Is.EqualTo(value));
        }

        private static FoxgloveManager LoadManagerSavedAs(params (string Current, string Old, string Value)[] settings)
        {
            var owner = new GameObject("Old Manager");
            owner.SetActive(false);
            owner.AddComponent<FoxgloveManager>();
            PrefabUtility.SaveAsPrefabAsset(owner, PrefabPath);
            Object.DestroyImmediate(owner);
            var text = File.ReadAllText(PrefabPath);
            foreach (var (current, old, value) in settings)
            {
                var saved = new Regex("^  " + current + ":(.*(?:\\n  - .*)*)$", RegexOptions.Multiline);
                Assert.That(saved.Matches(text).Count, Is.EqualTo(1), current);
                text = saved.Replace(text, match => "  " + old + ":" + (value == null ? match.Groups[1].Value : " " + value));
            }
            File.WriteAllText(PrefabPath, text);
            AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath).GetComponent<FoxgloveManager>();
        }
    }
}
