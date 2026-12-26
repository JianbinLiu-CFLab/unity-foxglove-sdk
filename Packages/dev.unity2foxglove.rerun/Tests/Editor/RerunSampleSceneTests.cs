// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Records the sample scene once and checks that a replay finds all of its objects.

using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunSampleSceneTests
    {
        private static string SampleFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-sample-scene-tests");

        private Scene _sample;

        [SetUp]
        public void OpenSampleScene()
        {
            var path = AssetDatabase.FindAssets("CompleteScene t:Scene", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault();
            if (path == null) Assert.Ignore("The Complete Scene sample is not imported in this project.");
            _sample = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        }

        [TearDown]
        public void CloseSampleScene()
        {
            if (_sample.IsValid()) EditorSceneManager.CloseScene(_sample, removeScene: true);
            if (Directory.Exists(SampleFolder)) Directory.Delete(SampleFolder, recursive: true);
        }

        [Test]
        public void SampleSceneIsCompleteAndCanBeReplayed()
        {
            var objects = _sample.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
            CollectionAssert.IsEmpty(objects.Where(part => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(part.gameObject) > 0).Select(part => part.name));

            var manager = objects.Select(part => part.GetComponent<RerunManager>()).Single(found => found != null);
            var settings = new SerializedObject(manager);
            settings.FindProperty("_recordingDirectory").stringValue = SampleFolder;
            settings.ApplyModifiedPropertiesWithoutUndo();
            manager.StartRecording();
            foreach (var publisher in objects.SelectMany(part => part.GetComponents<RerunPublisherBase>())) publisher.PublishOnce();
            manager.StopRecording();

            var rows = RerunRecordedRow.RowsIn(manager.ResolvedOutputPath);
            var poses = rows.Where(row => row.HasColumn("Transform3D:translation")).Select(row => row.Path).ToList();
            CollectionAssert.IsSubsetOf(new[] { "world/Robot", "world/Robot/Arm/Forearm/LowerArm", "world/Robot/Eye", "world/Crate5" }, poses);
            CollectionAssert.AllItemsAreUnique(poses);
            Assert.AreEqual(8, rows.Count(row => row.HasColumn("Boxes3D:half_sizes")));
            Assert.AreEqual("world/Robot/Eye", rows.Single(row => row.HasColumn("Pinhole:resolution")).Path);

            var messages = RerunReplayCheck.StartAsync(manager.ResolvedOutputPath).GetAwaiter().GetResult().MessagesFor(manager);
            Assert.AreEqual(RerunInspectorDiagnosticSeverity.Info, messages.Single().Severity, string.Join(" ", messages.Select(message => message.Message)));
        }
    }
}
