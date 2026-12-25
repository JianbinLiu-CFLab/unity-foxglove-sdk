// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks the Inspector messages about publishers that affect each other.

using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Unity;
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
        public void WorldPoseBelowAPublishedObjectIsExplained()
        {
            _base.AddComponent<RerunTransformPublisher>();
            var tool = _tool.AddComponent<RerunTransformPublisher>();

            StringAssert.Contains("'Base' publishes its pose too", WarningsOf(tool));
            Assert.AreEqual(string.Empty, WarningsOf(_base.GetComponent<RerunTransformPublisher>()));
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
