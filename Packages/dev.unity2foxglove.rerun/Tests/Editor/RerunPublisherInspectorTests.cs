// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks the order of the fields and the measured rate in the publisher Inspector.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunPublisherInspectorTests
    {
        private GameObject _inspected;

        [TearDown]
        public void RemoveTheInspectedObject() => UnityEngine.Object.DestroyImmediate(_inspected);

        private static IEnumerable<Type> PublisherTypes() => TypeCache.GetTypesDerivedFrom<RerunPublisherBase>()
            .Where(type => !type.IsAbstract && type.Assembly == typeof(RerunPublisherBase).Assembly);

        private SerializedObject InspectedPublisher(Type type)
        {
            _inspected = new GameObject("Inspected");
            return new SerializedObject(_inspected.AddComponent(type));
        }

        [TestCaseSource(nameof(PublisherTypes))]
        public void EveryFieldIsInExactlyOneGroup(Type type)
        {
            var publisher = InspectedPublisher(type);
            var visible = new List<string>();
            var property = publisher.GetIterator();
            for (var enterChildren = true; property.NextVisible(enterChildren); enterChildren = false)
                if (property.name != "m_Script") visible.Add(property.name);

            var grouped = RerunInspectorGui.OwnFieldsOf(publisher)
                .Concat(RerunInspectorGui.RateFields).Concat(RerunInspectorGui.EntityFields).ToList();
            CollectionAssert.AreEquivalent(visible, grouped);
        }

        [Test]
        public void EveryPublisherUsesTheSharedInspector()
        {
            foreach (var type in PublisherTypes())
            {
                var editor = UnityEditor.Editor.CreateEditor(InspectedPublisher(type).targetObject);
                Assert.IsInstanceOf<RerunPublisherBaseEditor>(editor, type.Name);
                UnityEngine.Object.DestroyImmediate(editor);
                RemoveTheInspectedObject();
            }
        }

        [Test]
        public void NewCameraPublishersUseTheCameraOfTheirObject()
        {
            _inspected = new GameObject("Eye", typeof(Camera));
            var camera = _inspected.GetComponent<Camera>();
            var image = _inspected.AddComponent<RerunCameraImagePublisher>();
            var pinhole = _inspected.AddComponent<RerunPinholeCameraPublisher>();

            Assert.AreSame(camera, image.TargetCamera);
            Assert.AreSame(camera, pinhole.TargetCamera);
            Assert.AreEqual(RerunPublishRateSource.UseManagerDefault, image.PublishRateSource);
            Assert.AreEqual(RerunPublishRateSource.UseManagerDefault, pinhole.PublishRateSource);
        }

        [Test]
        public void RateIsMeasuredOverAtLeastOneSecond()
        {
            var meter = new RerunRateMeter();
            Assert.AreEqual(double.NaN, meter.Measure(10, 100));
            Assert.AreEqual(double.NaN, meter.Measure(10.5, 105));
            Assert.AreEqual(10, meter.Measure(11, 110), 1e-9);
            Assert.AreEqual(10, meter.Measure(11.5, 111), 1e-9);
            Assert.AreEqual(5, meter.Measure(13, 120), 1e-9);
        }

        [Test]
        public void SlowRatesAreMeasuredFromOneRowToTheNext()
        {
            var meter = new RerunRateMeter();
            meter.Measure(0, 3);
            Assert.AreEqual(double.NaN, meter.Measure(4, 3));
            Assert.AreEqual(0.2, meter.Measure(5, 4), 1e-9);
            Assert.AreEqual(0.2, meter.Measure(9, 4), 1e-9);
            Assert.AreEqual(0, meter.Measure(15, 4), 1e-9);
        }

        [Test]
        public void RateStartsAgainWhenTheCounterDoes()
        {
            var meter = new RerunRateMeter();
            meter.Measure(0, 100);
            meter.Measure(1, 110);
            Assert.AreEqual(double.NaN, meter.Measure(2, 5));
        }

        [Test]
        public void ShownRateIsTheOneThatIsUsed()
        {
            var info = InspectedPublisher(typeof(RerunSystemInfoPublisher));
            info.FindProperty("_publishRateHz").floatValue = 100;
            Assert.IsTrue(RerunPublisherPreflightDiagnostics.TryReadPublishRate(info, out var shown));
            info.ApplyModifiedPropertiesWithoutUndo();
            Assert.AreEqual(((RerunPublisherBase)info.targetObject).EffectivePublishRateHz, shown);
        }

        [Test]
        public void PublishingNothingDoesNotCountAsPublished()
        {
            var main = Camera.main;
            if (main != null) main.enabled = false;
            foreach (var type in new[]
            {
                typeof(RerunPointCloudPublisher), typeof(RerunPinholeCameraPublisher), typeof(RerunCameraImagePublisher)
            })
            {
                var publisher = (RerunPublisherBase)InspectedPublisher(type).targetObject;
                publisher.PublishNow(null, "world");
                Assert.AreEqual(0, publisher.PublishedCount, type.Name);
                RemoveTheInspectedObject();
            }
            if (main != null) main.enabled = true;

            var scan = (RerunLaserScanPublisher)InspectedPublisher(typeof(RerunLaserScanPublisher)).targetObject;
            scan.SetRanges(new[] { float.NaN, float.PositiveInfinity });
            scan.PublishNow(null, "world");
            Assert.AreEqual(0, scan.PublishedCount);
        }

        [Test]
        public void SkippedDataDoesNotCountAsPublished()
        {
            var publisher = (RerunPublisherBase)InspectedPublisher(typeof(RerunTransformPublisher)).targetObject;
            Assert.AreEqual(0, publisher.SkippedCount);
            Assert.AreEqual(0, publisher.PublishedCount);

            var manager = new GameObject("Rerun").AddComponent<RerunManager>();
            try
            {
                publisher.Manager = manager;
                publisher.PublishOnce();
                Assert.AreEqual(0, publisher.PublishedCount);
                var settings = new SerializedObject(manager);
                settings.FindProperty("_recordingDirectory").stringValue =
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "unity2rerun-count-tests");
                settings.ApplyModifiedPropertiesWithoutUndo();
                manager.StartRecording();
                publisher.PublishOnce();
                publisher.PublishOnce();
                manager.StopRecording();
                Assert.AreEqual(2, publisher.PublishedCount);
            }
            finally
            {
                manager.StopRecording();
                UnityEngine.Object.DestroyImmediate(manager.gameObject);
                System.IO.Directory.Delete(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "unity2rerun-count-tests"), recursive: true);
            }
        }
    }
}
