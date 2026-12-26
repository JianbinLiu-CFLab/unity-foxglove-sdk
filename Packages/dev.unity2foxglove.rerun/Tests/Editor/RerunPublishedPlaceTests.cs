// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks that nested objects and points of a recording are at their place in the world.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public partial class RerunPublishedPlaceTests
    {
        private static string PlaceFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-place-tests");

        private RerunManager _placeRecorder;
        private Transform _cart;
        private Transform _mast;
        private Transform _sensor;

        [SetUp]
        public void BuildACart()
        {
            _placeRecorder = new GameObject("Rerun").AddComponent<RerunManager>();
            var settings = new SerializedObject(_placeRecorder);
            settings.FindProperty("_recordingDirectory").stringValue = PlaceFolder;
            settings.FindProperty("_recordingCompression").intValue = (int)RerunRecordingCompression.None;
            settings.ApplyModifiedPropertiesWithoutUndo();
            _cart = PlacedBelow(null, "Cart", new Vector3(10, 1, -2), new Vector3(10, 70, -20));
            _mast = PlacedBelow(_cart, "Mast", new Vector3(0, 2, 0.5f), new Vector3(0, -30, 0));
            _sensor = PlacedBelow(_mast, "Sensor", new Vector3(1, 0, 4), new Vector3(0, 30, 15));
            _placeRecorder.StartRecording();
        }

        [TearDown]
        public void RemoveTheCart()
        {
            _placeRecorder.StopRecording();
            Object.DestroyImmediate(_placeRecorder.gameObject);
            Object.DestroyImmediate(_cart.gameObject);
            if (Directory.Exists(PlaceFolder)) Directory.Delete(PlaceFolder, recursive: true);
        }

        private static Transform PlacedBelow(Transform parent, string name, Vector3 position, Vector3 angles)
        {
            var part = new GameObject(name).transform;
            part.SetParent(parent, false);
            part.localPosition = position;
            part.localEulerAngles = angles;
            return part;
        }

        private T PlacePublisher<T>(Transform part) where T : RerunPublisherBase
        {
            var publisher = part.gameObject.AddComponent<T>();
            publisher.Manager = _placeRecorder;
            return publisher;
        }

        /// Outside Play Mode Unity does not call OnEnable, so no component publishes by itself.
        private static void LetPublishByItself(RerunPublisherBase publisher)
            => typeof(RerunPublisherBase).GetProperty("IsPublishing", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(publisher, true);

        private List<RerunRecordedRow> FinishPlaces(out Dictionary<string, Matrix4x4> poses)
        {
            _placeRecorder.StopRecording();
            Assert.AreEqual(string.Empty, _placeRecorder.LastError);
            poses = RerunRecordedPoses.In(_placeRecorder.ResolvedOutputPath);
            return RerunRecordedRow.RowsIn(_placeRecorder.ResolvedOutputPath);
        }

        private void MoveTheCart() => _cart.SetPositionAndRotation(new Vector3(-4, 3, 8), Quaternion.Euler(-15, 200, 35));

        [Test]
        public void BoxesBelowABoxAreNotMovedTwice([Values] bool byThemselves)
        {
            var boxes = new[] { _cart, _mast, _sensor }.Select(PlacePublisher<RerunBoxPublisher>).ToList();
            if (byThemselves) boxes.ForEach(LetPublishByItself);
            foreach (var box in boxes) box.PublishOnce();
            FinishPlaces(out var poses);

            foreach (var part in new[] { _cart, _mast, _sensor }) RerunRecordedPoses.AssertEndsUpAt(poses, part);
        }

        [Test]
        public void ChildrenMayPublishBeforeTheirParent()
        {
            var parent = PlacePublisher<RerunBoxPublisher>(_cart);
            var child = PlacePublisher<RerunTransformPublisher>(_sensor);
            parent.PublishRateHz = 0;
            LetPublishByItself(parent);
            child.PublishOnce();
            MoveTheCart();
            child.PublishOnce();
            FinishPlaces(out var poses);

            RerunRecordedPoses.AssertEndsUpAt(poses, _cart);
            RerunRecordedPoses.AssertEndsUpAt(poses, _sensor);
        }

        private RerunTransformPublisher PublishTheCartRarely(bool withChildren)
        {
            var parent = PlacePublisher<RerunTransformPublisher>(_cart);
            parent.IncludeChildren = withChildren;
            parent.PublishRateHz = 0.001f;
            LetPublishByItself(parent);
            return parent;
        }

        [Test]
        public void DataBelowASlowerParentStaysAtItsPlace([Values] bool withChildren)
        {
            PublishTheCartRarely(withChildren);
            var child = PlacePublisher<RerunTransformPublisher>(_sensor);
            child.EntityPath = "world/Cart/Mast/other";
            var cloud = PlacePublisher<RerunPointCloudPublisher>(_sensor);
            cloud.EntityPath = "world/Cart/Mast/cloud";
            var seen = new[] { new Vector3(1, 2, 3), new Vector3(-7, 0.5f, 20) };

            child.PublishOnce();
            var first = _cart.position;
            MoveTheCart();
            child.PublishOnce();
            cloud.PublishPoints(seen);
            var rows = FinishPlaces(out var poses);

            Assert.Less(Vector3.Distance(RerunCoordinateConverter.ToRerunPosition(first), poses["world/Cart"].GetColumn(3)), 1e-4f);
            RerunRecordedPoses.AssertEndsUpAt(poses, _sensor, child.EntityPath);
            AssertPointsAt(seen, rows, poses, cloud.EntityPath, "Points3D:positions");
        }

        [Test]
        public void ANewRecordingGetsThePosesAboveRightAway()
        {
            PublishTheCartRarely(false);
            var child = PlacePublisher<RerunTransformPublisher>(_sensor);
            child.PublishOnce();
            _placeRecorder.StopRecording();
            _placeRecorder.StartRecording();
            child.PublishOnce();
            FinishPlaces(out var poses);

            RerunRecordedPoses.AssertEndsUpAt(poses, _cart);
            RerunRecordedPoses.AssertEndsUpAt(poses, _sensor);
        }

        [Test]
        public void PosesThatDoNotFitIntoTheQueueDoNotCount()
        {
            var parent = PlacePublisher<RerunTransformPublisher>(_cart);
            parent.IncludeChildren = true;
            parent.PublishOnce();
            Assert.IsTrue(SpinWait.SpinUntil(() => _placeRecorder.GetRecordingDiagnostics().Written == 3, 5000));
            var place = _cart.position;
            MoveTheCart();
            var output = typeof(RerunManager).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic);
            var recording = output.GetValue(_placeRecorder);
            using (var full = new RerunOutputSession(new RerunOutputSessionOptions
                { RrdPath = Path.Combine(PlaceFolder, "full.rrd"), MaximumQueueBytes = 1 }))
            {
                output.SetValue(_placeRecorder, full);
                parent.PublishOnce();
                Assert.AreEqual(3, full.Diagnostics.Dropped);
                output.SetValue(_placeRecorder, recording);
            }
            Assert.AreEqual(place, _placeRecorder.Poses.PlacesOf("world/Cart").Single().Place.position);
            PlacePublisher<RerunBoxPublisher>(_sensor).PublishOnce();
            FinishPlaces(out var poses);

            RerunRecordedPoses.AssertEndsUpAt(poses, _sensor);
        }

        [Test]
        public void APublisherThatNeverPublishedDoesNotReplaceThePose()
        {
            PlacePublisher<RerunTransformPublisher>(_sensor);
            PlacePublisher<RerunTransformPublisher>(_cart).IncludeChildren = true;
            PlacePublisher<RerunBoxPublisher>(_sensor).PublishOnce();
            FinishPlaces(out var poses);

            Assert.AreEqual(1, poses.Count);
            RerunRecordedPoses.AssertEndsUpAt(poses, _sensor);
        }

        [Test]
        public void APublisherOfAnotherManagerDoesNotCount()
        {
            var other = new GameObject("Other").AddComponent<RerunManager>();
            try
            {
                var poses = PlacePublisher<RerunTransformPublisher>(_cart);
                poses.IncludeChildren = true;
                poses.Manager = other;
                LetPublishByItself(poses);
                PlacePublisher<RerunBoxPublisher>(_sensor).PublishOnce();
                FinishPlaces(out var recorded);

                RerunRecordedPoses.AssertEndsUpAt(recorded, _sensor);
            }
            finally
            {
                Object.DestroyImmediate(other.gameObject);
            }
        }

        [Test]
        public void ThePoseOfATransformPublisherIsNotWrittenAgain()
        {
            var poses = PlacePublisher<RerunTransformPublisher>(_cart);
            poses.IncludeChildren = true;
            LetPublishByItself(poses);
            var box = PlacePublisher<RerunBoxPublisher>(_sensor);
            box.EntityPath = "/world/Cart/Mast/Sensor/";
            box.PublishOnce();

            var written = FinishPlaces(out var recorded).Where(row => row.HasColumn("Transform3D:translation"));
            CollectionAssert.AreEquivalent(new[] { "world/Cart", "world/Cart/Mast", "world/Cart/Mast/Sensor" },
                written.Select(row => row.Path));
            RerunRecordedPoses.AssertEndsUpAt(recorded, _sensor);
        }

        [Test]
        public void OtherSpellingsAreTheSameEntity()
        {
            _cart.name = "Cart (1)";
            var parent = PlacePublisher<RerunTransformPublisher>(_cart);
            parent.EntityPath = "/world/Cart (1)/";
            parent.PublishOnce();
            PlacePublisher<RerunTransformPublisher>(_sensor).PublishOnce();
            FinishPlaces(out var poses);

            poses["world/Cart\\ \\(1\\)"] = poses["/world/Cart (1)/"];
            RerunRecordedPoses.AssertEndsUpAt(poses, _sensor);
        }

        [Test]
        public void PosesOfScriptsCount([Values] bool isStatic, [Values] bool removed)
        {
            _placeRecorder.LogTransform("world/Cart", _mast, isStatic);
            if (removed) _placeRecorder.LogClear("world", recursive: true);
            PlacePublisher<RerunTransformPublisher>(_sensor).PublishOnce();
            FinishPlaces(out var poses);

            if (removed && !isStatic) poses.Remove("world/Cart");
            RerunRecordedPoses.AssertEndsUpAt(poses, _sensor);
        }

        [Test]
        public void ANewRecordingStartsWithoutPoses()
        {
            PlacePublisher<RerunTransformPublisher>(_cart).PublishOnce();
            _placeRecorder.StopRecording();
            _placeRecorder.StartRecording();
            PlacePublisher<RerunTransformPublisher>(_sensor).PublishOnce();
            FinishPlaces(out var poses);

            RerunRecordedPoses.AssertEndsUpAt(poses, _sensor);
        }

        [Test]
        public void PointsBelowAMovingObjectStayAtTheirPlace([Values] bool withChildren)
        {
            var poses = PlacePublisher<RerunTransformPublisher>(_cart);
            poses.IncludeChildren = withChildren;
            var cloud = PlacePublisher<RerunPointCloudPublisher>(_sensor);
            cloud.EntityPath = "world/Cart/Mast/cloud";
            var scan = PlacePublisher<RerunLaserScanPublisher>(_sensor);
            scan.EntityPath = "world/Cart/Mast/Sensor/scan";
            var demo = PlacePublisher<RerunPoints3DPublisher>(_sensor);
            var seen = new[] { new Vector3(1, 2, 3), new Vector3(-7, 0.5f, 20) };

            MoveTheCart();
            poses.PublishOnce();
            cloud.PublishPoints(seen);
            scan.PublishRanges(new[] { 1f, 2f, 3f });
            demo.PublishOnce();
            var rows = FinishPlaces(out var recorded);

            AssertPointsAt(seen, rows, recorded, "world/Cart/Mast/cloud", "Points3D:positions");
            var hits = new[] { new Vector3(0, 0, -1), new Vector3(2, 0, 0), new Vector3(0, 0, 3) }
                .Select(_sensor.TransformPoint).ToArray();
            AssertPointsAt(hits, rows, recorded, "world/Cart/Mast/Sensor/scan", "Points3D:positions");
            var around = PointsAt(rows, recorded, "world/Cart/Mast/Sensor", "Points3D:positions");
            Assert.Less(Vector3.Distance(around[0], RerunCoordinateConverter.ToRerunPosition(
                _sensor.position + new Vector3(0, -0.625f, 0))), 1e-4f);
        }

        private static void AssertPointsAt(Vector3[] expected, List<RerunRecordedRow> rows,
            Dictionary<string, Matrix4x4> poses, string path, string column)
        {
            var points = PointsAt(rows, poses, path, column);
            Assert.AreEqual(expected.Length, points.Length);
            for (var i = 0; i < points.Length; i++)
                Assert.Less(Vector3.Distance(RerunCoordinateConverter.ToRerunPosition(expected[i]), points[i]), 1e-4f);
        }

        private static Vector3[] PointsAt(
            List<RerunRecordedRow> rows, Dictionary<string, Matrix4x4> poses, string path, string column)
        {
            var values = rows.Single(row => row.Path == path && row.HasColumn(column)).VectorOf(column);
            var place = RerunRecordedPoses.PlaceOf(poses, path);
            return Enumerable.Range(0, values.Length / 3)
                .Select(i => place.MultiplyPoint3x4(new Vector3(values[3 * i], values[3 * i + 1], values[3 * i + 2])))
                .ToArray();
        }
    }
}
