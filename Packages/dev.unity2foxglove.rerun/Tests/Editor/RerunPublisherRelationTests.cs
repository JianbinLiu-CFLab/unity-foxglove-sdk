// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks the Inspector messages about publishers that affect each other.

using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunPublisherRelationTests
    {
        private GameObject _base;
        private GameObject _joint;
        private GameObject _tool;

        [SetUp]
        public void BuildThreeNestedObjects()
        {
            _base = new GameObject("Base");
            _joint = new GameObject("Joint");
            _tool = new GameObject("Tool");
            _joint.transform.SetParent(_base.transform);
            _tool.transform.SetParent(_joint.transform);
        }

        [TearDown]
        public void RemoveTheObjects() => Object.DestroyImmediate(_base);

        private static string WarningsOf(RerunPublisherBase publisher) => string.Join("\n",
            RerunInspectorDiagnostics.CollectPublisherDiagnostics(new SerializedObject(publisher), publisher)
                .Where(message => message.Severity == RerunInspectorDiagnosticSeverity.Warning
                    && !message.Message.Contains("RerunManager"))
                .Select(message => message.Message));

        [Test]
        public void WorldPoseBelowAPublishedObjectNeedsNoWarning()
        {
            _base.AddComponent<RerunTransformPublisher>();
            Assert.AreEqual(string.Empty, WarningsOf(_tool.AddComponent<RerunTransformPublisher>()));
        }

        [Test]
        public void SeparateEntityPathsDoNotAffectEachOther()
        {
            _base.AddComponent<RerunTransformPublisher>().EntityPath = "robots/base";
            var tool = _tool.AddComponent<RerunTransformPublisher>();

            Assert.AreEqual(string.Empty, WarningsOf(tool));
        }

        [Test]
        public void DisabledPublishersDoNotCount()
        {
            _base.AddComponent<RerunTransformPublisher>().enabled = false;
            var tool = _tool.AddComponent<RerunTransformPublisher>();

            Assert.AreEqual(string.Empty, WarningsOf(tool));
        }

        [Test]
        public void ObjectPublishedByItsParentIsExplained()
        {
            _base.AddComponent<RerunTransformPublisher>().IncludeChildren = true;
            var tool = _tool.AddComponent<RerunTransformPublisher>();
            tool.UseLocalTransform = true;

            StringAssert.Contains("'Base' already publishes this object", WarningsOf(tool));
        }

        [Test]
        public void PublishersOnOtherObjectsAreExplainedToo()
        {
            var other = new GameObject("Settings");
            try
            {
                var poses = other.AddComponent<RerunTransformPublisher>();
                poses.Target = _base.transform;
                poses.IncludeChildren = true;
                var tool = _tool.AddComponent<RerunTransformPublisher>();
                StringAssert.Contains("'Base' already publishes this object", WarningsOf(tool));
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void LocalPoseNeedsAPublishedParent()
        {
            _base.AddComponent<RerunTransformPublisher>();
            var tool = _tool.AddComponent<RerunTransformPublisher>();
            tool.UseLocalTransform = true;
            StringAssert.Contains("'Joint' does not publish its pose", WarningsOf(tool));

            _joint.AddComponent<RerunTransformPublisher>().UseLocalTransform = true;
            Assert.AreEqual(string.Empty, WarningsOf(tool));
        }

        [Test]
        public void ABoxPublishesTheParentToo()
        {
            var tool = _tool.AddComponent<RerunTransformPublisher>();
            tool.UseLocalTransform = true;
            _joint.AddComponent<RerunBoxPublisher>().EntityPath = "/world/Base/Joint/";

            Assert.AreEqual(string.Empty, WarningsOf(tool));
        }

        [Test]
        public void PublishersOfAnotherManagerDoNotCount()
        {
            var managers = new[] { new GameObject("First"), new GameObject("Second") };
            try
            {
                var root = _base.AddComponent<RerunTransformPublisher>();
                root.IncludeChildren = true;
                root.Manager = managers[0].AddComponent<RerunManager>();
                var tool = _tool.AddComponent<RerunTransformPublisher>();
                tool.Manager = managers[1].AddComponent<RerunManager>();

                Assert.AreEqual(string.Empty, WarningsOf(tool));
            }
            finally
            {
                foreach (var manager in managers) Object.DestroyImmediate(manager);
            }
        }

        [Test]
        public void DifferentImageSizesOfOneCameraAreExplained()
        {
            var image = _tool.AddComponent<RerunCameraImagePublisher>();
            var pinhole = _tool.AddComponent<RerunPinholeCameraPublisher>();
            image.TargetCamera = pinhole.TargetCamera = _tool.AddComponent<Camera>();
            Assert.AreEqual(string.Empty, WarningsOf(image) + WarningsOf(pinhole));

            pinhole.Width = 1280;
            StringAssert.Contains("The image is 640 x 480, but the pinhole is 1280 x 480", WarningsOf(image));
            StringAssert.Contains("The image is 640 x 480, but the pinhole is 1280 x 480", WarningsOf(pinhole));

            pinhole.EntityPath = "sensors/other";
            Assert.AreEqual(string.Empty, WarningsOf(image) + WarningsOf(pinhole));
        }

        [Test]
        public void ChildrenWithTheSameNameAreExplained()
        {
            var root = _base.AddComponent<RerunTransformPublisher>();
            root.IncludeChildren = true;
            Assert.AreEqual(string.Empty, WarningsOf(root));

            new GameObject("Tool").transform.SetParent(_joint.transform);
            StringAssert.Contains("2 active objects below 'Joint' are named 'Tool'", WarningsOf(root));
        }
    }
}
