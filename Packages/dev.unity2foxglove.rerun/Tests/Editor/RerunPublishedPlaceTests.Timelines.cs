// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks that poses are published again when a timeline or an output has not got them.

using System.Collections;
using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity.RerunSDK.Editor.Tests
{
    public partial class RerunPublishedPlaceTests
    {
        private RerunOutputs OutputsThatKnow(string path)
            => _placeRecorder.RunningSession.PoseCache.OutputsWithConsistentPose(path, _placeRecorder.ActiveUserTimelines());

        [Test]
        public void APartOfAHierarchyGetsItsPoseEvenIfTheRootHasOne([Values] bool cleared)
        {
            var robot = PublishTheCartRarely(withChildren: true);
            _placeRecorder.SetTimeSequence("step", 0);
            robot.PublishIfDue(isNeeded: false);
            if (cleared)
            {
                _placeRecorder.LogClear("world/Cart/Mast");
            }
            else
            {
                // The root stands still, so its pose is right on both timelines. The mast has turned meanwhile.
                _placeRecorder.ResetTime("step");
                _mast.localRotation = Quaternion.Euler(0, 80, 0);
                robot.PublishOnce();
                _placeRecorder.SetTimeSequence("step", 1);
            }
            Assert.AreEqual(RerunOutputs.File, OutputsThatKnow("world/Cart"));
            Assert.AreEqual(RerunOutputs.None, OutputsThatKnow("world/Cart/Mast"));

            _placeRecorder.Poses.PlacesOf("world/Cart/Mast/cloud");

            Assert.AreEqual(RerunOutputs.File, OutputsThatKnow("world/Cart/Mast"));
            Assert.IsTrue(BackgroundRowsOf(robot).WaitForAll(5000));
            FinishPlaces(out var poses);
            RerunRecordedPoses.AssertEndsUpAt(poses, _mast);
        }

        [Test]
        public void ACameraInAHierarchyGetsItsPoseBeforeTheImage()
        {
            var robot = PublishTheCartRarely(withChildren: true);
            robot.PublishIfDue(isNeeded: false);
            _placeRecorder.LogClear("world/Cart/Mast/Sensor");

            _placeRecorder.Poses.PublishBeforeImage("world/Cart/Mast/Sensor");

            Assert.AreEqual(RerunOutputs.File, OutputsThatKnow("world/Cart/Mast/Sensor"));
        }

        [Test]
        public void TheOrderOfPosesDoesNotDependOnATickThatAScriptSets()
        {
            _placeRecorder.SetTimeSequence("log_tick", 5);
            _placeRecorder.LogTransform("world/robot", new Vector3(1, 0, 0), Quaternion.identity);
            _placeRecorder.LogClear("world", recursive: true);
            _placeRecorder.LogTransform("world/robot", new Vector3(2, 0, 0), Quaternion.identity);

            Assert.AreEqual(new Vector3(2, 0, 0), _placeRecorder.Poses.PlacesOf("world/robot").Single().Place.position);
        }

        [Test]
        public void AnOutputThatMissedAPoseGetsItBeforeTheNextData()
        {
            var parent = PublishTheCartRarely(withChildren: false);
            var cloud = PlacePublisher<RerunPointCloudPublisher>(_sensor);
            cloud.EntityPath = "world/Cart/Mast/cloud";
            var seen = new[] { new Vector3(1, 2, 3) };

            var file = RecordOnAStalledDisk((session, released) =>
            {
                FillTheFile(session);
                parent.PublishIfDue(isNeeded: false);
                Assert.AreEqual(RerunOutputs.Live, OutputsThatKnow("world/Cart"));
                ReleaseTheDisk(session, released);
                cloud.PublishPoints(seen);
                Assert.AreEqual(RerunOutputs.All, OutputsThatKnow("world/Cart"));
                Assert.IsTrue(BackgroundRowsOf(cloud).WaitForAll(5000));
            }, RerunPointCloudTests.ViewerThatNeverAnswers(100));

            var poses = RerunRecordedPoses.In(file);
            RerunRecordedPoses.AssertEndsUpAt(poses, _cart);
            AssertPointsAt(seen, RerunRecordedRow.RowsIn(file), poses, cloud.EntityPath, "Points3D:positions");
        }

        [UnityTest]
        public IEnumerator AnOutputThatGetsRoomWithinAFrameGetsThePoseInThatFrame()
        {
            PublishTheCartRarely(withChildren: false);
            _placeRecorder.StopRecording();
            yield return new EnterPlayMode();

            var file = RecordAnOutputThatGetsRoom();
            _placeRecorder.StopRecording();
            yield return new ExitPlayMode();

            FindTheCartAgain();
            Assert.AreEqual(1, RerunRecordedRow.RowsIn(file).Count(row => row.Path == "world/Cart"));
        }

        /// Entering Play Mode loses what the test method has captured and builds a second cart.
        private string RecordAnOutputThatGetsRoom()
        {
            var parent = FindTheCartAgain();
            return RecordOnAStalledDisk((session, released) =>
            {
                FillTheFile(session);
                var before = parent.PublishedCount;
                for (var i = 0; i < 3; i++) _placeRecorder.Poses.PlacesOf("world/Cart/cloud");
                Assert.AreEqual((RerunOutputs.Live, before + 1), (OutputsThatKnow("world/Cart"), parent.PublishedCount));
                ReleaseTheDisk(session, released);
                for (var i = 0; i < 3; i++) _placeRecorder.Poses.PlacesOf("world/Cart/cloud");
                Assert.AreEqual((RerunOutputs.All, before + 2), (OutputsThatKnow("world/Cart"), parent.PublishedCount));
            }, RerunPointCloudTests.ViewerThatNeverAnswers(100));
        }

        private RerunTransformPublisher FindTheCartAgain()
        {
            var publisher = UnityEngine.Object.FindObjectOfType<RerunTransformPublisher>();
            _placeRecorder = publisher.Manager;
            _cart = publisher.transform;
            return publisher;
        }

        [Test]
        public void AViewerWithoutRoomDoesNotFillTheFileWithPoses()
        {
            var parent = PublishTheCartRarely(withChildren: false);
            var file = RecordOnAStalledDisk((session, released) =>
            {
                released.Set();
                _placeRecorder.LogText("filler", "row");
                for (var i = 0; i < 5; i++) _placeRecorder.Poses.PlacesOf("world/Cart/cloud");
                Assert.AreEqual(RerunOutputs.File, OutputsThatKnow("world/Cart"));
            }, RerunPointCloudTests.ViewerThatNeverAnswers(1));

            Assert.AreEqual(1, RerunRecordedRow.RowsIn(file).Count(row => row.Path == "world/Cart"));
            Assert.AreEqual(1, parent.PublishedCount);
        }

        [Test]
        public void ALensThatChangedWithoutATimelineIsPublishedAgainOnIt()
        {
            var pinhole = PlacePublisher<RerunPinholeCameraPublisher>(_sensor);
            var camera = _sensor.gameObject.AddComponent<Camera>();
            pinhole.TargetCamera = camera;
            pinhole.PublishRateHz = 0.001f;
            LetPublishByItself(pinhole);
            const string path = "world/Cart/Mast/Sensor";

            _placeRecorder.SetTimeSequence("step", 0);
            pinhole.PublishIfDue(isNeeded: false);
            _placeRecorder.ResetTime("step");
            camera.fieldOfView = 20;
            pinhole.PublishOnce();
            _placeRecorder.SetTimeSequence("step", 1);
            _placeRecorder.Poses.PublishBeforeImage(path);
            _placeRecorder.Poses.PublishBeforeImage(path);

            var lenses = FinishPlaces(out _)
                .Where(row => row.Path == path && row.HasColumn("Pinhole:image_from_camera")).OrderBy(row => row.Tick).ToArray();
            CollectionAssert.AreEqual(new[] { true, false, true }, lenses.Select(row => row.HasColumn("step")));
            Assert.AreEqual(1L, lenses[2].SequenceOf("step"));
            CollectionAssert.AreEqual(
                lenses[1].VectorOf("Pinhole:image_from_camera"), lenses[2].VectorOf("Pinhole:image_from_camera"));
        }
    }
}
