// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Records boxes, camera poses, laser scans and system information and checks the finished file.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunMorePublishersTests
    {
        public enum PosesFrom { Nobody, TheObjectItself, AnObjectAbove, AnObjectAboveWithChildren }

        private static string MoreFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-more-tests");

        private RerunManager _moreRecorder;
        private Transform _vehicle;
        private Transform _part;

        [SetUp]
        public void BuildAVehicle()
        {
            _moreRecorder = new GameObject("Rerun").AddComponent<RerunManager>();
            var settings = new SerializedObject(_moreRecorder);
            settings.FindProperty("_recordingDirectory").stringValue = MoreFolder;
            settings.FindProperty("_recordingCompression").intValue = (int)RerunRecordingCompression.None;
            settings.ApplyModifiedPropertiesWithoutUndo();
            _vehicle = new GameObject("Vehicle").transform;
            _vehicle.SetPositionAndRotation(new Vector3(3, 1, -2), Quaternion.Euler(10, 70, -20));
            var mount = new GameObject("Mount").transform;
            mount.SetParent(_vehicle, false);
            mount.localPosition = new Vector3(0, 2, 0.5f);
            _part = new GameObject("Part").transform;
            _part.SetParent(mount, false);
            _part.localPosition = new Vector3(1, 0, 4);
            _part.localEulerAngles = new Vector3(0, 30, 15);
            _part.localScale = new Vector3(2, 3, -4);
            _moreRecorder.StartRecording();
        }

        [TearDown]
        public void RemoveTheVehicle()
        {
            _moreRecorder.StopRecording();
            Object.DestroyImmediate(_moreRecorder.gameObject);
            Object.DestroyImmediate(_vehicle.gameObject);
            if (Directory.Exists(MoreFolder)) Directory.Delete(MoreFolder, recursive: true);
        }

        private T PublisherAt<T>(Transform part) where T : RerunPublisherBase
        {
            var publisher = part.gameObject.AddComponent<T>();
            publisher.Manager = _moreRecorder;
            return publisher;
        }

        private List<RerunRecordedRow> FinishMoreRows()
        {
            _moreRecorder.StopRecording();
            Assert.AreEqual(string.Empty, _moreRecorder.LastError);
            return RerunRecordedRow.RowsIn(_moreRecorder.ResolvedOutputPath);
        }

        private void PublishPosesFrom(PosesFrom source)
        {
            if (source == PosesFrom.Nobody) return;
            var poses = PublisherAt<RerunTransformPublisher>(source == PosesFrom.TheObjectItself ? _part : _vehicle);
            poses.IncludeChildren = source == PosesFrom.AnObjectAboveWithChildren;
            poses.PublishOnce();
        }

        [Test]
        public void BoxFollowsItsObject([Values] PosesFrom source)
        {
            PublishPosesFrom(source);
            var box = PublisherAt<RerunBoxPublisher>(_part);
            box.Size = new Vector3(1, 0.5f, 2);
            box.Color = Color.red;
            box.PublishOnce();
            var row = FinishMoreRows().Single(r => r.HasColumn("Boxes3D:half_sizes"));

            Assert.AreEqual("world/Vehicle/Mount/Part", row.Path);
            Assert.That(row.VectorOf("Boxes3D:half_sizes"), Is.EqualTo(new[] { 1f, 0.75f, 4f }).Within(1e-5f));
            CollectionAssert.AreEqual(new[] { 0f, 0f, 0f }, row.VectorOf("Boxes3D:centers"));
            RerunRecordedPoses.AssertEndsUpAt(RerunRecordedPoses.In(_moreRecorder.ResolvedOutputPath), _part);
        }

        [Test]
        public void CameraFrustumFollowsItsCamera([Values] PosesFrom source)
        {
            PublishPosesFrom(source);
            var pinhole = PublisherAt<RerunPinholeCameraPublisher>(_part);
            pinhole.TargetCamera = _part.gameObject.AddComponent<Camera>();
            pinhole.PublishOnce();
            var row = FinishMoreRows().Single(r => r.HasColumn("Pinhole:image_from_camera"));

            Assert.AreEqual("world/Vehicle/Mount/Part", row.Path);
            RerunRecordedPoses.AssertEndsUpAt(RerunRecordedPoses.In(_moreRecorder.ResolvedOutputPath), _part);
        }

        [Test]
        public void ImageAndPinholeShareTheirPath()
        {
            var camera = _part.gameObject.AddComponent<Camera>();
            var image = PublisherAt<RerunCameraImagePublisher>(_vehicle);
            var pinhole = PublisherAt<RerunPinholeCameraPublisher>(_vehicle);
            image.TargetCamera = pinhole.TargetCamera = camera;

            Assert.AreEqual("world/Vehicle/Mount/Part", image.ResolveEntityPath());
            Assert.AreEqual(image.ResolveEntityPath(), pinhole.ResolveEntityPath());
        }

        [Test]
        public void RangesArePublishedRightAway()
        {
            var scan = PublisherAt<RerunLaserScanPublisher>(_part);
            scan.EntityPath = "world/scan";
            Assert.IsTrue(scan.PublishRanges(new[] { 1f, 2f, 3f }));
            var rows = FinishMoreRows();

            Assert.AreEqual(3, rows.Single(r => r.Path == "world/scan").CountOf("Points3D:positions"));
            Assert.IsFalse(scan.PublishRanges(new[] { 1f }));
        }

        [Test]
        public void ScanWithoutHitsRemovesTheLastScan()
        {
            var scan = PublisherAt<RerunLaserScanPublisher>(_part);
            scan.EntityPath = "world/scan";
            scan.PublishRanges(new[] { 1f, 2f, 3f });
            scan.PublishRanges(new[] { float.PositiveInfinity, float.NaN });
            var rows = FinishMoreRows();

            CollectionAssert.AreEqual(new[] { 3, 0 },
                rows.Where(r => r.Path == "world/scan").Select(r => r.CountOf("Points3D:positions")));
            Assert.IsTrue(rows.Last(r => r.Path == "world/scan_outline").HasColumn("Clear:is_recursive"));
        }

        [Test]
        public void SystemInfoWritesItsTextOncePerRecording()
        {
            var info = PublisherAt<RerunSystemInfoPublisher>(_vehicle);
            info.EntityPath = "system";
            for (var recording = 0; recording < 2; recording++)
            {
                _moreRecorder.StartRecording();
                info.PublishOnce();
                info.PublishOnce();
                var rows = FinishMoreRows();

                var text = rows.Single(r => r.Path == "system/info").TextOf("TextLog:text");
                StringAssert.Contains(Application.unityVersion, text);
                StringAssert.DoesNotContain(SystemInfo.deviceName, text);
                foreach (var name in new[] { "fps", "frame_time_ms", "gc_memory_mb", "mono_used_mb", "allocated_mb", "reserved_mb" })
                {
                    var values = rows.Where(r => r.Path == "system/" + name).Select(r => r.NumberOf("Scalars:scalars")).ToList();
                    Assert.AreEqual(2, values.Count, name);
                    Assert.IsTrue(values.All(value => value > 0 && value < 1e6), name + ": " + string.Join(", ", values));
                }
            }
        }

        [Test]
        public void SystemInfoIsNeverFasterThanFiveHertz()
        {
            var info = PublisherAt<RerunSystemInfoPublisher>(_vehicle);
            Assert.AreEqual(0.2f, info.EffectivePublishRateHz);
            Assert.AreEqual(0.2f, Undo.AddComponent<RerunSystemInfoPublisher>(_part.gameObject).EffectivePublishRateHz);

            info.PublishRateHz = 0;
            Assert.AreEqual(5f, info.EffectivePublishRateHz);
            info.PublishRateHz = 100;
            Assert.AreEqual(5f, info.EffectivePublishRateHz);
            info.PublishRateHz = 1;
            Assert.AreEqual(1f, info.EffectivePublishRateHz);
        }
    }
}
