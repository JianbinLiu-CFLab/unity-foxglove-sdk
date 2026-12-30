// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Records the sample scene and replays it.

using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunSampleSceneTests
    {
        private static string SampleFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-sample-scene-tests");

        // Entering and leaving Play reloads the scripts, so nothing is kept in fields.
        private static Scene Sample => SceneManager.GetSceneByName("CompleteScene");

        private static Transform[] SampleObjects
            => Sample.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();

        private static RerunManager SampleManager => SampleObjects.Select(part => part.GetComponent<RerunManager>()).Single(found => found != null);

        [SetUp]
        public void OpenSampleScene()
        {
            // Called again after entering Play.
            if (EditorApplication.isPlaying) return;
            var path = AssetDatabase.FindAssets("CompleteScene t:Scene", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault();
            if (path == null) Assert.Ignore("The Complete Scene sample is not imported in this project.");
            EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            var settings = new SerializedObject(SampleManager);
            settings.FindProperty("_recordingDirectory").stringValue = SampleFolder;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        [UnityTearDown]
        public IEnumerator CloseSampleScene()
        {
            if (EditorApplication.isPlaying) yield return new ExitPlayMode();
            if (Sample.IsValid()) EditorSceneManager.CloseScene(Sample, removeScene: true);
            if (Directory.Exists(SampleFolder)) Directory.Delete(SampleFolder, recursive: true);
        }

        [Test]
        public void SampleSceneIsCompleteAndCanBeReplayed()
        {
            var objects = SampleObjects;
            CollectionAssert.IsEmpty(objects.Where(part => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(part.gameObject) > 0).Select(part => part.name));

            var manager = SampleManager;
            manager.StartRecording();
            foreach (var publisher in objects.SelectMany(part => part.GetComponents<RerunPublisherBase>())) publisher.PublishOnce();
            manager.StopRecording();

            var rows = RerunRecordedRow.RowsIn(manager.ResolvedOutputPath);
            var poses = rows.Where(row => row.HasColumn("Transform3D:translation")).Select(row => row.Path).ToList();
            CollectionAssert.IsSubsetOf(new[] { "world/Robot", "world/Robot/Arm/Forearm/LowerArm", "world/Robot/Eye", "world/Crate5" }, poses);
            Assert.AreEqual(8, rows.Count(row => row.HasColumn("Boxes3D:half_sizes")));
            Assert.AreEqual("world/Robot/Eye", rows.Single(row => row.HasColumn("Pinhole:resolution")).Path);

            var messages = RerunReplayCheck.StartAsync(manager.ResolvedOutputPath).GetAwaiter().GetResult().MessagesFor(manager);
            Assert.AreEqual(RerunInspectorDiagnosticSeverity.Info, messages.Single().Severity, string.Join(" ", messages.Select(message => message.Message)));
        }

        [UnityTest]
        public IEnumerator RobotDrivesAroundAndIsReplayed()
        {
            yield return new EnterPlayMode();
            for (var start = Time.time; Time.time < start + 3;) yield return null;
            var manager = SampleManager;
            manager.StopRecording();
            Assert.AreEqual(string.Empty, manager.LastError);
            StringAssert.StartsWith(SampleFolder, manager.ResolvedOutputPath);

            var rows = RerunRecordedRow.RowsIn(manager.ResolvedOutputPath);
            var poseRows = rows.Where(row => row.HasColumn("Transform3D:translation")).ToList();
            CollectionAssert.AllItemsAreUnique(poseRows.Select(row => (row.Path, row.SourceTime)));
            var robotRows = poseRows.Where(row => row.Path == "world/Robot").ToList();
            Assert.Greater(robotRows.Count, 10);
            Assert.Greater(rows.Count(row => row.Path == "world/Robot/Eye" && row.HasColumn("EncodedImage:blob")), 10);
            foreach (var sensor in new[] { "world/laser_scan", "world/point_cloud" })
            {
                var measured = rows.Where(row => row.Path == sensor && row.HasColumn("Points3D:positions")).ToList();
                Assert.Greater(measured.Count, 10, sensor);
                CollectionAssert.DoesNotContain(measured.Select(row => row.CountOf("Points3D:positions")), 0, sensor);
                CollectionAssert.AreNotEqual(measured.First().VectorOf("Points3D:positions"), measured.Last().VectorOf("Points3D:positions"), sensor);
            }

            manager.ReplayFilePath = manager.ResolvedOutputPath;
            Assert.IsTrue(manager.StartReplay());
            manager.PauseReplay();
            var parts = SampleObjects.Where(part => part.name == "Robot" || part.name == "LowerArm").ToList();
            var begin = rows.Where(row => !row.IsStatic).Min(row => row.SourceTime);
            var places = new[] { robotRows.Last(), robotRows[robotRows.Count / 3], robotRows[2 * robotRows.Count / 3] };
            foreach (var place in places)
            {
                const long millisecond = 1_000_000;
                manager.SeekReplay((place.SourceTime + millisecond - begin) / 1e9);
                for (var frame = Time.frameCount; Time.frameCount < frame + 2 || manager.IsReadingReplay;) yield return null;
                Assert.AreEqual(RerunReplayState.Paused, manager.ReplayState, manager.ReplayError);
                var poses = RerunRecordedPoses.In(rows, place.SourceTime + millisecond);
                foreach (var part in parts) RerunRecordedPoses.AssertEndsUpAt(poses, part);
            }
            var shown = places.Select(place => place.VectorOf("Transform3D:translation")).Select(t => new Vector3(t[0], t[1], t[2])).ToList();
            Assert.Greater(Vector3.Distance(shown[0], shown[1]), 1);
            Assert.Greater(Vector3.Distance(shown[1], shown[2]), 0.5f);
        }
    }
}
