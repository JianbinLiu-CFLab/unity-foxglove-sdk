// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks the places when an output is full, when it misses a pose, and at the start of a recording.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Transport.Grpc;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public partial class RerunPublishedPlaceTests
    {
        /// <summary>A file on a disk that takes nothing until it is released, so that the queue runs full.</summary>
        private sealed class StalledFile : IRerunBackend
        {
            private readonly RrdRerunBackend _file;
            private readonly ManualResetEventSlim _released;

            internal StalledFile(Stream file, ManualResetEventSlim released)
            {
                _file = new RrdRerunBackend(new RrdWriter(file));
                _released = released;
            }

            public void Initialize(RerunRuntime runtime) => _file.Initialize(runtime);

            public void Write(EncodedRerunMessage message)
            {
                _released.Wait(10000);
                _file.Write(message);
            }

            public void Flush() => _file.Flush();
            public void Shutdown() => _file.Shutdown();
        }

        /// <summary>Lets the Manager record into a file with room for eight rows until the disk is released.</summary>
        private string RecordOnAStalledDisk(Action<RerunOutputSession, ManualResetEventSlim> publish, RerunGrpcClient viewer = null)
        {
            var output = typeof(RerunManager).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic);
            var recording = output.GetValue(_placeRecorder);
            using var released = new ManualResetEventSlim();
            using var stalled = new RerunOutputSession(new RerunOutputSessionOptions
            {
                RrdPath = Path.Combine(PlaceFolder, "stalled.rrd"),
                RecordingCompression = RerunRecordingCompression.None,
                OutputMode = viewer == null ? RerunOutputMode.FileOnly : RerunOutputMode.FileAndLive,
                MaximumQueueMessages = 8
            }, file => new StalledFile(file, released), viewer);
            output.SetValue(_placeRecorder, stalled);
            try
            {
                publish(stalled, released);
            }
            finally
            {
                released.Set();
                output.SetValue(_placeRecorder, recording);
            }
            return stalled.FilePath;
        }

        private void FillTheFile(RerunOutputSession session)
        {
            var refused = session.Diagnostics.Dropped;
            for (var i = 0; i < 10 && session.Diagnostics.Dropped == refused; i++) _placeRecorder.LogText("filler", "row");
            Assert.AreEqual(refused + 1, session.Diagnostics.Dropped);
        }

        private static void ReleaseTheDisk(RerunOutputSession session, ManualResetEventSlim released)
        {
            released.Set();
            Assert.IsTrue(SpinWait.SpinUntil(() => session.Diagnostics.Written == session.Diagnostics.Queued, 5000));
        }

        private static RerunBackgroundRows BackgroundRowsOf(RerunPublisherBase publisher)
            => (RerunBackgroundRows)publisher.GetType()
                .GetField("_rows", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(publisher);

        [Test]
        public void APoseThatIsStillEncodedCannotBeRefusedLater()
        {
            var parent = PlacePublisher<RerunTransformPublisher>(_cart);
            parent.IncludeChildren = true;
            var encoding = BackgroundRowsOf(parent);
            using var goOn = new ManualResetEventSlim();
            Assert.IsTrue(encoding.TryBegin());
            encoding.Run(() => goOn.Wait(10000));

            var file = RecordOnAStalledDisk((session, _) =>
            {
                parent.PublishOnce();
                PlacePublisher<RerunBoxPublisher>(_sensor).PublishOnce();
                FillTheFile(session);
                goOn.Set();
                Assert.IsTrue(encoding.WaitForAll(5000));
            });

            var poses = RerunRecordedPoses.In(file);
            foreach (var part in new[] { _cart, _mast, _sensor }) RerunRecordedPoses.AssertEndsUpAt(poses, part);
        }

        [Test]
        public void AHierarchyThatDoesNotFitIsLeftOutAsAWhole()
        {
            for (var i = 0; i < 12; i++) PlacedBelow(_mast, "Limb" + i, new Vector3(i, 0, 1), new Vector3(0, i, 0));
            var robot = PlacePublisher<RerunTransformPublisher>(_cart);
            robot.IncludeChildren = true;
            var cloud = PlacePublisher<RerunPointCloudPublisher>(_sensor);
            cloud.EntityPath = "world/Cart/Mast/cloud";
            var seen = new[] { new Vector3(1, 2, 3), new Vector3(-7, 0.5f, 20) };

            var file = RecordOnAStalledDisk((session, released) =>
            {
                robot.PublishOnce();
                Assert.IsTrue(BackgroundRowsOf(robot).WaitForAll(5000));
                Assert.AreEqual((0, 15L, 15L),
                    (session.Diagnostics.QueueDepth, session.Diagnostics.Dropped, session.LiveAccepted));
                CollectionAssert.AreEqual(new[] { RerunOutputs.File, RerunOutputs.Live },
                    _placeRecorder.Poses.PlacesOf(cloud.EntityPath).Select(place => place.To));
                cloud.PublishPoints(seen);
                Assert.IsTrue(BackgroundRowsOf(cloud).WaitForAll(5000));
                ReleaseTheDisk(session, released);
            }, RerunPointCloudTests.ViewerThatNeverAnswers(100));

            var poses = RerunRecordedPoses.In(file);
            Assert.IsEmpty(poses);
            AssertPointsAt(seen, RerunRecordedRow.RowsIn(file), poses, cloud.EntityPath, "Points3D:positions");
        }

        [Test]
        public void ATimelineThatGoesBackIsReportedOncePerRecording()
        {
            var reports = 0;
            void Count(string text, string stack, LogType type)
            {
                if (type == LogType.Warning && text.Contains("timeline step went back")) reports++;
            }

            Application.logMessageReceived += Count;
            try
            {
                foreach (var step in new[] { 3, 4, 4, 2, 1 }) _placeRecorder.SetTimeSequence("step", step);
                Assert.AreEqual(1, reports);
                _placeRecorder.StopRecording();
                _placeRecorder.StartRecording();
                _placeRecorder.SetTimeSequence("step", 0);
                Assert.AreEqual(1, reports);
                _placeRecorder.SetTimeSequence("step", -1);
                Assert.AreEqual(2, reports);
            }
            finally
            {
                Application.logMessageReceived -= Count;
            }
        }

        [Test]
        public void EachOutputGetsDataForThePosesThatItTook([Values] bool withChildren)
        {
            var parent = PlacePublisher<RerunTransformPublisher>(_cart);
            var cloud = PlacePublisher<RerunPointCloudPublisher>(_sensor);
            cloud.EntityPath = "world/Cart/Mast/cloud";
            var scan = PlacePublisher<RerunLaserScanPublisher>(_sensor);
            scan.EntityPath = "world/Cart/Mast/scan";
            var other = PlacePublisher<RerunTransformPublisher>(_mast);
            other.EntityPath = "world/Cart/other";
            other.IncludeChildren = withChildren;
            var seen = new[] { new Vector3(1, 2, 3), new Vector3(-7, 0.5f, 20) };

            var file = RecordOnAStalledDisk((session, released) =>
            {
                parent.PublishOnce();
                var first = new Pose(_cart.position, _cart.rotation);
                FillTheFile(session);
                MoveTheCart();
                parent.PublishOnce();
                var places = _placeRecorder.Poses.PlacesOf("world/Cart");
                CollectionAssert.AreEqual(new[] { RerunOutputs.File, RerunOutputs.Live }, places.Select(place => place.To));
                Assert.Less(Vector3.Distance(first.position, places[0].Place.position), 1e-4f);
                Assert.Less(Vector3.Distance(_cart.position, places[1].Place.position), 1e-4f);
                ReleaseTheDisk(session, released);
                other.PublishOnce();
                cloud.PublishPoints(seen);
                Assert.IsTrue(BackgroundRowsOf(cloud).WaitForAll(5000));
                Assert.IsTrue(BackgroundRowsOf(other).WaitForAll(5000));
                ReleaseTheDisk(session, released);
                scan.PublishRanges(new[] { 1f, 2f, 3f });
            }, RerunPointCloudTests.ViewerThatNeverAnswers(100));

            var poses = RerunRecordedPoses.In(file);
            var rows = RerunRecordedRow.RowsIn(file);
            RerunRecordedPoses.AssertEndsUpAt(poses, _mast, other.EntityPath);
            if (withChildren) RerunRecordedPoses.AssertEndsUpAt(poses, _sensor, "world/Cart/other/Sensor");
            AssertPointsAt(seen, rows, poses, cloud.EntityPath, "Points3D:positions");
            var hits = new[] { new Vector3(0, 0, -1), new Vector3(2, 0, 0), new Vector3(0, 0, 3) }
                .Select(_sensor.TransformPoint).ToArray();
            AssertPointsAt(hits, rows, poses, scan.EntityPath, "Points3D:positions");
            AssertPointsAt(hits, rows, poses, scan.EntityPath + "_outline", "LineStrips3D:strips");
        }

        [Test]
        public void AnEmptyScanReachesTheOutputThatMissedIt()
        {
            var scan = PlacePublisher<RerunLaserScanPublisher>(_sensor);
            scan.EntityPath = "world/scan";
            var file = RecordOnAStalledDisk((session, released) =>
            {
                scan.PublishRanges(new[] { 1f, 2f, 3f });
                FillTheFile(session);
                scan.PublishRanges(Array.Empty<float>());
                ReleaseTheDisk(session, released);
                scan.PublishOnce();
                scan.PublishOnce();
            }, RerunPointCloudTests.ViewerThatNeverAnswers(100));

            var rows = RerunRecordedRow.RowsIn(file);
            var points = rows.Where(row => row.Path == scan.EntityPath).ToArray();
            CollectionAssert.AreEqual(new[] { 3, 0 }, points.Select(row => row.CountOf("Points3D:positions")));
            Assert.AreEqual(1, rows.Count(row => row.Path == scan.EntityPath + "_outline" && row.HasColumn("Clear:is_recursive")));
        }

        [Test]
        public void ABoxHasItsPoseFromTheStartOfANewRecording()
        {
            PublishTheCartRarely(false);
            var box = PlacePublisher<RerunBoxPublisher>(_cart);
            box.PublishOnce();
            _placeRecorder.StopRecording();
            _placeRecorder.StartRecording();
            MoveTheCart();
            box.PublishOnce();
            box.PublishOnce();
            var rows = FinishPlaces(out var poses);

            RerunRecordedPoses.AssertEndsUpAt(poses, _cart);
            Assert.Less(rows.Single(row => row.HasColumn("Transform3D:translation")).Tick,
                rows.First(row => row.HasColumn("Boxes3D:half_sizes")).Tick);
        }

        [Test]
        public void EveryPublisherStartsWithTheRecording()
        {
            var parent = PublishTheCartRarely(false);
            parent.PublishIfDue(isNeeded: false);
            parent.PublishIfDue(isNeeded: false);
            _placeRecorder.StopRecording();
            Assert.AreEqual(1, _placeRecorder.GetRecordingDiagnostics().Written);
            _placeRecorder.StartRecording();
            parent.PublishIfDue(isNeeded: false);
            FinishPlaces(out var poses);

            RerunRecordedPoses.AssertEndsUpAt(poses, _cart);
        }

        [Test]
        public void PosesAreOlderThanTheDataBelowThem()
        {
            PublishTheCartRarely(false);
            var cloud = PlacePublisher<RerunPointCloudPublisher>(_sensor);
            cloud.EntityPath = "world/Cart/Mast/cloud";
            var pinhole = PlacePublisher<RerunPinholeCameraPublisher>(_sensor);
            pinhole.TargetCamera = _sensor.gameObject.AddComponent<Camera>();
            cloud.PublishPoints(new[] { Vector3.one });
            pinhole.PublishOnce();
            var rows = FinishPlaces(out _);

            var poses = rows.Where(row => row.HasColumn("Transform3D:translation")).ToArray();
            var data = rows.Where(row => !row.IsStatic).Except(poses).ToArray();
            Assert.AreEqual(2, poses.Length);
            Assert.AreEqual(2, data.Length);
            foreach (var row in data)
            foreach (var pose in poses.Where(pose => (row.Path + "/").StartsWith(pose.Path + "/", StringComparison.Ordinal)))
                Assert.Less(pose.Tick, row.Tick, row.Path);
        }
    }
}
