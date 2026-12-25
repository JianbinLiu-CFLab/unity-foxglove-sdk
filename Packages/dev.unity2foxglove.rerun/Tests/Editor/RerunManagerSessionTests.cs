// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Records through RerunManager and checks files, state and error messages.

using System;
using System.Collections;
using System.IO;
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
        public void OldOutputPathKeepsItsFolder()
        {
            var manager = CreateTestedManager(serialized =>
                serialized.FindProperty("_outputPath").stringValue = "../build/RRD/robot_{TIMESTAMP}.rrd");

            var migrated = new SerializedObject(manager);
            Assert.AreEqual("../build/RRD", migrated.FindProperty("_recordingDirectory").stringValue);
            Assert.AreEqual("robot", migrated.FindProperty("_recordingPrefix").stringValue);
            Assert.AreEqual(string.Empty, migrated.FindProperty("_outputPath").stringValue);
        }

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
        }
    }
}
