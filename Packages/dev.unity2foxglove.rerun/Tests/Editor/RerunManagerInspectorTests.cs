// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks the sections, the status and the buttons of the RerunManager Inspector.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport;
using Unity.RerunSDK.Transport.Grpc;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunManagerInspectorTests
    {
        private static string InspectorFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-inspector-tests");

        private RerunManager _inspected;
        private SerializedObject _settings;

        [SetUp]
        public void AddManager()
        {
            _inspected = new GameObject("Rerun").AddComponent<RerunManager>();
            _settings = new SerializedObject(_inspected);
        }

        [TearDown]
        public void RemoveManager()
        {
            _inspected.StopRecording();
            UnityEngine.Object.DestroyImmediate(_inspected.gameObject);
            if (File.Exists(InspectorFolder)) File.Delete(InspectorFolder);
            if (Directory.Exists(InspectorFolder)) Directory.Delete(InspectorFolder, recursive: true);
        }

        private RerunManagerStatus StatusWith(Action<SerializedObject> configure)
        {
            configure(_settings);
            _settings.ApplyModifiedPropertiesWithoutUndo();
            return RerunManagerStatus.From(_inspected, _settings);
        }

        private void SetMode(RerunOutputMode mode) => _settings.FindProperty("_outputMode").intValue = (int)mode;

        [Test]
        public void EveryVisibleFieldBelongsToOneSection()
        {
            var placed = RerunManagerEditor.Sections.SelectMany(section => section.Fields).ToList();
            var visible = new System.Collections.Generic.List<string>();
            var property = _settings.GetIterator();
            for (var enterChildren = true; property.NextVisible(enterChildren); enterChildren = false)
            {
                if (property.name != "m_Script")
                    visible.Add(property.name);
            }

            CollectionAssert.AreEquivalent(visible, placed);
        }

        [Test]
        public void SettingsOfAnUnusedOutputAreHidden()
        {
            Assert.IsFalse(RerunManagerEditor.IsShown("_liveEndpoint", RerunOutputMode.FileOnly));
            Assert.IsFalse(RerunManagerEditor.IsShown("_maxLiveQueueBytes", RerunOutputMode.FileOnly));
            Assert.IsFalse(RerunManagerEditor.IsShown("_recordingPrefix", RerunOutputMode.LiveOnly));
            foreach (var field in RerunManagerEditor.Sections.SelectMany(section => section.Fields))
                Assert.IsTrue(RerunManagerEditor.IsShown(field, RerunOutputMode.FileAndLive), field);
            foreach (var mode in new[] { RerunOutputMode.FileOnly, RerunOutputMode.LiveOnly })
                Assert.IsTrue(RerunManagerEditor.IsShown("_outputMode", mode));
        }

        [Test]
        public void StatusFollowsTheRecording()
        {
            var before = StatusWith(settings =>
                settings.FindProperty("_recordingDirectory").stringValue = InspectorFolder);
            Assert.AreEqual("Off", before.Recording);
            Assert.AreEqual("Off", before.Live);
            Assert.AreEqual(string.Empty, before.Problem);

            _inspected.StartRecording();
            Assert.AreEqual("Recording", RerunManagerStatus.From(_inspected, _settings).Recording);
            _inspected.StopRecording();
            var after = RerunManagerStatus.From(_inspected, _settings);
            Assert.AreEqual("Stopped", after.Recording);
            Assert.AreEqual(_inspected.ResolvedOutputPath, after.File);
        }

        [Test]
        public void StatusExplainsAFailedFolder()
        {
            File.WriteAllText(InspectorFolder, "a file where the folder should be");
            StatusWith(settings => settings.FindProperty("_recordingDirectory").stringValue = InspectorFolder);
            LogAssert.Expect(LogType.Error, new Regex(@"^\[Rerun\] Recording to .* failed: "));
            _inspected.StartRecording();
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => !_inspected.IsRecording, 5000));
            _inspected.StopRecording();

            var status = RerunManagerStatus.From(_inspected, _settings);
            Assert.AreEqual("Failed", status.Recording);
            Assert.AreEqual(_inspected.LastError, status.Problem);
            Assert.IsNotEmpty(status.Problem);
            Assert.IsFalse(status.CanOpenFolder);
        }

        [Test, UnityPlatform(RuntimePlatform.WindowsEditor)]
        public void StatusExplainsAFolderNameThatIsNotAllowed()
        {
            StatusWith(settings => settings.FindProperty("_recordingDirectory").stringValue = "<not allowed>");
            LogAssert.Expect(LogType.Error, new Regex(@"^\[Rerun\] Recording to "));
            _inspected.StartRecording();
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => !_inspected.IsRecording, 5000));
            _inspected.StopRecording();

            var status = RerunManagerStatus.From(_inspected, _settings);
            Assert.AreEqual("Failed", status.Recording);
            StringAssert.Contains("<not allowed>", status.File);
            StringAssert.IsMatch(@"^[^/\\]+\.rrd$", status.FileName);
            Assert.IsNotEmpty(status.Problem);
            Assert.IsFalse(status.CanOpenFolder);
        }

        [Test]
        public void HiddenLiveSettingsAreNotChecked()
        {
            _settings.FindProperty("_viewerExecutablePath").stringValue = "Z:/missing/rerun.exe";
            _settings.FindProperty("_connectTimeoutMs").intValue = 0;
            SetMode(RerunOutputMode.FileAndLive);
            Assert.AreEqual(2, RerunInspectorDiagnostics.CollectManagerDiagnostics(_settings, _inspected).Count(
                message => message.Severity == RerunInspectorDiagnosticSeverity.Warning));

            SetMode(RerunOutputMode.FileOnly);
            var remaining = RerunInspectorDiagnostics.CollectManagerDiagnostics(_settings, _inspected).Single();
            Assert.AreEqual(RerunInspectorDiagnosticSeverity.Info, remaining.Severity);
        }

        [Test]
        public void StatusExplainsAnUnusableEndpoint()
        {
            StatusWith(settings =>
            {
                SetMode(RerunOutputMode.LiveOnly);
                settings.FindProperty("_liveEndpoint").stringValue = "viewer";
            });
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Rerun\] Live output stopped: "));
            _inspected.StartRecording();
            _inspected.StopRecording();

            var status = RerunManagerStatus.From(_inspected, _settings);
            Assert.AreEqual("Failed", status.Live);
            Assert.IsNotEmpty(status.Problem);
            Assert.IsFalse(status.CanOpenViewer);
            Assert.IsNotEmpty(status.ViewerHint);
        }

        [Test]
        public void StatusExplainsAMissingHttpPackage()
        {
            if (RerunGrpcHttpHandler.MissingReason(RerunGrpcEndpoint.Default, null) == null)
                Assert.Ignore("YetAnotherHttpHandler is installed in this project.");

            var status = StatusWith(_ => SetMode(RerunOutputMode.LiveOnly));
            StringAssert.Contains("YetAnotherHttpHandler", status.Problem);
            Assert.AreEqual(string.Empty, StatusWith(_ => SetMode(RerunOutputMode.FileOnly)).Problem);
        }

        [Test]
        public void FileOnlyModeExplainsWhyNoViewerOpens()
        {
            var fileOnly = StatusWith(_ => SetMode(RerunOutputMode.FileOnly));
            Assert.IsFalse(fileOnly.CanOpenViewer);
            StringAssert.Contains("Output Mode", fileOnly.ViewerHint);

            var live = StatusWith(_ => SetMode(RerunOutputMode.FileAndLive));
            Assert.IsTrue(live.CanOpenViewer);
            Assert.AreEqual(string.Empty, live.ViewerHint);
        }

        [Test]
        public void RemoteAndEncryptedViewersCannotBeOpened()
        {
            foreach (var endpoint in new[]
                { "rerun+https://127.0.0.1:9876/proxy", "rerun+http://192.0.2.1:9876/proxy" })
            {
                var status = StatusWith(settings =>
                {
                    SetMode(RerunOutputMode.LiveOnly);
                    settings.FindProperty("_liveEndpoint").stringValue = endpoint;
                });
                Assert.IsFalse(status.CanOpenViewer, endpoint);
                Assert.IsNotEmpty(status.ViewerHint, endpoint);
            }
        }

        [Test]
        public void FolderChecksOfferARepair()
        {
            _settings.FindProperty("_recordingDirectory").stringValue =
                "../Packages/dev.unity2foxglove.rerun/Recordings";
            _settings.ApplyModifiedPropertiesWithoutUndo();

            var diagnostic = RerunInspectorDiagnostics.CollectManagerDiagnostics(_settings, _inspected).Single();
            StringAssert.Contains("Recording Directory", diagnostic.Message);
            Assert.IsTrue(RerunInspectorDiagnostics.ApplyRepair(_settings, diagnostic));
            Assert.AreEqual(string.Empty, _settings.FindProperty("_recordingDirectory").stringValue);
        }

        [Test]
        public void InvalidPrefixIsReported()
        {
            _settings.FindProperty("_recordingPrefix").stringValue = "robot:1";
            _settings.ApplyModifiedPropertiesWithoutUndo();

            var diagnostic = RerunInspectorDiagnostics.CollectManagerDiagnostics(_settings, _inspected).Single();
            StringAssert.Contains("Recording Prefix", diagnostic.Message);
            Assert.IsTrue(RerunInspectorDiagnostics.ApplyRepair(_settings, diagnostic));
            Assert.AreEqual(
                RerunRecordingPath.DefaultPrefix, _settings.FindProperty("_recordingPrefix").stringValue);
        }

        [Test]
        public void FolderButtonNeedsAnExistingFolder()
        {
            Action<SerializedObject> useFolder = settings =>
                settings.FindProperty("_recordingDirectory").stringValue = InspectorFolder;
            Assert.IsFalse(StatusWith(useFolder).CanOpenFolder);

            Directory.CreateDirectory(InspectorFolder);
            var status = StatusWith(useFolder);
            Assert.IsTrue(status.CanOpenFolder);
            Assert.AreEqual(Path.GetFullPath(InspectorFolder), status.Folder);
        }

        [Test]
        public void FolderButtonOpensTheLastRecording()
        {
            StatusWith(settings => settings.FindProperty("_recordingDirectory").stringValue = InspectorFolder);
            _inspected.StartRecording();
            _inspected.StopRecording();

            var status = StatusWith(settings => settings.FindProperty("_recordingDirectory").stringValue = "elsewhere");
            Assert.IsTrue(status.CanOpenFolder);
            Assert.AreEqual(Path.GetFullPath(InspectorFolder), status.Folder);
        }

        [Test]
        public void OpeningTheViewerReportsThePortOrTheReason()
        {
            var request = _inspected.CreateViewerRequest(openedByUser: true);
            request.AllowAttach = true;
            var running = new RerunViewerLauncher(probe: (endpoint, timeoutMs, pin) => true);
            StringAssert.Contains(
                "9876", RerunManagerEditor.OpenViewerAsync(request, default, running).GetAwaiter().GetResult());

            request.Endpoint = request.Endpoint.WithPort(RerunGrpcViewerProbe.FindAvailableLoopbackPort(IPAddress.Loopback));
            request.ExecutablePath = "Z:/missing/rerun.exe";
            StringAssert.Contains(
                "Z:/missing/rerun.exe", RerunManagerEditor.OpenViewerAsync(request, default).GetAwaiter().GetResult());
        }

        private void OpenRunningViewer(Action whileOpening = null)
        {
            using var mayAnswer = new System.Threading.ManualResetEventSlim();
            RerunManagerEditor.OpenViewer(_inspected, new RerunViewerLauncher(probe: (endpoint, timeoutMs, pin) =>
            {
                mayAnswer.Wait();
                return true;
            }));
            Assert.IsTrue(RerunManagerEditor.IsOpeningViewer);
            whileOpening?.Invoke();
            mayAnswer.Set();
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => !RerunManagerEditor.IsOpeningViewer, 5000));
        }

        [Test]
        public void ViewerAnswerBelongsToItsManagerAndSettings()
        {
            StatusWith(settings => settings.FindProperty("_autoLaunchViewer").boolValue = false);
            OpenRunningViewer();
            StringAssert.Contains("9876", RerunManagerEditor.ViewerAnswer(_inspected));

            StatusWith(settings => settings.FindProperty("_recordingPrefix").stringValue = "other");
            StringAssert.Contains("9876", RerunManagerEditor.ViewerAnswer(_inspected));
            var other = new GameObject("Other").AddComponent<RerunManager>();
            Assert.AreEqual(string.Empty, RerunManagerEditor.ViewerAnswer(other));
            UnityEngine.Object.DestroyImmediate(other.gameObject);
            StringAssert.Contains("9876", RerunManagerEditor.ViewerAnswer(_inspected));

            StatusWith(settings => settings.FindProperty("_liveEndpoint").stringValue = "rerun+http://127.0.0.1:9911/proxy");
            Assert.AreEqual(string.Empty, RerunManagerEditor.ViewerAnswer(_inspected));
        }

        [Test]
        public void SettingsThatChangeWhileTheViewerOpensHideItsAnswer()
        {
            StatusWith(settings => settings.FindProperty("_autoLaunchViewer").boolValue = false);
            OpenRunningViewer(() => StatusWith(settings =>
                settings.FindProperty("_liveEndpoint").stringValue = "rerun+http://127.0.0.1:9911/proxy"));
            Assert.AreEqual(string.Empty, RerunManagerEditor.ViewerAnswer(_inspected));
        }

        [Test]
        public void RepairOfTheViewerPathHidesTheOldAnswer()
        {
            StatusWith(settings =>
            {
                SetMode(RerunOutputMode.FileAndLive);
                settings.FindProperty("_autoLaunchViewer").boolValue = false;
                settings.FindProperty("_viewerExecutablePath").stringValue = "Z:/missing/rerun.exe";
            });
            OpenRunningViewer();
            // Without this, the path is not used and needs no repair.
            StatusWith(settings => settings.FindProperty("_autoLaunchViewer").boolValue = true);
            Assert.IsNotEmpty(RerunManagerEditor.ViewerAnswer(_inspected));

            var repair = RerunInspectorDiagnostics.CollectManagerDiagnostics(_settings, _inspected).Single(
                message => message.RepairAction == RerunInspectorRepairAction.ClearViewerExecutablePath);
            Assert.IsTrue(RerunInspectorDiagnostics.ApplyRepair(_settings, repair));
            Assert.AreEqual(string.Empty, RerunManagerEditor.ViewerAnswer(_inspected));
        }

        [Test]
        public void LiveOnlyRunsWithoutAnRrdRecording()
        {
            if (RerunGrpcHttpHandler.MissingReason(RerunGrpcEndpoint.Default, null) != null)
                Assert.Ignore("Live output needs YetAnotherHttpHandler.");
            StatusWith(settings =>
            {
                SetMode(RerunOutputMode.LiveOnly);
                settings.FindProperty("_autoLaunchViewer").boolValue = false;
                settings.FindProperty("_liveEndpoint").stringValue =
                    $"rerun+http://127.0.0.1:{RerunGrpcViewerProbe.FindAvailableLoopbackPort(IPAddress.Loopback)}/proxy";
            });
            _inspected.StartRecording();
            Assert.IsTrue(_inspected.IsRecording);
            Assert.AreEqual("Off", RerunManagerStatus.From(_inspected, _settings).Recording);
        }

        [Test]
        public void ViewerRequestUsesTheConfiguredPortWhenAutoLaunchIsOff()
        {
            StatusWith(settings =>
            {
                settings.FindProperty("_autoLaunchViewer").boolValue = false;
                settings.FindProperty("_liveEndpoint").stringValue = "rerun+http://127.0.0.1:9911/proxy";
            });

            var request = _inspected.CreateViewerRequest(openedByUser: true);
            Assert.AreEqual(9911, request.Endpoint.Port);
            Assert.IsTrue(request.AutoLaunch);
            Assert.IsTrue(request.AllowAttach);
        }
    }
}
