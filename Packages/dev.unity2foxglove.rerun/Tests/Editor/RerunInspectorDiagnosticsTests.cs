// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Package-scoped Unity EditMode behavioral tests for Phase 17 Inspector Preflight, Undo repairs, and F3 wiring.

using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunInspectorDiagnosticsTests
    {
        private SceneSetup[] _savedSceneSetup;
        private bool _capturedSceneSetup;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _savedSceneSetup = null;
            _capturedSceneSetup = false;

            if (!TryBeginSceneIsolation(
                Application.isBatchMode,
                HasDirtyOrUnsavedOpenScene(),
                EditorSceneManager.GetSceneManagerSetup,
                out _savedSceneSetup))
            {
                Assert.Inconclusive(
                    "Save or close dirty/unsaved scenes before running RerunInspectorDiagnosticsTests to avoid discarding unsaved work.");
            }

            _capturedSceneSetup = true;
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            EndSceneIsolation(
                ref _capturedSceneSetup,
                ref _savedSceneSetup,
                EditorSceneManager.RestoreSceneManagerSetup,
                () => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single));
        }

        private static bool HasDirtyOrUnsavedOpenScene()
        {
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var openScene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (openScene.isDirty || (string.IsNullOrEmpty(openScene.path) && openScene.rootCount > 0))
                    return true;
            }

            return false;
        }

        internal static bool TryBeginSceneIsolation(
            bool isBatchMode,
            bool hasDirtyOrUnsavedScene,
            System.Func<SceneSetup[]> captureSetup,
            out SceneSetup[] savedSceneSetup)
        {
            if (!isBatchMode && hasDirtyOrUnsavedScene)
            {
                savedSceneSetup = null;
                return false;
            }

            savedSceneSetup = captureSetup();
            return true;
        }

        internal static void EndSceneIsolation(
            ref bool capturedSceneSetup,
            ref SceneSetup[] savedSceneSetup,
            System.Action<SceneSetup[]> restoreSetup,
            System.Action createEmptyScene)
        {
            if (!capturedSceneSetup)
                return;

            var saved = savedSceneSetup;
            savedSceneSetup = null;
            capturedSceneSetup = false;

            if (saved != null && saved.Any(s => !string.IsNullOrEmpty(s.path)))
            {
                restoreSetup(saved);
            }
            else
            {
                createEmptyScene();
            }
        }

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        // ---- Manager Preflight & Safe Repairs (with Undo) ----

        [Test]
        public void DefaultManagerProducesNoWarningsOrErrors()
        {
            var manager = new GameObject("Rerun").AddComponent<RerunManager>();
            var serialized = new SerializedObject(manager);

            var diagnostics = RerunInspectorDiagnostics.CollectManagerDiagnostics(serialized, manager).ToList();

            Assert.That(diagnostics, Has.None.Matches<RerunInspectorDiagnostic>(
                d => d.Severity != RerunInspectorDiagnosticSeverity.Info));
            Assert.That(diagnostics, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Message.Contains("No preflight issues")));
        }

        [Test]
        public void ManagerDiagnosticsWarnOnBlankApplicationIdAndOutputPathIssuesAndRepairWithUndo()
        {
            var manager = new GameObject("Rerun").AddComponent<RerunManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("_applicationId").stringValue = "   ";
            serialized.FindProperty("_outputPath").stringValue = "../Packages/dev.unity2foxglove.rerun/Recordings/fixed.rrd";
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var diagnostics = RerunInspectorDiagnostics.CollectManagerDiagnostics(serialized, manager).ToList();

            Assert.That(diagnostics, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("Application Id")));
            Assert.That(diagnostics, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning &&
                     d.RepairAction == RerunInspectorRepairAction.ResetOutputPath &&
                     d.Message.Contains("package")));
            Assert.That(diagnostics, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("{TIMESTAMP}")));

            // Apply ResetOutputPath repair and verify Undo reverts it.
            var resetDiag = diagnostics.First(d => d.RepairAction == RerunInspectorRepairAction.ResetOutputPath);
            Undo.IncrementCurrentGroup();
            Assert.IsTrue(RerunInspectorDiagnostics.ApplyRepair(serialized, resetDiag));
            serialized.Update();
            Assert.AreEqual(RerunInspectorDiagnostics.DefaultOutputPath, serialized.FindProperty("_outputPath").stringValue);

            Undo.PerformUndo();
            serialized.Update();
            Assert.AreEqual("../Packages/dev.unity2foxglove.rerun/Recordings/fixed.rrd", serialized.FindProperty("_outputPath").stringValue);
        }

        [Test]
        public void ManagerDiagnosticsEnforceCaseSensitiveTimestampToken()
        {
            var manager = new GameObject("Rerun").AddComponent<RerunManager>();
            var serialized = new SerializedObject(manager);

            foreach (var badTokenPath in new[] { "../build/RRD/record_{timestamp}.rrd", "../build/RRD/record_{Timestamp}.rrd" })
            {
                serialized.FindProperty("_outputPath").stringValue = badTokenPath;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                var diags = RerunInspectorDiagnostics.CollectManagerDiagnostics(serialized, manager).ToList();
                Assert.That(diags, Has.Some.Matches<RerunInspectorDiagnostic>(
                    d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("{TIMESTAMP}")),
                    $"Expected case-sensitive timestamp warning for {badTokenPath}");
            }

            serialized.FindProperty("_outputPath").stringValue = "../build/RRD/record_{TIMESTAMP}.rrd";
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var okDiags = RerunInspectorDiagnostics.CollectManagerDiagnostics(serialized, manager).ToList();
            Assert.That(okDiags, Has.None.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("{TIMESTAMP}")));
        }

        [Test]
        public void ManagerDiagnosticsWarnOnLz4WithLiveInvalidEndpointPlaintextRemoteAndCertPin()
        {
            var manager = new GameObject("Rerun").AddComponent<RerunManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("_outputMode").intValue = (int)RerunOutputMode.FileAndLive;
            serialized.FindProperty("_recordingCompression").intValue = (int)RerunRecordingCompression.Lz4;
            serialized.FindProperty("_liveEndpoint").stringValue = "not-a-valid-endpoint";
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var badEndpointDiags = RerunInspectorDiagnostics.CollectManagerDiagnostics(serialized, manager).ToList();
            Assert.That(badEndpointDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message.Contains("uncompressed")));
            Assert.That(badEndpointDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("Live Endpoint is invalid")));

            // Plaintext non-loopback endpoint rejected by default + pin on non-HTTPS endpoint.
            serialized.FindProperty("_liveEndpoint").stringValue = "rerun+http://10.0.0.5:9876/proxy";
            serialized.FindProperty("_allowInsecureRemoteEndpoint").boolValue = false;
            serialized.FindProperty("_liveExpectedServerCertSha256").stringValue = new string('a', 64);
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var remotePlainDiags = RerunInspectorDiagnostics.CollectManagerDiagnostics(serialized, manager).ToList();
            Assert.That(remotePlainDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("plaintext rerun+http://")));
            Assert.That(remotePlainDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("applies only to TLS")));

            // HTTPS remote endpoint with malformed SHA-256 pin warns; valid 64-char hex pin clears.
            serialized.FindProperty("_liveEndpoint").stringValue = "rerun+https://10.0.0.5:9876/proxy";
            serialized.FindProperty("_liveExpectedServerCertSha256").stringValue = "zz-not-hex";
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var badPinDiags = RerunInspectorDiagnostics.CollectManagerDiagnostics(serialized, manager).ToList();
            Assert.That(badPinDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("64-character hexadecimal")));

            serialized.FindProperty("_liveExpectedServerCertSha256").stringValue =
                "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var validTlsDiags = RerunInspectorDiagnostics.CollectManagerDiagnostics(serialized, manager).ToList();
            Assert.That(validTlsDiags, Has.None.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning));
        }

        [Test]
        public void ManagerDiagnosticsWarnAndRepairViewerPathLiveBudgetsAndRunInBackground()
        {
            var manager = new GameObject("Rerun").AddComponent<RerunManager>();
            // Sidecar bridge present even in FileOnly should warn when _runInBackground is false.
            new GameObject("Control").AddComponent<RerunInteractiveControlBridge>();

            var serialized = new SerializedObject(manager);
            serialized.FindProperty("_viewerExecutablePath").stringValue = "Z:/definitely/missing/rerun.exe";
            serialized.FindProperty("_connectTimeoutMs").intValue = 0;
            serialized.FindProperty("_maxLiveQueueBytes").longValue = 1024;
            serialized.FindProperty("_maxLiveSingleMessageBytes").longValue = 4096;
            serialized.FindProperty("_liveWriteTimeoutMs").intValue = 0;
            serialized.FindProperty("_runInBackground").boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var diagnostics = RerunInspectorDiagnostics.CollectManagerDiagnostics(serialized, manager).ToList();

            var clearViewer = diagnostics.FirstOrDefault(d => d.RepairAction == RerunInspectorRepairAction.ClearViewerExecutablePath);
            var resetLive = diagnostics.FirstOrDefault(d => d.RepairAction == RerunInspectorRepairAction.ResetLiveDefaults);
            var enableBg = diagnostics.FirstOrDefault(d => d.RepairAction == RerunInspectorRepairAction.EnableRunInBackground);

            Assert.IsNotNull(clearViewer);
            Assert.IsNotNull(resetLive);
            Assert.IsNotNull(enableBg);

            Assert.IsTrue(RerunInspectorDiagnostics.ApplyRepair(serialized, clearViewer));
            Assert.IsTrue(RerunInspectorDiagnostics.ApplyRepair(serialized, resetLive));
            Assert.IsTrue(RerunInspectorDiagnostics.ApplyRepair(serialized, enableBg));

            serialized.Update();
            Assert.AreEqual(string.Empty, serialized.FindProperty("_viewerExecutablePath").stringValue);
            Assert.AreEqual(RerunInspectorDiagnostics.DefaultConnectTimeoutMs, serialized.FindProperty("_connectTimeoutMs").intValue);
            Assert.AreEqual(RerunInspectorDiagnostics.DefaultReconnectDelayMs, serialized.FindProperty("_reconnectDelayMs").intValue);
            Assert.AreEqual(RerunInspectorDiagnostics.DefaultMaxLiveQueueMessages, serialized.FindProperty("_maxLiveQueueMessages").intValue);
            Assert.AreEqual(RerunInspectorDiagnostics.DefaultMaxLiveQueueBytes, serialized.FindProperty("_maxLiveQueueBytes").longValue);
            Assert.AreEqual(RerunInspectorDiagnostics.DefaultMaxLiveSingleMessageBytes, serialized.FindProperty("_maxLiveSingleMessageBytes").longValue);
            Assert.AreEqual(RerunInspectorDiagnostics.DefaultLiveWriteTimeoutMs, serialized.FindProperty("_liveWriteTimeoutMs").intValue);
            Assert.IsTrue(serialized.FindProperty("_runInBackground").boolValue);
        }

        // ---- Shared Publisher Preflight (Manager resolution, Entity Path parity, Cadence, Camera states) ----

        [Test]
        public void PublisherDiagnosticsHandleZeroOneAndMultipleManagersWithUndoableAssign()
        {
            var publisher = new GameObject("Text").AddComponent<RerunTextLogPublisher>();
            var serialized = new SerializedObject(publisher);

            // 0 managers -> warning
            var zeroDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(serialized, publisher).ToList();
            Assert.That(zeroDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("No RerunManager")));

            // 1 manager -> Info + AssignFoundManager repair
            var managerA = new GameObject("Rerun A").AddComponent<RerunManager>();
            var oneDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(serialized, publisher).ToList();
            var assignDiag = oneDiags.FirstOrDefault(d => d.RepairAction == RerunInspectorRepairAction.AssignFoundManager);
            Assert.IsNotNull(assignDiag);

            Undo.IncrementCurrentGroup();
            Assert.IsTrue(RerunInspectorDiagnostics.ApplyRepair(serialized, assignDiag));
            serialized.Update();
            Assert.AreSame(managerA, serialized.FindProperty("_manager").objectReferenceValue);

            Undo.PerformUndo();
            serialized.Update();
            Assert.IsNull(serialized.FindProperty("_manager").objectReferenceValue);

            // 2 managers -> warning and NO silent auto-assign repair
            new GameObject("Rerun B").AddComponent<RerunManager>();
            var multiDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(serialized, publisher).ToList();
            Assert.That(multiDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("Multiple RerunManager")));
            Assert.That(multiDiags, Has.None.Matches<RerunInspectorDiagnostic>(
                d => d.RepairAction == RerunInspectorRepairAction.AssignFoundManager));
        }

        [Test]
        public void PublisherEntityPathPreviewMatchesRuntimeAcrossTargetAwarePublishers()
        {
            new GameObject("Rerun").AddComponent<RerunManager>();

            var targetGo = new GameObject("RobotArm");
            var explicitCamGo = new GameObject("StereoLeftCam");
            var explicitCam = explicitCamGo.AddComponent<Camera>();
            var mainCamGo = new GameObject("MainSceneCam") { tag = "MainCamera" };
            mainCamGo.AddComponent<Camera>();

            // 1. Transform publisher with explicit Target (test both uncommitted and committed SerializedObject).
            var transformPub = new GameObject("TransformHost").AddComponent<RerunTransformPublisher>();
            var transformSo = new SerializedObject(transformPub);
            transformSo.FindProperty("_target").objectReferenceValue = targetGo.transform;
            var uncommittedTransformDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(transformSo, transformPub).ToList();
            Assert.That(uncommittedTransformDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Message.Contains("world/RobotArm")), "Expected uncommitted Target preview to resolve to RobotArm.");
            transformSo.ApplyModifiedPropertiesWithoutUndo();
            var expectedTransformPath = transformPub.ResolveEntityPath();
            var committedTransformDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(transformSo, transformPub).ToList();
            Assert.That(committedTransformDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Message.Contains(expectedTransformPath)));

            // 2. Scalar publisher: TransformPositionX uses Target; Fps stays on publisher host.
            var scalarPub = new GameObject("ScalarHost").AddComponent<RerunScalarPublisher>();
            var scalarSo = new SerializedObject(scalarPub);
            scalarSo.FindProperty("_source").intValue = (int)RerunScalarSource.TransformPositionX;
            scalarSo.FindProperty("_target").objectReferenceValue = targetGo.transform;
            scalarSo.ApplyModifiedPropertiesWithoutUndo();
            var expectedScalarTransformPath = scalarPub.ResolveEntityPath();
            Assert.AreEqual("world/RobotArm", expectedScalarTransformPath);
            var scalarTransformDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(scalarSo, scalarPub).ToList();
            Assert.That(scalarTransformDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Message.Contains(expectedScalarTransformPath)));

            scalarSo.FindProperty("_source").intValue = (int)RerunScalarSource.Fps;
            scalarSo.ApplyModifiedPropertiesWithoutUndo();
            var expectedScalarFpsPath = scalarPub.ResolveEntityPath();
            Assert.AreEqual("world/ScalarHost", expectedScalarFpsPath);
            var scalarFpsDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(scalarSo, scalarPub).ToList();
            Assert.That(scalarFpsDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Message.Contains(expectedScalarFpsPath)));

            // 3. CameraImage publisher: explicit Camera vs Camera.main fallback.
            var camImgPub = new GameObject("CamImgHost").AddComponent<RerunCameraImagePublisher>();
            var camImgSo = new SerializedObject(camImgPub);
            var expectedMainCamImgPath = camImgPub.ResolveEntityPath();
            Assert.AreEqual("world/MainSceneCam", expectedMainCamImgPath);
            var mainCamImgDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(camImgSo, camImgPub).ToList();
            Assert.That(mainCamImgDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Message.Contains(expectedMainCamImgPath)));

            camImgSo.FindProperty("_camera").objectReferenceValue = explicitCam;
            camImgSo.ApplyModifiedPropertiesWithoutUndo();
            var expectedExplicitCamImgPath = camImgPub.ResolveEntityPath();
            Assert.AreEqual("world/StereoLeftCam", expectedExplicitCamImgPath);
            var explicitCamImgDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(camImgSo, camImgPub).ToList();
            Assert.That(explicitCamImgDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Message.Contains(expectedExplicitCamImgPath)));

            // 4. PinholeCamera, PointCloud, and LaserScan assign default entity paths in OnEnable when left empty.
            var pinholePub = new GameObject("PinholeHost").AddComponent<RerunPinholeCameraPublisher>();
            var pinholeSo = new SerializedObject(pinholePub);
            pinholeSo.FindProperty("_entityPath").stringValue = string.Empty;
            pinholeSo.FindProperty("_camera").objectReferenceValue = explicitCam;
            pinholeSo.ApplyModifiedPropertiesWithoutUndo();
            var pinholePreEnableDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(pinholeSo, pinholePub).ToList();
            Assert.That(pinholePreEnableDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message.Contains("Entity Path: world/camera") && d.Message.Contains("OnEnable")));
            InvokeOnEnable(pinholePub);
            Assert.AreEqual("world/camera", pinholePub.ResolveEntityPath());
        }

        [Test]
        public void OnEnableDefaultEntityPathPreviewMatchesRuntimeAcrossAllThreeDefaultingPublishers()
        {
            new GameObject("Rerun").AddComponent<RerunManager>();

            var pinhole = new GameObject("PinholeNode").AddComponent<RerunPinholeCameraPublisher>();
            var cloud = new GameObject("PointCloudNode").AddComponent<RerunPointCloudPublisher>();
            var scan = new GameObject("LaserScanNode").AddComponent<RerunLaserScanPublisher>();

            AssertOnEnableDefaultPreviewParity(pinhole, "world/camera", "sensors/custom_camera");
            AssertOnEnableDefaultPreviewParity(cloud, "world/point_cloud", "sensors/custom_cloud");
            AssertOnEnableDefaultPreviewParity(scan, "world/laser_scan", "sensors/custom_scan");
        }

        private static void AssertOnEnableDefaultPreviewParity(
            RerunPublisherBase publisher,
            string expectedDefaultPath,
            string customExplicitPath)
        {
            var so = new SerializedObject(publisher);
            so.FindProperty("_entityPath").stringValue = string.Empty;
            so.ApplyModifiedPropertiesWithoutUndo();

            var beforeEnableDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(so, publisher).ToList();
            Assert.That(beforeEnableDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info
                    && d.Message.Contains($"Entity Path: {expectedDefaultPath}")
                    && d.Message.Contains("OnEnable")),
                $"Expected EditMode preflight preview for {publisher.GetType().Name} to report '{expectedDefaultPath}'.");

            InvokeOnEnable(publisher);
            Assert.AreEqual(expectedDefaultPath, publisher.ResolveEntityPath(),
                $"Runtime path after OnEnable must match EditMode preview for {publisher.GetType().Name}.");

            so.Update();
            so.FindProperty("_entityPath").stringValue = customExplicitPath;
            so.ApplyModifiedPropertiesWithoutUndo();

            var explicitDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(so, publisher).ToList();
            Assert.That(explicitDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info
                    && d.Message == $"Entity Path: {customExplicitPath}"));
            InvokeOnEnable(publisher);
            Assert.AreEqual(customExplicitPath, publisher.ResolveEntityPath());
        }

        private static void InvokeOnEnable(RerunPublisherBase publisher)
        {
            var onEnable = typeof(RerunPublisherBase).GetMethod(
                "OnEnable",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(onEnable, "Expected protected virtual OnEnable on RerunPublisherBase.");
            onEnable.Invoke(publisher, null);
        }

        [Test]
        public void DirtySceneGuardAbortsWithoutMutatingSceneOnTearDown()
        {
            // Interactive Editor with dirty/unsaved scene: setup aborts and teardown performs zero scene mutations.
            var captureCalls = 0;
            var restoreCalls = 0;
            var newSceneCalls = 0;
            var captured = false;
            SceneSetup[] saved = null;

            var allowed = TryBeginSceneIsolation(
                isBatchMode: false,
                hasDirtyOrUnsavedScene: true,
                captureSetup: () =>
                {
                    captureCalls++;
                    return new[] { new SceneSetup { path = "Assets/Scenes/SampleScene.unity" } };
                },
                out saved);
            captured = allowed;

            Assert.IsFalse(allowed);
            Assert.IsNull(saved);
            Assert.AreEqual(0, captureCalls);

            // Simulate NUnit always running OneTimeTearDown at the same fixture level after Assert.Inconclusive.
            EndSceneIsolation(
                ref captured,
                ref saved,
                _ => restoreCalls++,
                () => newSceneCalls++);

            Assert.AreEqual(0, restoreCalls);
            Assert.AreEqual(0, newSceneCalls);

            // Interactive Editor with clean saved scene: setup captures and teardown restores once.
            allowed = TryBeginSceneIsolation(
                isBatchMode: false,
                hasDirtyOrUnsavedScene: false,
                captureSetup: () =>
                {
                    captureCalls++;
                    return new[] { new SceneSetup { path = "Assets/Scenes/SampleScene.unity" } };
                },
                out saved);
            captured = allowed;

            Assert.IsTrue(allowed);
            Assert.AreEqual(1, captureCalls);

            EndSceneIsolation(
                ref captured,
                ref saved,
                _ => restoreCalls++,
                () => newSceneCalls++);
            EndSceneIsolation(
                ref captured,
                ref saved,
                _ => restoreCalls++,
                () => newSceneCalls++);

            Assert.AreEqual(1, restoreCalls);
            Assert.AreEqual(0, newSceneCalls);

            // Batch mode with dirty scene and no saved path: setup proceeds and teardown creates empty scene once.
            allowed = TryBeginSceneIsolation(
                isBatchMode: true,
                hasDirtyOrUnsavedScene: true,
                captureSetup: () =>
                {
                    captureCalls++;
                    return new SceneSetup[0];
                },
                out saved);
            captured = allowed;

            Assert.IsTrue(allowed);
            EndSceneIsolation(
                ref captured,
                ref saved,
                _ => restoreCalls++,
                () => newSceneCalls++);

            Assert.AreEqual(1, restoreCalls);
            Assert.AreEqual(1, newSceneCalls);
        }

        [Test]
        public void CameraPublishersDistinguishExplicitMainAndMissingCameraStates()
        {
            new GameObject("Rerun").AddComponent<RerunManager>();

            var camImgPub = new GameObject("CamImg").AddComponent<RerunCameraImagePublisher>();
            var pinholePub = new GameObject("Pinhole").AddComponent<RerunPinholeCameraPublisher>();
            var camImgSo = new SerializedObject(camImgPub);
            var pinholeSo = new SerializedObject(pinholePub);

            // State 1: Neither explicit camera nor Camera.main -> Warning for both publishers.
            var imgNoCam = RerunInspectorDiagnostics.CollectPublisherDiagnostics(camImgSo, camImgPub).ToList();
            var pinNoCam = RerunInspectorDiagnostics.CollectPublisherDiagnostics(pinholeSo, pinholePub).ToList();
            Assert.That(imgNoCam, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("No Camera is assigned")));
            Assert.That(pinNoCam, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("No Camera is assigned")));

            // State 2: Camera.main exists -> Info naming Camera.main, no missing-camera warning.
            var mainCamGo = new GameObject("PrimaryCam") { tag = "MainCamera" };
            mainCamGo.AddComponent<Camera>();
            var imgMainCam = RerunInspectorDiagnostics.CollectPublisherDiagnostics(camImgSo, camImgPub).ToList();
            var pinMainCam = RerunInspectorDiagnostics.CollectPublisherDiagnostics(pinholeSo, pinholePub).ToList();
            Assert.That(imgMainCam, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message.Contains("PrimaryCam")));
            Assert.That(imgMainCam, Has.None.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("No Camera")));
            Assert.That(pinMainCam, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message.Contains("PrimaryCam")));
            Assert.That(pinMainCam, Has.None.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("No Camera")));

            // State 3: Explicit camera assigned -> Info naming assigned camera.
            var customCam = new GameObject("SensorCam").AddComponent<Camera>();
            camImgSo.FindProperty("_camera").objectReferenceValue = customCam;
            camImgSo.ApplyModifiedPropertiesWithoutUndo();
            pinholeSo.FindProperty("_camera").objectReferenceValue = customCam;
            pinholeSo.ApplyModifiedPropertiesWithoutUndo();

            var imgExplicit = RerunInspectorDiagnostics.CollectPublisherDiagnostics(camImgSo, camImgPub).ToList();
            var pinExplicit = RerunInspectorDiagnostics.CollectPublisherDiagnostics(pinholeSo, pinholePub).ToList();
            Assert.That(imgExplicit, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message.Contains("assigned SensorCam")));
            Assert.That(pinExplicit, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message.Contains("assigned SensorCam")));
        }

        [Test]
        public void PublisherDiagnosticsValidateEntityPathAndHeavyEveryFrameCadence()
        {
            new GameObject("Rerun").AddComponent<RerunManager>();
            var cameraPublisher = new GameObject("Camera Publisher").AddComponent<RerunCameraImagePublisher>();
            var serialized = new SerializedObject(cameraPublisher);
            serialized.FindProperty("_entityPath").stringValue = "world//camera";
            serialized.FindProperty("_publishRateHz").floatValue = 0f;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var diagnostics = RerunInspectorDiagnostics.CollectPublisherDiagnostics(serialized, cameraPublisher).ToList();
            Assert.That(diagnostics, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("Entity Path is invalid")));
            Assert.That(diagnostics, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("every frame")));

            // Positive cadence + valid explicit path
            serialized.FindProperty("_entityPath").stringValue = "world/camera";
            serialized.FindProperty("_publishRateHz").floatValue = 10f;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var validDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(serialized, cameraPublisher).ToList();
            Assert.That(validDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message == "Entity Path: world/camera"));
            Assert.That(validDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message.Contains("10 Hz")));
        }

        [Test]
        public void ExplicitEntityPathPreviewMatchesRuntimeForEmptyWhitespaceNormalAndSpecialInputs()
        {
            new GameObject("Rerun").AddComponent<RerunManager>();
            var publisher = new GameObject("SensorHost").AddComponent<RerunTextLogPublisher>();
            var so = new SerializedObject(publisher);

            // 1. Empty string -> target GameObject path
            so.FindProperty("_entityPath").stringValue = string.Empty;
            so.ApplyModifiedPropertiesWithoutUndo();
            var emptyRuntime = publisher.ResolveEntityPath();
            var emptyDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(so, publisher).ToList();
            Assert.AreEqual("world/SensorHost", emptyRuntime);
            Assert.That(emptyDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message.Contains(emptyRuntime)));

            // 2. Whitespace-only -> runtime emits literal whitespace, Inspector shows literal path + warns
            so.FindProperty("_entityPath").stringValue = "   ";
            so.ApplyModifiedPropertiesWithoutUndo();
            var wsRuntime = publisher.ResolveEntityPath();
            var wsDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(so, publisher).ToList();
            Assert.AreEqual("   ", wsRuntime);
            Assert.That(wsDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message == $"Entity Path: {wsRuntime}"));
            Assert.That(wsDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("whitespace-only")));

            // 3. Normal explicit path -> exact match, no unnormalized/invalid note
            so.FindProperty("_entityPath").stringValue = "world/robot";
            so.ApplyModifiedPropertiesWithoutUndo();
            var normalRuntime = publisher.ResolveEntityPath();
            var normalDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(so, publisher).ToList();
            Assert.AreEqual("world/robot", normalRuntime);
            Assert.That(normalDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message == "Entity Path: world/robot"));
            Assert.That(normalDiags, Has.None.Matches<RerunInspectorDiagnostic>(
                d => d.Message.Contains("unnormalized") || d.Message.Contains("invalid")));

            // 4. Special characters -> runtime emits literal string, Inspector shows exact runtime string + normalization note
            so.FindProperty("_entityPath").stringValue = "world/my cam";
            so.ApplyModifiedPropertiesWithoutUndo();
            var specialRuntime = publisher.ResolveEntityPath();
            var specialDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(so, publisher).ToList();
            Assert.AreEqual("world/my cam", specialRuntime);
            Assert.That(specialDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message == "Entity Path: world/my cam"));
            Assert.That(specialDiags, Has.Some.Matches<RerunInspectorDiagnostic>(
                d => d.Severity == RerunInspectorDiagnosticSeverity.Info && d.Message.Contains("unnormalized")));
        }

        // ---- Publisher-Specific Preflight Coverage (All 8 Publishers) ----

        [Test]
        public void AllEightPublishersEmitTargetedPreflightDiagnostics()
        {
            new GameObject("Rerun").AddComponent<RerunManager>();

            // 1. TextLog
            var textPub = new GameObject("Text").AddComponent<RerunTextLogPublisher>();
            var textSo = new SerializedObject(textPub);
            textSo.FindProperty("_message").stringValue = " ";
            textSo.FindProperty("_level").stringValue = "BOGUS";
            textSo.ApplyModifiedPropertiesWithoutUndo();
            var textDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(textSo, textPub).ToList();
            Assert.That(textDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Message is blank")));
            Assert.That(textDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("INFO, WARN, ERROR")));

            // 2. Scalar (transform source fallback)
            var scalarPub = new GameObject("Scalar").AddComponent<RerunScalarPublisher>();
            var scalarSo = new SerializedObject(scalarPub);
            scalarSo.FindProperty("_source").intValue = (int)RerunScalarSource.TransformPositionX;
            scalarSo.ApplyModifiedPropertiesWithoutUndo();
            var scalarDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(scalarSo, scalarPub).ToList();
            Assert.That(scalarDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Scalar Target")));

            // 3. Transform
            var transformPub = new GameObject("Xform").AddComponent<RerunTransformPublisher>();
            var transformDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(new SerializedObject(transformPub), transformPub).ToList();
            Assert.That(transformDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Transform Target")));

            // 4. CameraImage
            var camPub = new GameObject("Cam").AddComponent<RerunCameraImagePublisher>();
            var camSo = new SerializedObject(camPub);
            camSo.FindProperty("_width").intValue = 0;
            camSo.FindProperty("_height").intValue = -1;
            camSo.FindProperty("_jpegQuality").intValue = 120;
            camSo.FindProperty("_maxEncodedBytes").intValue = 512;
            camSo.ApplyModifiedPropertiesWithoutUndo();
            var camDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(camSo, camPub).ToList();
            Assert.That(camDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Image Width")));
            Assert.That(camDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Image Height")));
            Assert.That(camDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("JPEG Quality")));
            Assert.That(camDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Max Encoded Bytes")));
            Assert.That(camDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Severity == RerunInspectorDiagnosticSeverity.Warning && d.Message.Contains("No Camera")));

            // 5. PinholeCamera
            var pinholePub = new GameObject("Pinhole").AddComponent<RerunPinholeCameraPublisher>();
            var pinholeSo = new SerializedObject(pinholePub);
            pinholeSo.FindProperty("_width").intValue = 0;
            pinholeSo.FindProperty("_imagePlaneDistance").floatValue = 0f;
            pinholeSo.FindProperty("_lineWidth").floatValue = 0f;
            pinholeSo.ApplyModifiedPropertiesWithoutUndo();
            var pinholeDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(pinholeSo, pinholePub).ToList();
            Assert.That(pinholeDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Pinhole Width")));
            Assert.That(pinholeDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Image Plane Distance")));
            Assert.That(pinholeDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Line Width")));

            // 6. Points3D
            var pointsPub = new GameObject("Points").AddComponent<RerunPoints3DPublisher>();
            var pointsSo = new SerializedObject(pointsPub);
            pointsSo.FindProperty("_pointCount").intValue = 0;
            pointsSo.FindProperty("_cloudRadius").floatValue = 0f;
            pointsSo.FindProperty("_pointRadius").floatValue = 0f;
            pointsSo.ApplyModifiedPropertiesWithoutUndo();
            var pointsDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(pointsSo, pointsPub).ToList();
            Assert.That(pointsDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Point Count")));
            Assert.That(pointsDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Cloud Radius")));
            Assert.That(pointsDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Point Radius")));

            // 7. PointCloud
            var cloudPub = new GameObject("Cloud").AddComponent<RerunPointCloudPublisher>();
            var cloudSo = new SerializedObject(cloudPub);
            cloudSo.FindProperty("_useChildrenWhenSourcesEmpty").boolValue = false;
            cloudSo.FindProperty("_defaultRadius").floatValue = 0f;
            cloudSo.ApplyModifiedPropertiesWithoutUndo();
            var cloudDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(cloudSo, cloudPub).ToList();
            Assert.That(cloudDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Point Cloud Sources")));
            Assert.That(cloudDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Default Radius")));

            // 8. LaserScan
            var scanPub = new GameObject("Scan").AddComponent<RerunLaserScanPublisher>();
            var scanSo = new SerializedObject(scanPub);
            scanSo.FindProperty("_beamCount").intValue = 1;
            scanSo.FindProperty("_angleMinDegrees").floatValue = 90f;
            scanSo.FindProperty("_angleMaxDegrees").floatValue = -90f;
            scanSo.FindProperty("_rangeMin").floatValue = 5f;
            scanSo.FindProperty("_rangeMax").floatValue = 1f;
            scanSo.FindProperty("_publishPoints").boolValue = false;
            scanSo.FindProperty("_publishLineStrip").boolValue = false;
            scanSo.FindProperty("_pointRadius").floatValue = 0f;
            scanSo.ApplyModifiedPropertiesWithoutUndo();
            var scanDiags = RerunInspectorDiagnostics.CollectPublisherDiagnostics(scanSo, scanPub).ToList();
            Assert.That(scanDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Beam Count")));
            Assert.That(scanDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Angle Max")));
            Assert.That(scanDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Range Max")));
            Assert.That(scanDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("emit no geometry")));
            Assert.That(scanDiags, Has.Some.Matches<RerunInspectorDiagnostic>(d => d.Message.Contains("Point Radius")));
        }

        // ---- Custom Editor Wiring, F3 SerializedProperties, Bridge Ownership, and Recording Smoke ----

        [Test]
        public void CustomEditorsBindExpectedTypesAndAllF3SerializedPropertiesExist()
        {
            var manager = new GameObject("Rerun").AddComponent<RerunManager>();
            var scalar = new GameObject("Scalar").AddComponent<RerunScalarPublisher>();
            var text = new GameObject("Text").AddComponent<RerunTextLogPublisher>();
            var bridge = new GameObject("Control").AddComponent<RerunInteractiveControlBridge>();

            var mgrEditor = UnityEditor.Editor.CreateEditor(manager);
            var scalarEditor = UnityEditor.Editor.CreateEditor(scalar);
            var textEditor = UnityEditor.Editor.CreateEditor(text);
            var bridgeEditor = UnityEditor.Editor.CreateEditor(bridge);

            try
            {
                Assert.IsInstanceOf<RerunManagerEditor>(mgrEditor);
                Assert.IsInstanceOf<RerunScalarPublisherEditor>(scalarEditor);
                Assert.IsInstanceOf<RerunPublisherBaseEditor>(textEditor);
                Assert.IsInstanceOf<RerunInteractiveControlBridgeEditor>(bridgeEditor);

                var mgrSo = new SerializedObject(manager);
                string[] requiredProps =
                {
                    "_applicationId",
                    "_outputMode",
                    "_outputPath",
                    "_recordingCompression",
                    "_recordOnStart",
                    "_runInBackground",
                    "_writeViewCoordinates",
                    "_liveEndpoint",
                    "_autoLaunchViewer",
                    "_viewerExecutablePath",
                    "_allowAttachToExistingViewer",
                    "_allowInsecureRemoteEndpoint",
                    "_liveExpectedServerCertSha256",
                    "_connectTimeoutMs",
                    "_reconnectDelayMs",
                    "_liveWriteTimeoutMs",
                    "_maxLiveQueueMessages",
                    "_maxLiveQueueBytes",
                    "_maxLiveSingleMessageBytes",
                };
                foreach (var propName in requiredProps)
                    Assert.IsNotNull(mgrSo.FindProperty(propName), $"Missing serialized property on RerunManager: {propName}");

                // Bearer token MUST NOT be serialized in Unity scenes/prefabs.
                Assert.IsNull(mgrSo.FindProperty("_liveAuthToken"), "_liveAuthToken must remain runtime-only and non-serialized.");

                // R2 Edit Mode guard verification inside Unity Editor.
                UnityEngine.TestTools.LogAssert.Expect(
                    LogType.Warning,
                    "[RerunControl] Sidecar control server can only be started in Play Mode.");
                bridge.StartServer();
                Assert.AreEqual(string.Empty, bridge.AuthorizedControlUrl);

                // Byte formatter sanity check.
                Assert.AreEqual("512 B", RerunManagerEditor.FormatByteCount(512));
                Assert.AreEqual("1.5 KiB (1536 B)", RerunManagerEditor.FormatByteCount(1536));
                Assert.AreEqual("2 MiB (2097152 B)", RerunManagerEditor.FormatByteCount(2 * 1024 * 1024));
            }
            finally
            {
                Object.DestroyImmediate(mgrEditor);
                Object.DestroyImmediate(scalarEditor);
                Object.DestroyImmediate(textEditor);
                Object.DestroyImmediate(bridgeEditor);
            }
        }

        [Test]
        public void ManagerEditorResolvesControlBridgeOwnershipWithoutCrossManagerLeakage()
        {
            var mgrA = new GameObject("Manager A").AddComponent<RerunManager>();
            var bridge = new GameObject("Control Bridge").AddComponent<RerunInteractiveControlBridge>();

            // Single manager + unassigned bridge -> Matched.
            var singleRes = RerunManagerEditor.ResolveControlBridge(mgrA);
            Assert.AreEqual(RerunManagerEditor.RerunControlBridgeStatus.Matched, singleRes.Status);
            Assert.AreSame(bridge, singleRes.Bridge);

            // Inactive second manager must NOT match the unassigned bridge owned by the sole active manager.
            var inactiveGo = new GameObject("Inactive Manager");
            var inactiveMgr = inactiveGo.AddComponent<RerunManager>();
            inactiveGo.SetActive(false);
            var inactiveRes = RerunManagerEditor.ResolveControlBridge(inactiveMgr);
            Assert.AreEqual(RerunManagerEditor.RerunControlBridgeStatus.None, inactiveRes.Status);
            Assert.IsNull(inactiveRes.Bridge);
            var activeStillMatched = RerunManagerEditor.ResolveControlBridge(mgrA);
            Assert.AreEqual(RerunManagerEditor.RerunControlBridgeStatus.Matched, activeStillMatched.Status);
            Object.DestroyImmediate(inactiveGo);

            // Second active manager added with bridge still unassigned -> Ambiguous (must not guess).
            var mgrB = new GameObject("Manager B").AddComponent<RerunManager>();
            var ambigA = RerunManagerEditor.ResolveControlBridge(mgrA);
            var ambigB = RerunManagerEditor.ResolveControlBridge(mgrB);
            Assert.AreEqual(RerunManagerEditor.RerunControlBridgeStatus.Ambiguous, ambigA.Status);
            Assert.AreEqual(RerunManagerEditor.RerunControlBridgeStatus.Ambiguous, ambigB.Status);

            // Explicitly assign bridge to Manager B -> B matches, A sees None (not B's bridge).
            var bridgeSo = new SerializedObject(bridge);
            bridgeSo.FindProperty("_manager").objectReferenceValue = mgrB;
            bridgeSo.ApplyModifiedPropertiesWithoutUndo();

            var resB = RerunManagerEditor.ResolveControlBridge(mgrB);
            var resA = RerunManagerEditor.ResolveControlBridge(mgrA);
            Assert.AreEqual(RerunManagerEditor.RerunControlBridgeStatus.Matched, resB.Status);
            Assert.AreSame(bridge, resB.Bridge);
            Assert.AreEqual(RerunManagerEditor.RerunControlBridgeStatus.None, resA.Status);
            Assert.IsNull(resA.Bridge);
        }

        [Test]
        public void RecordingSmokeWritesNonEmptyRrdUnderBuildDirectory()
        {
            var manager = new GameObject("Rerun Smoke").AddComponent<RerunManager>();
            var so = new SerializedObject(manager);
            so.FindProperty("_outputMode").intValue = (int)RerunOutputMode.FileOnly;
            so.FindProperty("_outputPath").stringValue = "../build/RRD/phase17_editmode_smoke_{TIMESTAMP}.rrd";
            so.ApplyModifiedPropertiesWithoutUndo();

            string resolvedPath = null;
            try
            {
                manager.StartRecording();
                Assert.IsTrue(manager.IsRecording, "Expected RerunManager.StartRecording() to enter recording state.");
                resolvedPath = manager.ResolvedOutputPath;
                Assert.IsFalse(string.IsNullOrEmpty(resolvedPath));
                Assert.IsFalse(
                    resolvedPath.Replace('\\', '/').Contains("/Packages/dev.unity2foxglove.rerun/"),
                    $"Expected recording outside package, got: {resolvedPath}");

                manager.LogText("logs/phase17/smoke", "Phase 17 Unity EditMode smoke", "INFO");
                manager.LogScalar("metrics/phase17/smoke", 1.0);
                manager.LogTransform("world/smoke", manager.transform);
                manager.StopRecording();

                Assert.IsFalse(manager.IsRecording);
                Assert.IsTrue(System.IO.File.Exists(resolvedPath), $"Expected .rrd file at {resolvedPath}");
                var bytes = System.IO.File.ReadAllBytes(resolvedPath);
                Assert.Greater(bytes.Length, 64, "Expected non-trivial RRD payload with header, messages, and footer.");
                Assert.AreEqual((byte)'R', bytes[0]);
                Assert.AreEqual((byte)'R', bytes[1]);
                Assert.AreEqual((byte)'F', bytes[2]);
                Assert.AreEqual((byte)'2', bytes[3]);
            }
            finally
            {
                if (manager.IsRecording)
                    manager.StopRecording();
                if (!string.IsNullOrEmpty(resolvedPath) && System.IO.File.Exists(resolvedPath))
                    System.IO.File.Delete(resolvedPath);
            }
        }

        [Test]
        public void HeadlessOutputSessionWritesLz4RrdAndReleasesFileHandle()
        {
            var rrdPath = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"unity2rerun-editmode-session-{System.Guid.NewGuid():N}.rrd");
            var renamedPath = rrdPath + ".renamed";
            try
            {
                using (var session = new RerunOutputSession(
                           new RerunOutputSessionOptions
                           {
                               ApplicationId = "unity-editmode-session",
                               RrdPath = rrdPath,
                               RecordingCompression = RerunRecordingCompression.Lz4,
                               ShutdownTimeoutMilliseconds = 5000,
                           }))
                {
                    Assert.IsTrue(session.IsRunning);
                    Assert.IsTrue(session.WriteScalar(
                        "telemetry/editmode/scalar",
                        12.5,
                        RerunTimelineSnapshot.Create(1_700_000_000_000_000_001L, 1)));
                    session.Stop();
                    Assert.IsFalse(session.IsRunning);
                    Assert.IsFalse(session.Diagnostics.IsFaulted);
                    Assert.IsFalse(session.Diagnostics.StopTimedOut);
                    Assert.AreEqual(1, session.Diagnostics.Written);
                }

                var bytes = System.IO.File.ReadAllBytes(rrdPath);
                Assert.Greater(bytes.Length, 64);
                Assert.AreEqual((byte)'R', bytes[0]);
                Assert.AreEqual((byte)'R', bytes[1]);
                Assert.AreEqual((byte)'F', bytes[2]);
                Assert.AreEqual((byte)'2', bytes[3]);

                System.IO.File.Move(rrdPath, renamedPath);
                Assert.IsTrue(System.IO.File.Exists(renamedPath));
                System.IO.File.Delete(renamedPath);
                Assert.IsFalse(System.IO.File.Exists(renamedPath));
            }
            finally
            {
                if (System.IO.File.Exists(rrdPath))
                    System.IO.File.Delete(rrdPath);
                if (System.IO.File.Exists(renamedPath))
                    System.IO.File.Delete(renamedPath);
            }
        }
    }
}
