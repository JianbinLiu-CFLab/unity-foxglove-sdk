// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Records moving objects and replays the file in the same scene.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunReplayTests
    {
        private const double StepSeconds = 0.25;

        private static string ReplayFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-replay-tests");

        private readonly List<GameObject> _replayObjects = new List<GameObject>();
        private RerunManager _replayed;
        private Transform _robot;
        private Transform _arm;
        private Transform _hand;
        private SimulationMode _projectPhysics;

        [SetUp]
        public void BuildASceneToReplay()
        {
            // In Edit mode, the Editor saves this setting to the project.
            _projectPhysics = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.FixedUpdate;
            _replayed = NewObject("Rerun").AddComponent<RerunManager>();
            SetField("_recordingDirectory", property => property.stringValue = ReplayFolder);
            _robot = NewObject("Robot").transform;
            _arm = NewObject("Arm (1)").transform;
            _hand = NewObject("Hand").transform;
            _arm.SetParent(_robot);
            _hand.SetParent(_arm);
            _robot.localScale = new Vector3(2, 2, 2);
            _arm.localScale = new Vector3(1, 3, 0.5f);
            MoveRobot(0);
        }

        [TearDown]
        public void RemoveTheReplayedScene()
        {
            foreach (var manager in _replayObjects.Where(created => created != null).SelectMany(created => created.GetComponents<RerunManager>()))
                manager.StopReplay();
            _replayed.StopRecording();
            foreach (var created in _replayObjects)
                if (created != null) UnityEngine.Object.DestroyImmediate(created);
            _replayObjects.Clear();
            Physics.simulationMode = _projectPhysics;
            if (Directory.Exists(ReplayFolder)) Directory.Delete(ReplayFolder, recursive: true);
        }

        private GameObject NewObject(string name)
        {
            var created = new GameObject(name);
            _replayObjects.Add(created);
            return created;
        }

        private void SetField(string name, Action<SerializedProperty> set)
        {
            var settings = new SerializedObject(_replayed);
            set(settings.FindProperty(name));
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        private void MoveRobot(int step)
        {
            _robot.SetLocalPositionAndRotation(new Vector3(step, Mathf.Sin(step), -2), Quaternion.Euler(10 * step, 20, 30));
            _arm.SetLocalPositionAndRotation(new Vector3(-1, 0.1f * step, 2), Quaternion.Euler(40, -50 + 7 * step, 60));
            _hand.SetLocalPositionAndRotation(new Vector3(0.25f, 4, Mathf.Cos(step)), Quaternion.Euler(-70, 80, 5 * step));
        }

        private T PublisherFor<T>(Transform part, string entityPath = "") where T : RerunPublisherBase
        {
            var publisher = part.gameObject.AddComponent<T>();
            publisher.Manager = _replayed;
            publisher.EntityPath = entityPath;
            return publisher;
        }

        /// Writes one row per publisher and step. The first step is at the start of the replay.
        private string RecordSteps(int steps, Action<int> writeStep)
        {
            _replayed.StartRecording();
            for (var step = 0; step < steps; step++)
            {
                _replayed.SetTimeTimestampNs("source_time", 1_700_000_000_000_000_000 + (long)(step * StepSeconds * 1e9));
                writeStep(step);
            }
            _replayed.StopRecording();
            Assert.AreEqual(string.Empty, _replayed.LastError);
            return _replayed.ResolvedOutputPath;
        }

        private string RecordRobot(int steps)
        {
            var publishers = _replayObjects.Where(part => part != null).SelectMany(part => part.GetComponents<RerunPublisherBase>()).ToList();
            return RecordSteps(steps, step =>
            {
                MoveRobot(step);
                foreach (var publisher in publishers) PublishWithoutSkipping(publisher);
            });
        }

        /// Poses of children are written in the background, and new ones are skipped while three are waiting.
        private static void PublishWithoutSkipping(RerunPublisherBase publisher)
        {
            for (var skipped = -1L; publisher.SkippedCount != skipped;)
            {
                skipped = publisher.SkippedCount;
                publisher.PublishOnce();
                if (publisher.SkippedCount != skipped) Thread.Sleep(1);
            }
        }

        private void OpenReplay(string file, bool autoPlay = false)
        {
            SetField("_replayAutoPlay", property => property.boolValue = autoPlay);
            _replayed.ReplayFilePath = file;
            Assert.IsTrue(_replayed.StartReplay());
            WaitForTheFile();
        }

        private void WaitForTheFile()
        {
            var limit = DateTime.UtcNow.AddSeconds(20);
            do
            {
                Assert.Less(DateTime.UtcNow, limit, "The replay does not finish reading.");
                Thread.Sleep(1);
                _replayed.AdvanceReplay(0);
            } while (_replayed.IsReadingReplay);
        }

        private void ShowStep(int step)
        {
            _replayed.SeekReplay(step * StepSeconds);
            WaitForTheFile();
        }

        private static void AssertIsAt(Transform part, Vector3 position, Quaternion rotation)
        {
            Assert.Less(Vector3.Distance(position, part.position), 1e-4f, $"{part.name}: {position} is not {part.position}");
            // Quaternion.Angle returns 0 for small angles.
            var difference = Quaternion.Inverse(rotation) * part.rotation;
            var angle = 2 * Mathf.Rad2Deg * Mathf.Asin(Mathf.Min(1, new Vector3(difference.x, difference.y, difference.z).magnitude));
            Assert.Less(angle, 0.01f, part.name);
        }

        public enum RecordedPoses { OwnPaths, Local, IncludeChildren }

        [Test]
        public void RecordedMotionComesBack([Values] RecordedPoses recorded)
        {
            const int steps = 20;
            var parts = new[] { _robot, _arm, _hand };
            foreach (var part in recorded == RecordedPoses.IncludeChildren ? new[] { _robot } : parts)
            {
                var publisher = PublisherFor<RerunTransformPublisher>(part, recorded == RecordedPoses.Local ? "" : "parts/" + part.name);
                publisher.UseLocalTransform = recorded == RecordedPoses.Local;
                publisher.IncludeChildren = recorded == RecordedPoses.IncludeChildren;
            }
            var file = RecordRobot(steps);
            var expected = Enumerable.Range(0, steps).Select(step =>
            {
                MoveRobot(step);
                return parts.Select(part => (part.position, part.rotation)).ToArray();
            }).ToArray();

            // The objects are elsewhere when the replay starts.
            MoveRobot(77);
            OpenReplay(file);
            Assert.AreEqual((steps - 1) * StepSeconds, _replayed.ReplayDuration, 1e-6);
            Assert.AreEqual(3, _replayed.ReplayScene.ObjectCount);
            foreach (var step in Enumerable.Range(0, steps).OrderBy(step => step * 7 % steps))
            {
                ShowStep(step);
                for (var part = 0; part < parts.Length; part++)
                    AssertIsAt(parts[part], expected[step][part].position, expected[step][part].rotation);
            }
        }

        [Test]
        public void ObjectsOfOtherPublishersMoveToo()
        {
            PublisherFor<RerunBoxPublisher>(NewObject("Boxes").transform, "box").Target = _robot;
            _hand.gameObject.AddComponent<Camera>();
            PublisherFor<RerunPinholeCameraPublisher>(_hand, "eye").TargetCamera = _hand.GetComponent<Camera>();
            var file = RecordRobot(3);
            var expected = (_robot.position, _robot.rotation, _hand.position, _hand.rotation);
            MoveRobot(7);

            OpenReplay(file);
            ShowStep(2);
            Assert.AreEqual(2, _replayed.ReplayScene.ObjectCount);
            AssertIsAt(_robot, expected.Item1, expected.Item2);
            AssertIsAt(_hand, expected.Item3, expected.Item4);
        }

        [Test]
        public void ReplayPlaysPausesAndLoops()
        {
            PublisherFor<RerunTransformPublisher>(_robot);
            OpenReplay(RecordRobot(5), autoPlay: true);
            Assert.AreEqual(RerunReplayState.Playing, _replayed.ReplayState);
            _replayed.AdvanceReplay(StepSeconds);
            Assert.AreEqual(1, _robot.position.x, 1e-4f);

            _replayed.ReplaySpeed = 2;
            _replayed.AdvanceReplay(StepSeconds);
            Assert.AreEqual(3, _robot.position.x, 1e-4f);
            _replayed.PauseReplay();
            Assert.AreEqual(RerunReplayState.Paused, _replayed.ReplayState);
            _replayed.AdvanceReplay(StepSeconds);
            Assert.AreEqual(3 * StepSeconds, _replayed.ReplayTime, 1e-6);

            _replayed.ReplayLoop = true;
            _replayed.PlayReplay();
            _replayed.AdvanceReplay(10);
            Assert.AreEqual(4, _robot.position.x, 1e-4f);
            _replayed.AdvanceReplay(0.01);
            WaitForTheFile();
            Assert.AreEqual(0, _robot.position.x, 1e-4f);
            Assert.AreEqual(RerunReplayState.Playing, _replayed.ReplayState);

            _replayed.ReplayLoop = false;
            _replayed.AdvanceReplay(10);
            Assert.AreEqual(RerunReplayState.Paused, _replayed.ReplayState);
            Assert.AreEqual(_replayed.ReplayDuration, _replayed.ReplayTime, 1e-6);
        }

        [Test]
        public void ObjectsWithoutPublisherAreFoundByTheirPlace([Values] bool active)
        {
            var publisher = PublisherFor<RerunTransformPublisher>(_robot);
            publisher.IncludeChildren = true;
            var file = RecordRobot(3);
            MoveRobot(0);
            UnityEngine.Object.DestroyImmediate(publisher);
            var twin = NewObject("Robot");
            twin.SetActive(!active);
            _robot.gameObject.SetActive(active);

            OpenReplay(file);
            ShowStep(2);
            Assert.AreEqual(3, _replayed.ReplayScene.ObjectCount);
            // Active objects come first. The inactive robot still gives the parts that the other object does not have.
            Assert.AreEqual(2, (active ? _robot : twin.transform).position.x, 1e-4f);
            Assert.AreNotEqual(2, (active ? twin.transform : _robot).position.x);
        }

        [Test]
        public void ChosenTargetsComeFirst()
        {
            PublisherFor<RerunTransformPublisher>(_robot);
            var file = RecordRobot(3);
            MoveRobot(0);
            var ghost = NewObject("Ghost").transform;

            OpenReplay(file);
            ShowStep(2);
            _replayed.SetReplayTarget("world/Robot", ghost);
            _replayed.AdvanceReplay(0);
            Assert.AreEqual((2f, 0f), (ghost.position.x, _robot.position.x));
            _replayed.SetReplayTarget("/world/Robot", null);
            _replayed.AdvanceReplay(0);
            Assert.AreEqual((0f, 2f), (ghost.position.x, _robot.position.x));
        }

        [Test]
        public void MissingObjectsAreNamedAndDoNotDisturbTheOthers()
        {
            var publisher = PublisherFor<RerunTransformPublisher>(_robot);
            publisher.IncludeChildren = true;
            var file = RecordRobot(3);
            var (position, rotation) = (_hand.position, _hand.rotation);
            _arm.name = "Leg";
            publisher.enabled = false;
            _hand.SetParent(NewObject("Holder").transform);
            _replayed.SetReplayTarget("world/Robot/Arm\\ \\(1\\)/Hand", _hand);

            LogAssert.Expect(LogType.Log, new Regex(@"2 objects\. Not in the scene: /world/Robot/Arm\\ \\\(1\\\)$"));
            OpenReplay(file);
            ShowStep(2);
            AssertIsAt(_hand, position, rotation);
            CollectionAssert.AreEqual(new[] { "/world/Robot/Arm\\ \\(1\\)" }, _replayed.ReplayScene.MissingPaths);
        }

        [Test]
        public void ObjectsGoBackAfterTheReplay()
        {
            PublisherFor<RerunTransformPublisher>(_robot);
            PublisherFor<RerunBoxPublisher>(_hand, "box");
            var file = RecordRobot(3);
            MoveRobot(7);
            _hand.localScale = Vector3.one * 5;
            var before = new[] { _robot, _arm, _hand }.Select(part => (part.localPosition, part.localRotation, part.localScale)).ToList();

            OpenReplay(file);
            ShowStep(1);
            Assert.AreEqual(1, _robot.position.x, 1e-4f);
            Assert.AreEqual(SimulationMode.Script, Physics.simulationMode);
            _replayed.StopReplay();
            CollectionAssert.AreEqual(before,
                new[] { _robot, _arm, _hand }.Select(part => (part.localPosition, part.localRotation, part.localScale)));
            Assert.AreEqual(SimulationMode.FixedUpdate, Physics.simulationMode);
            Assert.AreEqual((RerunReplayState.Off, false), (_replayed.ReplayState, _replayed.IsReplaying));
        }

        [Test]
        public void PhysicsRunsAgainAfterTheLastReplay()
        {
            PublisherFor<RerunTransformPublisher>(_robot);
            OpenReplay(RecordRobot(3));
            var second = new RerunReplayScene(Array.Empty<RrdReplayEntity>(), Array.Empty<RerunReplayTarget>());
            _replayed.StopReplay();
            Assert.AreEqual(SimulationMode.Script, Physics.simulationMode);
            second.Dispose();
            Assert.AreEqual(SimulationMode.FixedUpdate, Physics.simulationMode);
        }

        [Test]
        public void SharedObjectsGoBackAfterTheLastReplay([Values] bool firstStopsFirst)
        {
            PublisherFor<RerunTransformPublisher>(_robot);
            var file = RecordRobot(3);
            MoveRobot(7);
            var (position, rotation) = (_robot.position, _robot.rotation);
            var first = _replayed;
            OpenReplay(file);
            ShowStep(1);
            var second = _replayed = NewObject("Second").AddComponent<RerunManager>();
            OpenReplay(file);

            (firstStopsFirst ? first : second).StopReplay();
            _replayed = firstStopsFirst ? second : first;
            ShowStep(2);
            Assert.AreEqual(2, _robot.position.x, 1e-4f);
            _replayed.StopReplay();
            AssertIsAt(_robot, position, rotation);
        }

        [Test]
        public void EntitiesCanShareAnObject()
        {
            var file = RecordSteps(3, step =>
            {
                _replayed.LogScalar("plots/step", step);
                if (step == 0) _replayed.LogTransform("first", new Vector3(5, 0, 0), Quaternion.identity);
                if (step == 1) _replayed.LogTransform("second", new Vector3(6, 0, 0), Quaternion.identity);
                if (step == 2) _replayed.LogClear("second");
            });
            var (position, rotation) = (_robot.position, _robot.rotation);
            _replayed.SetReplayTarget("first", _robot);
            _replayed.SetReplayTarget("second", _robot);

            OpenReplay(file);
            foreach (var (step, x) in new[] { (0, 5), (1, 6), (2, 5) })
            {
                ShowStep(step);
                AssertIsAt(_robot, new Vector3(x, 0, 0), Quaternion.identity);
            }
            _replayed.StopReplay();
            AssertIsAt(_robot, position, rotation);
        }

        [Test]
        public void TheNewestPoseOfASharedObjectCounts([Values] bool withStaticPose)
        {
            var box = PublisherFor<RerunBoxPublisher>(_robot, "z/box");
            var pose = PublisherFor<RerunTransformPublisher>(_robot, "a/pose");
            var file = RecordSteps(5, step =>
            {
                _robot.position = new Vector3(step, 0, 0);
                if (step == 0 && withStaticPose) _replayed.LogTransform("static", _robot, isStatic: true);
                if (step % 4 == 0) PublishWithoutSkipping(box);
                PublishWithoutSkipping(pose);
            });
            if (withStaticPose) _replayed.SetReplayTarget("static", _robot);

            OpenReplay(file);
            for (var step = 0; step < 5; step++)
            {
                ShowStep(step);
                Assert.AreEqual(step, _robot.position.x, 1e-4f);
            }
        }

        [Test]
        public void ParentsMoveFirstAlsoInTheReplayOfAnotherManager([Values] bool childIsShownFirst)
        {
            var parent = PublisherFor<RerunTransformPublisher>(_robot, "robot");
            var parentFile = RecordRobot(3);
            UnityEngine.Object.DestroyImmediate(parent);
            PublisherFor<RerunTransformPublisher>(_hand, "hand");
            var childFile = RecordRobot(3);
            var expected = (_hand.position, _hand.rotation);
            MoveRobot(7);

            _replayed.SetReplayTarget("robot", _robot);
            OpenReplay(parentFile);
            var first = _replayed;
            var second = _replayed = NewObject("Second").AddComponent<RerunManager>();
            OpenReplay(childFile);
            foreach (var manager in childIsShownFirst ? new[] { second, first } : new[] { first, second })
            {
                _replayed = manager;
                ShowStep(2);
            }
            AssertIsAt(_hand, expected.position, expected.rotation);
        }

        [Test]
        public void ADisabledManagerDoesNotStartAReplay([Values] bool objectIsInactive)
        {
            PublisherFor<RerunTransformPublisher>(_robot);
            _replayed.ReplayFilePath = RecordRobot(3);
            if (objectIsInactive) _replayed.gameObject.SetActive(false);
            else _replayed.enabled = false;
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Rerun\] Enable the RerunManager"));

            Assert.IsFalse(_replayed.StartReplay());
            Assert.IsFalse(RerunManager.IsSceneReplayed);
            Assert.AreEqual(RerunReplayState.Off, _replayed.ReplayState);
        }

        [Test]
        public void ObjectsWithoutAValueAreAtTheirOldPlace()
        {
            var file = RecordSteps(4, step =>
            {
                _replayed.LogScalar("plots/step", step);
                if (step == 1) _replayed.LogTransform("world/Robot", new Vector3(5, 6, 7), Quaternion.identity);
                if (step == 3) _replayed.LogClear("world", recursive: true);
            });
            var (position, rotation) = (_robot.position, _robot.rotation);

            OpenReplay(file);
            foreach (var step in new[] { 0, 2, 3 })
            {
                ShowStep(step);
                if (step == 2) AssertIsAt(_robot, new Vector3(5, 6, 7), Quaternion.identity);
                else AssertIsAt(_robot, position, rotation);
            }
        }

        [Test]
        public void ReplayAndRecordingExcludeEachOther()
        {
            var publisher = PublisherFor<RerunTransformPublisher>(_robot);
            var file = RecordRobot(3);
            OpenReplay(file);
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Rerun\] Nothing is recorded during a replay"));
            _replayed.StartRecording();
            publisher.PublishOnce();
            _replayed.LogScalar("metrics/ignored", 1);
            Assert.IsFalse(_replayed.IsRecording);
            Assert.AreEqual(file, Directory.EnumerateFiles(ReplayFolder).Single());

            _replayed.StopReplay();
            _replayed.StartRecording();
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Rerun\] Stop the recording"));
            Assert.IsFalse(_replayed.StartReplay());
            Assert.IsTrue(_replayed.IsRecording);
            Assert.IsFalse(_replayed.IsReplaying);
        }

        [Test]
        public void EnableReplayComesBeforeRecordOnStart([Values] bool enabled)
        {
            PublisherFor<RerunTransformPublisher>(_robot);
            _replayed.ReplayFilePath = RecordRobot(3);
            SetField("_enableReplay", property => property.boolValue = enabled);
            SetField("_recordOnStart", property => property.boolValue = true);
            _replayed.StartAutomatically();
            Assert.AreEqual((enabled, !enabled), (_replayed.IsReplaying, _replayed.IsRecording));
        }

        [Test]
        public void ControlCommandsAreRefusedDuringAReplay()
        {
            PublisherFor<RerunTransformPublisher>(_robot);
            var file = RecordRobot(3);
            var bridge = NewObject("Control").AddComponent<RerunInteractiveControlBridge>();
            Assert.IsTrue(bridge.EnqueueCommand(default).IsSuccess);
            OpenReplay(file);
            var refused = bridge.EnqueueCommand(default);
            Assert.IsFalse(refused.IsSuccess);
            StringAssert.Contains("replay", refused.Message);
            _replayed.StopReplay();
            Assert.IsTrue(bridge.EnqueueCommand(default).IsSuccess);
        }

        [Test]
        public void FileThatCannotBeReadIsReported()
        {
            LogAssert.Expect(LogType.Error, new Regex(@"^\[Rerun\] The replay of .*missing\.rrd failed: .*missing\.rrd"));
            _replayed.ReplayFilePath = Path.Combine(ReplayFolder, "missing.rrd");
            Assert.IsTrue(_replayed.StartReplay());
            Assert.AreEqual(RerunReplayState.Opening, _replayed.ReplayState);
            WaitForTheFile();
            Assert.AreEqual((RerunReplayState.Failed, false), (_replayed.ReplayState, _replayed.IsReplaying));
            StringAssert.Contains("missing.rrd", _replayed.ReplayError);
            _replayed.StartRecording();
            Assert.AreEqual((RerunReplayState.Off, ""), (_replayed.ReplayState, _replayed.ReplayError));
        }

        [Test]
        public void SizeFollowsTheRecordedBox([Values] bool publisherIsOnTheObject)
        {
            var box = PublisherFor<RerunBoxPublisher>(publisherIsOnTheObject ? _robot : NewObject("Boxes").transform);
            box.Target = _robot;
            box.Size = new Vector3(1, 2, 1);
            var file = RecordSteps(3, step =>
            {
                _robot.localScale = new Vector3(1 + step, 2, 3);
                box.PublishOnce();
            });
            _robot.localScale = Vector3.one;

            OpenReplay(file);
            ShowStep(2);
            Assert.Less(Vector3.Distance(new Vector3(3, 2, 3), _robot.localScale), 1e-4f);
            ShowStep(0);
            Assert.Less(Vector3.Distance(new Vector3(1, 2, 3), _robot.localScale), 1e-4f);
        }

        [Test]
        public void SizeIsRightBelowAStretchedObject()
        {
            _robot.localScale = new Vector3(1, 4, 1);
            var box = PublisherFor<RerunBoxPublisher>(_arm);
            var recorded = new Vector3(2, 3, 5);
            var file = RecordSteps(1, _ =>
            {
                _arm.localRotation = Quaternion.Euler(0, 0, 60);
                _arm.localScale = recorded;
                box.PublishOnce();
            });
            _arm.localRotation = Quaternion.identity;
            _arm.localScale = Vector3.one;

            OpenReplay(file);
            Assert.Less(Vector3.Distance(recorded, _arm.localScale), 1e-3f, _arm.localScale.ToString("F4"));
        }

        [Test]
        public void BoxesWithoutAnObjectAreDrawn()
        {
            PublisherFor<RerunTransformPublisher>(_robot);
            var file = RecordSteps(3, step =>
            {
                _replayed.LogTransform("world/Robot", new Vector3(10, 0, 0), Quaternion.Euler(0, 90, 0));
                _replayed.LogBoxes3D("world/Robot/found",
                    Enumerable.Range(0, 3 - step).Select(i => new Vector3(i, 2, 3)).ToArray(),
                    Enumerable.Range(0, 3 - step).Select(_ => new Vector3(0.5f, 1, 1.5f)).ToArray(),
                    Enumerable.Range(0, 3 - step).Select(_ => Quaternion.Euler(0, 0, 45)).ToArray());
            });

            OpenReplay(file);
            foreach (var step in new[] { 2, 0, 1 })
            {
                ShowStep(step);
                var boxes = DrawnBoxes().OrderBy(box => -box.position.z).ToList();
                Assert.AreEqual(3 - step, boxes.Count);
                for (var i = 0; i < boxes.Count; i++)
                {
                    AssertIsAt(boxes[i], new Vector3(13, 2, -i), Quaternion.Euler(0, 90, 0) * Quaternion.Euler(0, 0, 45));
                    Assert.Less(Vector3.Distance(new Vector3(0.5f, 1, 1.5f), boxes[i].lossyScale), 1e-4f);
                    Assert.AreEqual(Vector3.one * 2, boxes[i].GetComponent<MeshFilter>().sharedMesh.bounds.size);
                }
            }
            _replayed.StopReplay();
            Assert.IsEmpty(DrawnBoxes());
        }

        private static List<Transform> DrawnBoxes()
            => UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Select(drawn => drawn.transform).ToList();

        [Test]
        public void DrawnBoxesHaveTheirRecordedColor()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Drawing needs a graphics device.");
            OpenReplay(RecordSteps(1, _ => _replayed.LogBox3D("found", Vector3.zero, Vector3.one, Quaternion.identity, Color.green)));

            var camera = NewObject("Camera").AddComponent<Camera>();
            camera.transform.position = new Vector3(0.03f, 0.03f, -5);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.orthographic = true;
            camera.orthographicSize = 2;
            var image = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            camera.targetTexture = RenderTexture.GetTemporary(64, 64, 24);
            camera.Render();
            RenderTexture.active = camera.targetTexture;
            image.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(camera.targetTexture);
            camera.targetTexture = null;
            var colors = image.GetPixels32().Where(pixel => pixel.r + pixel.g + pixel.b > 0).ToList();
            UnityEngine.Object.DestroyImmediate(image);

            // The edges of a square that is half as wide as the image. They can be smoothed.
            Assert.That(colors.Count, Is.InRange(100, 300));
            Assert.IsTrue(colors.All(color => color.r == 0 && color.b == 0));
            Assert.AreEqual(255, colors.Max(color => color.g), string.Join(" ", colors.GroupBy(color => color.g).Select(group => $"{group.Key}x{group.Count()}")));
        }

        [Test]
        public void TooManyBoxesAreLeftOutWithAWarning()
        {
            var count = RerunReplayBoxes.MaximumBoxes + 5;
            var file = RecordSteps(1, _ => _replayed.LogBoxes3D("found",
                Enumerable.Range(0, count).Select(i => new Vector3(i, 0, 0)).ToArray(), Enumerable.Repeat(Vector3.one, count).ToArray()));
            LogAssert.Expect(LogType.Warning, new Regex("only 1000 boxes"));
            OpenReplay(file);
            Assert.AreEqual(RerunReplayBoxes.MaximumBoxes, DrawnBoxes().Count);
        }

        [Test]
        public void BoxesThatAreGoneMakeRoomForOthers()
        {
            var file = RecordSteps(3, step =>
            {
                var (many, others) = step == 0 ? (RerunReplayBoxes.MaximumBoxes, 2) : step == 1 ? (3, 4) : (0, 5);
                LogRow("many", many, 0);
                LogRow("others", others, 10);
            });
            LogAssert.Expect(LogType.Warning, new Regex("only 1000 boxes"));
            OpenReplay(file);
            foreach (var (step, count, countOfOthers) in new[] { (0, 1000, 0), (1, 7, 4), (2, 5, 5), (0, 1000, 0) })
            {
                ShowStep(step);
                var heights = DrawnBoxes().Select(box => box.position.y).ToList();
                Assert.AreEqual((count, countOfOthers), (heights.Count, heights.Count(y => Mathf.Abs(y - 10) < 1e-3f)), $"Step {step}");
            }

            void LogRow(string entityPath, int count, float height) => _replayed.LogBoxes3D(entityPath,
                Enumerable.Range(0, count).Select(i => new Vector3(i, height, 0)).ToArray(), Enumerable.Repeat(Vector3.one, count).ToArray());
        }

        [Test]
        public void ObjectsCanBeDestroyedDuringAReplay()
        {
            PublisherFor<RerunTransformPublisher>(_robot).IncludeChildren = true;
            OpenReplay(RecordRobot(3));
            UnityEngine.Object.DestroyImmediate(_arm.gameObject);
            ShowStep(1);
            Assert.AreEqual(1, _robot.position.x, 1e-4f);
        }
    }
}
