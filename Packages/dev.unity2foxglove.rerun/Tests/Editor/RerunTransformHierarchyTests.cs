// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks that nested objects end up at their place when Rerun combines the poses along a path.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunTransformHierarchyTests
    {
        private static string PoseFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-pose-tests");

        private RerunManager _poseRecorder;
        private Transform _robot;
        private Transform _arm;
        private Transform _hand;

        [SetUp]
        public void BuildARobotWithScaledParts()
        {
            _poseRecorder = new GameObject("Rerun").AddComponent<RerunManager>();
            var settings = new SerializedObject(_poseRecorder);
            settings.FindProperty("_recordingDirectory").stringValue = PoseFolder;
            settings.FindProperty("_recordingCompression").intValue = (int)RerunRecordingCompression.None;
            settings.ApplyModifiedPropertiesWithoutUndo();
            _robot = PartOf(null, "Robot", new Vector3(1, 2, 3), new Vector3(10, 20, 30), new Vector3(2, 2, 2));
            _arm = PartOf(_robot, "Arm (1)", new Vector3(-1, 0.5f, 2), new Vector3(40, -50, 60), new Vector3(1, 3, 0.5f));
            _hand = PartOf(_arm, "Hand", new Vector3(0.25f, 4, -1), new Vector3(-70, 80, 5), Vector3.one);
            _poseRecorder.StartRecording();
        }

        [TearDown]
        public void RemoveTheRobot()
        {
            _poseRecorder.StopRecording();
            Object.DestroyImmediate(_poseRecorder.gameObject);
            Object.DestroyImmediate(_robot.gameObject);
            if (Directory.Exists(PoseFolder)) Directory.Delete(PoseFolder, recursive: true);
        }

        private static Transform PartOf(Transform parent, string name, Vector3 position, Vector3 angles, Vector3 scale)
        {
            var part = new GameObject(name).transform;
            part.SetParent(parent);
            part.localPosition = position;
            part.localEulerAngles = angles;
            part.localScale = scale;
            return part;
        }

        private RerunTransformPublisher PublisherOn(Transform part)
        {
            var publisher = part.gameObject.AddComponent<RerunTransformPublisher>();
            publisher.Manager = _poseRecorder;
            return publisher;
        }

        private Dictionary<string, Matrix4x4> FinishPoses()
        {
            _poseRecorder.StopRecording();
            Assert.AreEqual(string.Empty, _poseRecorder.LastError);
            return RerunRecordedPoses.In(_poseRecorder.ResolvedOutputPath);
        }

        [Test]
        public void ChildrenEndUpAtTheirWorldPosition([Values] bool ownPublishers)
        {
            var root = PublisherOn(_robot);
            root.IncludeChildren = !ownPublishers;
            root.PublishOnce();
            if (ownPublishers)
                foreach (var part in new[] { _arm, _hand })
                {
                    var publisher = PublisherOn(part);
                    publisher.UseLocalTransform = true;
                    publisher.PublishOnce();
                }
            var poses = FinishPoses();

            Assert.AreEqual(3, poses.Count);
            foreach (var part in new[] { _robot, _arm, _hand })
                RerunRecordedPoses.AssertEndsUpAt(poses, part);
        }

        [Test]
        public void LocalPoseOfTheTopObjectIsItsWorldPose()
        {
            var publisher = PublisherOn(_robot);
            publisher.UseLocalTransform = true;
            publisher.PublishOnce();

            RerunRecordedPoses.AssertEndsUpAt(FinishPoses(), _robot);
        }

        [Test]
        public void OldScenesStillPublishWorldPoses()
        {
            PublisherOn(_hand).PublishOnce();
            var poses = FinishPoses();

            Assert.AreEqual(1, poses.Count);
            RerunRecordedPoses.AssertEndsUpAt(poses, _hand);
        }

        [Test]
        public void DisabledChildrenAreLeftOut()
        {
            var other = PartOf(_robot, "Head", Vector3.up, Vector3.zero, Vector3.one);
            _arm.gameObject.SetActive(false);
            var publisher = PublisherOn(_robot);
            publisher.IncludeChildren = true;
            publisher.PublishOnce();
            var poses = FinishPoses();

            Assert.AreEqual(2, poses.Count);
            RerunRecordedPoses.AssertEndsUpAt(poses, other);
        }

        [Test]
        public void ChildrenFollowTheEntityPathOfTheComponent()
        {
            _arm.name = "";
            _hand.name = "left/hand";
            var publisher = PublisherOn(_robot);
            publisher.EntityPath = "robots/first one";
            publisher.IncludeChildren = true;
            publisher.PublishOnce();

            CollectionAssert.AreEquivalent(
                new[] { "robots/first one", "robots/first one/_", "robots/first one/_/left/hand" }, FinishPoses().Keys);
        }

        [Test]
        public void TrailingEscapedSlashInRootEntityPathKeepsChildHierarchy()
        {
            var publisher = PublisherOn(_robot);
            publisher.EntityPath = "robot\\/";
            publisher.IncludeChildren = true;
            publisher.PublishOnce();
            var poses = FinishPoses();

            CollectionAssert.AreEquivalent(
                new[] { "robot\\/", "robot\\//Arm\\ \\(1\\)", "robot\\//Arm\\ \\(1\\)/Hand" }, poses.Keys);
            RerunRecordedPoses.AssertEndsUpAt(poses, _robot, "robot\\/");
            RerunRecordedPoses.AssertEndsUpAt(poses, _arm, "robot\\//Arm\\ \\(1\\)");
            RerunRecordedPoses.AssertEndsUpAt(poses, _hand, "robot\\//Arm\\ \\(1\\)/Hand");
        }

        [Test]
        public void WhitespaceRootEntityPathRejectsWholeHierarchyWithoutCachePollution()
        {
            var publisher = PublisherOn(_robot);
            publisher.EntityPath = "   ";
            publisher.IncludeChildren = true;
            publisher.PublishOnce();

            Assert.AreEqual(Pose.identity, _poseRecorder.Poses.PlacesOf("   ").Single().Place);
            Assert.AreEqual(Pose.identity, _poseRecorder.Poses.PlacesOf("   /Arm\\ \\(1\\)").Single().Place);

            _poseRecorder.StopRecording();
            Assert.IsNotEmpty(_poseRecorder.LastError);
            var poses = RerunRecordedPoses.In(_poseRecorder.ResolvedOutputPath);
            Assert.IsEmpty(poses);
        }
    }
}
