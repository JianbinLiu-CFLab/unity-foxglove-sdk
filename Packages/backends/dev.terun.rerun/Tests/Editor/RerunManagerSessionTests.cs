// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Records through RerunManager and checks files, state and error messages.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport.Grpc;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunManagerSessionTests
    {
        private static string ScratchFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-manager-tests");

        private RerunManager _tested;

        [TearDown]
        public void StopAndCleanUp()
        {
            if (_tested != null)
            {
                _tested.StopRecording();
                UnityEngine.Object.DestroyImmediate(_tested.gameObject);
            }
            if (File.Exists(ScratchFolder)) File.Delete(ScratchFolder);
            if (Directory.Exists(ScratchFolder)) Directory.Delete(ScratchFolder, recursive: true);
        }

        private RerunManager CreateTestedManager(Action<SerializedObject> configure)
        {
            _tested = new GameObject("Rerun").AddComponent<RerunManager>();
            var serialized = new SerializedObject(_tested);
            configure(serialized);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return _tested;
        }

        private RerunManager CreateFileManager() => CreateTestedManager(
            serialized => serialized.FindProperty("_recordingDirectory").stringValue = ScratchFolder);

        [Test]
        public void NewManagerRecordsUnderTheProject()
        {
            var folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings"));
            var folderExisted = Directory.Exists(folder);
            var manager = CreateTestedManager(_ => { });
            manager.StartRecording();
            manager.StopRecording();
            try
            {
                Assert.AreEqual(string.Empty, manager.LastError);
                Assert.AreEqual(folder, Path.GetDirectoryName(Path.GetFullPath(manager.ResolvedOutputPath)));
                Assert.IsTrue(Regex.IsMatch(
                    Path.GetFileName(manager.ResolvedOutputPath), @"^unity_recording_\d{8}_\d{6}_\d{7}Z\.rrd$"));
                Assert.IsTrue(File.Exists(manager.ResolvedOutputPath));
            }
            finally
            {
                File.Delete(manager.ResolvedOutputPath);
                if (!folderExisted) Directory.Delete(folder);
            }
        }

        [Test]
        public void BurstOfRowsIsWrittenCompletely()
        {
            var manager = CreateFileManager();
            manager.StartRecording();
            for (var i = 0; i < 2000; i++)
                manager.LogScalar("metrics/burst", i);
            manager.StopRecording();

            var diagnostics = manager.GetRecordingDiagnostics();
            Assert.AreEqual(2000, diagnostics.Written);
            Assert.AreEqual(0, diagnostics.Dropped);
            Assert.AreEqual(string.Empty, manager.LastError);
        }

        [Test]
        public void PointsAreWrittenInRerunCoordinates()
        {
            var manager = CreateFileManager();
            manager.StartRecording();
            manager.LogPoints3D("world/points", new[] { new Vector3(1.25f, 2.5f, 3.75f) }, Color.red, 0.0625f);
            manager.StopRecording();

            var expected = RerunCoordinateConverter.ToRerunPosition(new Vector3(1.25f, 2.5f, 3.75f));
            var bytes = new byte[12];
            Buffer.BlockCopy(new[] { expected.x, expected.y, expected.z }, 0, bytes, 0, bytes.Length);
            StringAssert.Contains(
                BitConverter.ToString(bytes), BitConverter.ToString(File.ReadAllBytes(manager.ResolvedOutputPath)));
        }

        [Test]
        public void UnwritableFolderIsExplained()
        {
            File.WriteAllText(ScratchFolder, "a file where the folder should be");
            var manager = CreateFileManager();
            LogAssert.Expect(LogType.Error, new Regex(@"^\[Rerun\] Recording to .* failed: "));
            manager.StartRecording();
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => !manager.IsRecording, 5000));
            manager.LogScalar("metrics/ignored", 1);
            manager.StopRecording();

            Assert.IsNotEmpty(manager.LastError);
            Assert.AreEqual(0, manager.GetRecordingDiagnostics().Written);
        }

        [Test]
        public void RowStaysWithTheRecordingItStartedIn()
        {
            var manager = CreateFileManager();
            manager.StartRecording();
            manager.LogPoints3D("world/points", new RestartingPoints(() =>
            {
                manager.StopRecording();
                manager.StartRecording();
            }), Color.red);
            manager.StopRecording();

            Assert.AreEqual(2, Directory.GetFiles(ScratchFolder, "*.rrd").Length);
            Assert.AreEqual(0, manager.GetRecordingDiagnostics().Written);
        }

        [Test]
        public void RefusedLiveEndpointIsNotAnnouncedAsARecording()
        {
            var manager = CreateTestedManager(serialized =>
            {
                serialized.FindProperty("_outputMode").intValue = (int)RerunOutputMode.LiveOnly;
                serialized.FindProperty("_liveEndpoint").stringValue = "rerun+http://10.0.0.5:9876/proxy";
            });
            var messages = new List<string>();
            void Remember(string message, string stackTrace, LogType type) => messages.Add(message);

            LogAssert.Expect(LogType.Warning, new Regex("Live output stopped: Plaintext live transport"));
            Application.logMessageReceived += Remember;
            try
            {
                manager.StartRecording();
                Assert.IsFalse(manager.IsRecording);
                manager.StopRecording();
            }
            finally { Application.logMessageReceived -= Remember; }

            Assert.AreEqual(1, messages.Count, string.Join("\n", messages));
            StringAssert.Contains("Plaintext live transport", manager.LastError);
        }

        [Test]
        public void ViewerSettingsAreTakenWhenTheRecordingStarts()
        {
            var manager = CreateTestedManager(serialized =>
            {
                serialized.FindProperty("_liveEndpoint").stringValue =
                    $"rerun+http://127.0.0.1:{RerunGrpcViewerProbe.FindAvailableLoopbackPort(IPAddress.Loopback)}/proxy";
                serialized.FindProperty("_allowAttachToExistingViewer").boolValue = true;
                serialized.FindProperty("_viewerExecutablePath").stringValue = "missing/first/rerun.exe";
            });
            var prepare = manager.CreateSessionOptions().PrepareLiveEndpoint;

            var edited = new SerializedObject(manager);
            edited.FindProperty("_liveEndpoint").stringValue = "not an address";
            edited.FindProperty("_viewerExecutablePath").stringValue = "missing/second/rerun.exe";
            edited.ApplyModifiedPropertiesWithoutUndo();

            var error = Assert.Throws<InvalidOperationException>(
                () => prepare(System.Threading.CancellationToken.None));
            StringAssert.Contains("missing/first/rerun.exe", error.Message);
        }

        [Test]
        public void MissingHttpPackageIsExplained()
        {
            if (RerunGrpcHttpHandler.MissingReason(RerunGrpcEndpoint.Default, null) == null)
                Assert.Ignore("YetAnotherHttpHandler is installed in this project.");

            var manager = CreateTestedManager(serialized =>
            {
                serialized.FindProperty("_recordingDirectory").stringValue = ScratchFolder;
                serialized.FindProperty("_outputMode").intValue = (int)RerunOutputMode.FileAndLive;
            });
            LogAssert.Expect(LogType.Warning, new Regex("YetAnotherHttpHandler"));
            manager.StartRecording();
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(
                () => manager.LiveState == RerunLiveState.Failed, 5000));
            manager.LogScalar("metrics/file", 1);
            manager.StopRecording();

            StringAssert.Contains("YetAnotherHttpHandler", manager.LastError);
            Assert.AreEqual(1, manager.GetRecordingDiagnostics().Written);
        }

        [Test]
        public void RepeatedRunsReleaseEverything()
        {
            var manager = CreateFileManager();
            for (var run = 0; run < 20; run++)
            {
                manager.StartRecording();
                Assert.IsTrue(manager.IsRecording);
                manager.LogScalar("metrics/run", run);
                manager.StopRecording();

                Assert.IsFalse(manager.IsRecording);
                Assert.IsFalse(manager.GetRecordingDiagnostics().StopTimedOut);
                using (var file = new FileStream(
                    manager.ResolvedOutputPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.Greater(file.Length, 64);
            }
            Assert.AreEqual(20, Directory.GetFiles(ScratchFolder, "*.rrd").Length);
        }

        [Test]
        public void EveryRecordingContainsTheCameraSettings()
        {
            var manager = CreateFileManager();
            manager.gameObject.AddComponent<Camera>();
            var publisher = manager.gameObject.AddComponent<RerunPinholeCameraPublisher>();
            publisher.Manager = manager;
            publisher.TargetCamera = manager.GetComponent<Camera>();
            for (var run = 0; run < 2; run++)
            {
                manager.StartRecording();
                publisher.PublishOnce();
                manager.StopRecording();
                StringAssert.Contains("Pinhole:image_from_camera",
                    System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(manager.ResolvedOutputPath)));
            }
        }

        [Test]
        public void OpeningTheViewerByHandLaunchesOneWithoutAutoLaunch()
        {
            var manager = CreateTestedManager(serialized =>
                serialized.FindProperty("_autoLaunchViewer").boolValue = false);

            Assert.IsFalse(manager.CreateViewerRequest(openedByUser: false).AutoLaunch);
            var request = manager.CreateViewerRequest(openedByUser: true);
            Assert.IsTrue(request.AutoLaunch);
            Assert.IsTrue(request.AllowAttach);
        }

        [UnityTest]
        public IEnumerator DisablingStopsAndEnablingRestarts()
        {
            CreateFileManager();
            yield return new EnterPlayMode();
            yield return null;

            // Entering Play reloads the scripts, so the Manager has to be looked up again.
            var manager = UnityEngine.Object.FindObjectOfType<RerunManager>();
            Assert.IsTrue(manager.IsRecording);
            var firstFile = manager.ResolvedOutputPath;
            manager.enabled = false;
            Assert.IsFalse(manager.IsRecording);
            Assert.AreEqual(string.Empty, manager.LastError);
            using (new FileStream(firstFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }

            manager.enabled = true;
            Assert.IsTrue(manager.IsRecording);
            Assert.AreNotEqual(firstFile, manager.ResolvedOutputPath);
            yield return new ExitPlayMode();
            // Leaving Play reloads the scripts too; without this the Manager stays in the scene for later tests.
            _tested = UnityEngine.Object.FindObjectOfType<RerunManager>();
        }

        [UnityTest]
        public IEnumerator ReplayGoesOnWhileTheGameTimeStandsStill()
        {
            var manager = CreateFileManager();
            manager.StartRecording();
            for (var second = 0; second < 60; second++)
            {
                manager.SetTimeTimestampNs("source_time", (1_700_000_000L + second) * 1_000_000_000L);
                manager.LogTransform("Rerun", Vector3.zero, Quaternion.identity);
            }
            manager.StopRecording();
            var settings = new SerializedObject(manager);
            settings.FindProperty("_enableReplay").boolValue = true;
            settings.FindProperty("_replayFilePath").stringValue = manager.ResolvedOutputPath;
            settings.ApplyModifiedPropertiesWithoutUndo();
            yield return new EnterPlayMode();

            manager = UnityEngine.Object.FindObjectOfType<RerunManager>();
            for (var limit = DateTime.UtcNow.AddSeconds(20); manager.ReplayTime <= 0 && DateTime.UtcNow < limit;) yield return null;
            Assert.AreEqual(RerunReplayState.Playing, manager.ReplayState);
            Time.timeScale = 0;
            yield return null;
            yield return null;
            var stopped = manager.ReplayTime;
            for (var limit = DateTime.UtcNow.AddSeconds(5); manager.ReplayTime < stopped + 0.05 && DateTime.UtcNow < limit;) yield return null;
            var gone = manager.ReplayTime - stopped;
            Time.timeScale = 1;
            yield return new ExitPlayMode();
            _tested = UnityEngine.Object.FindObjectOfType<RerunManager>();
            Assert.GreaterOrEqual(gone, 0.05);
        }

        [UnityTest]
        public IEnumerator ATimelineThatStartsWithinAFrameGetsThePosesAboveAtOnce()
        {
            var cart = new GameObject("Cart").AddComponent<RerunTransformPublisher>();
            cart.transform.SetParent(CreateTestedManager(serialized =>
            {
                serialized.FindProperty("_recordingDirectory").stringValue = ScratchFolder;
                serialized.FindProperty("_recordingCompression").intValue = (int)RerunRecordingCompression.None;
            }).transform, false);
            yield return new EnterPlayMode();

            var manager = UnityEngine.Object.FindObjectOfType<RerunManager>();
            cart = UnityEngine.Object.FindObjectOfType<RerunTransformPublisher>();
            manager.StopRecording();
            manager.StartRecording();
            cart.PublishRateHz = 0.001f;
            cart.PublishIfDue(isNeeded: false);
            manager.Poses.PlacesOf("world/Rerun/Cart/cloud");
            manager.SetTimeSequence("step", 7);
            for (var i = 0; i < 3; i++) manager.Poses.PlacesOf("world/Rerun/Cart/cloud");
            manager.StopRecording();
            var file = manager.ResolvedOutputPath;
            yield return new ExitPlayMode();
            _tested = UnityEngine.Object.FindObjectOfType<RerunManager>();

            var poses = RerunRecordedRow.RowsIn(file).Where(row => row.HasColumn("Transform3D:translation")).ToArray();
            CollectionAssert.AreEqual(new[] { false, true }, poses.Select(row => row.HasColumn("step")));
        }

        /// <summary>One point; asking for the count runs an action first.</summary>
        private sealed class RestartingPoints : IReadOnlyList<Vector3>
        {
            private Action _whenCounted;

            internal RestartingPoints(Action whenCounted) => _whenCounted = whenCounted;

            public int Count
            {
                get
                {
                    var action = _whenCounted;
                    _whenCounted = null;
                    action?.Invoke();
                    return 1;
                }
            }

            public Vector3 this[int index] => Vector3.one;

            public IEnumerator<Vector3> GetEnumerator()
            {
                yield return Vector3.one;
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
