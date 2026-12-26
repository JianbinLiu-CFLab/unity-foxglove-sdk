// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Records point clouds and checks the points in the finished file.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport.Grpc;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunPointCloudTests
    {
        private static string CloudFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-cloud-tests");

        private RerunManager _cloudRecorder;
        private RerunPointCloudPublisher _cloud;

        [SetUp]
        public void AddACloudWithARecorder()
        {
            _cloudRecorder = new GameObject("Rerun").AddComponent<RerunManager>();
            var settings = new SerializedObject(_cloudRecorder);
            settings.FindProperty("_recordingDirectory").stringValue = CloudFolder;
            settings.FindProperty("_recordingCompression").intValue = (int)RerunRecordingCompression.None;
            settings.ApplyModifiedPropertiesWithoutUndo();
            _cloud = new GameObject("Cloud").AddComponent<RerunPointCloudPublisher>();
            _cloud.Manager = _cloudRecorder;
            _cloud.EntityPath = "world/cloud";
        }

        [TearDown]
        public void RemoveTheCloud()
        {
            _cloudRecorder.StopRecording();
            UnityEngine.Object.DestroyImmediate(_cloudRecorder.gameObject);
            UnityEngine.Object.DestroyImmediate(_cloud.gameObject);
            if (Directory.Exists(CloudFolder)) Directory.Delete(CloudFolder, recursive: true);
        }

        private string FinishCloudFile()
        {
            _cloudRecorder.StopRecording();
            Assert.AreEqual(string.Empty, _cloudRecorder.LastError);
            return BitConverter.ToString(File.ReadAllBytes(_cloudRecorder.ResolvedOutputPath));
        }

        /// The positions as they stand in the file: right-handed, one after another.
        private static string PositionsInFile(params Vector3[] unityPositions) => BitConverter.ToString(
            unityPositions.SelectMany(p => new[] { p.x, p.y, -p.z }).SelectMany(BitConverter.GetBytes).ToArray());

        private static string ColorsInFile(params uint[] rgba)
            => BitConverter.ToString(rgba.SelectMany(BitConverter.GetBytes).ToArray());

        private void AddChildrenAt(params Vector3[] positions)
        {
            foreach (var position in positions)
            {
                var child = new GameObject("Point").transform;
                child.SetParent(_cloud.transform);
                child.position = position;
            }
        }

        [Test]
        public void DefaultsKeepEveryPoint()
        {
            var positions = new[] { new Vector3(1.5f, 2.5f, 3.5f), new Vector3(1.5f, 2.5f, 3.5f), new Vector3(4, 5, 6) };
            AddChildrenAt(positions);
            _cloudRecorder.StartRecording();
            _cloud.PublishOnce();

            StringAssert.Contains(PositionsInFile(positions), FinishCloudFile());
        }

        [Test]
        public void CallerCanReuseItsArrays()
        {
            var positions = new[] { new Vector3(1.25f, 2.5f, 3.75f), new Vector3(-4.5f, 5.5f, -6.5f) };
            var expected = PositionsInFile(positions);
            var colors = new[] { new Color32(1, 2, 3, 4), new Color32(5, 6, 7, 8) };
            _cloudRecorder.StartRecording();

            Assert.IsTrue(_cloud.PublishPoints(positions, colors));
            positions[0] = positions[1] = new Vector3(99.5f, 99.5f, 99.5f);
            colors[0] = colors[1] = new Color32(9, 9, 9, 9);
            var file = FinishCloudFile();

            StringAssert.Contains(expected, file);
            StringAssert.Contains(ColorsInFile(0x01020304, 0x05060708), file);
        }

        [Test]
        public void MissingColorsUseTheDefaultColor()
        {
            var settings = new SerializedObject(_cloud);
            settings.FindProperty("_defaultColor").colorValue = new Color32(10, 20, 30, 40);
            settings.ApplyModifiedPropertiesWithoutUndo();
            _cloudRecorder.StartRecording();

            _cloud.PublishPoints(new Vector3[3], new[] { new Color32(1, 2, 3, 4) });

            StringAssert.Contains(ColorsInFile(0x01020304, 0x0A141E28, 0x0A141E28), FinishCloudFile());
        }

        [Test]
        public void LimitsApplyToEverySource()
        {
            var first = new Vector3(1.5f, 0, 0);
            var last = new Vector3(5.5f, 0, 0);
            var positions = new[] { first, new Vector3(1.6f, 0, 0), new Vector3(2.5f, 0, 0), new Vector3(3.5f, 0, 0), last };
            AddChildrenAt(positions);
            _cloud.VoxelSizeMeters = 1f;
            _cloud.MaxPoints = 2;
            _cloudRecorder.StartRecording();
            _cloud.PublishOnce();
            _cloud.PublishPoints(positions);
            var file = FinishCloudFile();

            var expected = PositionsInFile(first, last);
            Assert.AreEqual(2, (file.Length - file.Replace(expected, string.Empty).Length) / expected.Length);
            Assert.AreEqual(2, _cloudRecorder.GetRecordingDiagnostics().Written);
        }

        [Test]
        public void ACloudThatBecomesEmptyIsClearedOnce()
        {
            _cloudRecorder.StartRecording();
            _cloud.PublishOnce();
            _cloud.SetFrame(new RerunPointCloudFrame(new[] { Vector3.one }));
            _cloud.PublishOnce();
            _cloud.ClearFrame();
            _cloud.PublishOnce();
            _cloud.PublishOnce();
            FinishCloudFile();

            Assert.AreEqual(2, _cloudRecorder.GetRecordingDiagnostics().Written);
        }

        [Test]
        public void AnEmptyFrameIsNotReplacedByObjects([Values] bool isNull)
        {
            AddChildrenAt(new[] { Vector3.one, Vector3.zero });
            _cloudRecorder.StartRecording();
            _cloud.SetFrame(new RerunPointCloudFrame(new[] { Vector3.one }));
            _cloud.PublishOnce();
            _cloud.SetFrame(isNull ? default : new RerunPointCloudFrame(new Vector3[0]));
            _cloud.PublishOnce();
            _cloud.PublishOnce();
            FinishCloudFile();

            Assert.AreEqual(new[] { 1, 0 }, RerunRecordedRow.RowsIn(_cloudRecorder.ResolvedOutputPath)
                .Where(row => row.HasColumn("Points3D:positions")).Select(row => row.CountOf("Points3D:positions")));
        }

        [Test]
        public void AnEmptyCloudThatDoesNotFitIsSentAgain()
        {
            _cloudRecorder.StartRecording();
            var output = typeof(RerunManager).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic);
            var recording = output.GetValue(_cloudRecorder);
            using (var full = new RerunOutputSession(new RerunOutputSessionOptions
                { RrdPath = Path.Combine(CloudFolder, "full.rrd"), MaximumQueueBytes = 1 }))
            {
                output.SetValue(_cloudRecorder, full);
                _cloud.SetFrame(new RerunPointCloudFrame(new[] { Vector3.one }));
                _cloud.PublishOnce();
                _cloud.ClearFrame();
                _cloud.PublishOnce();
                Assert.IsTrue(SpinWait.SpinUntil(() => full.Diagnostics.Dropped == 2, 5000));
                output.SetValue(_cloudRecorder, recording);
            }

            Assert.IsTrue(SpinWait.SpinUntil(() =>
            {
                _cloud.PublishOnce();
                return _cloudRecorder.GetRecordingDiagnostics().Written > 0;
            }, 2000));
            FinishCloudFile();
            Assert.AreEqual(1, _cloudRecorder.GetRecordingDiagnostics().Written);
        }

        /// The types of the stream are in a library that this assembly does not reference.
        internal static RerunGrpcClient ViewerThatNeverAnswers(int room = 1)
        {
            var viewer = new RerunGrpcClient(RerunGrpcEndpoint.Default, maxQueueMessages: room);
            var factory = typeof(RerunGrpcClient).GetProperty("CustomStreamFactory", BindingFlags.Instance | BindingFlags.NonPublic);
            var types = factory.PropertyType.GetGenericArguments();
            var connect = typeof(RerunPointCloudTests).GetMethod(nameof(NeverConnects), BindingFlags.Static | BindingFlags.NonPublic)
                .MakeGenericMethod(types[0], types[2].GetGenericArguments()[0]);
            factory.SetValue(viewer, Delegate.CreateDelegate(factory.PropertyType, connect));
            return viewer;
        }

        private static Task<TStream> NeverConnects<THeaders, TStream>(THeaders headers, CancellationToken stop)
            => new TaskCompletionSource<TStream>().Task;

        [Test]
        public void AnEmptyCloudIsSentAgainOnlyToTheOutputThatMissedIt()
        {
            _cloudRecorder.StartRecording();
            var output = typeof(RerunManager).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic);
            var recording = output.GetValue(_cloudRecorder);
            var viewer = ViewerThatNeverAnswers();
            using (var both = new RerunOutputSession(new RerunOutputSessionOptions
                { RrdPath = Path.Combine(CloudFolder, "both.rrd"), OutputMode = RerunOutputMode.FileAndLive }, null, viewer))
            {
                output.SetValue(_cloudRecorder, both);
                try
                {
                    _cloud.SetFrame(new RerunPointCloudFrame(new[] { Vector3.one }));
                    _cloud.PublishOnce();
                    _cloud.ClearFrame();
                    Assert.IsTrue(SpinWait.SpinUntil(() =>
                    {
                        _cloud.PublishOnce();
                        return viewer.DroppedCount >= 3;
                    }, 5000));
                    Assert.IsTrue(SpinWait.SpinUntil(() => both.Diagnostics.Written == 2, 5000));
                    Assert.AreEqual(2, both.Diagnostics.Queued);
                }
                finally
                {
                    output.SetValue(_cloudRecorder, recording);
                }
            }
        }

        [Test]
        public void AnEmptyFrameClearsPointsOfAScript()
        {
            _cloudRecorder.StartRecording();
            _cloud.PublishPoints(new[] { Vector3.one });
            _cloud.SetFrame(default);
            _cloud.PublishOnce();
            _cloud.PublishOnce();
            FinishCloudFile();

            Assert.AreEqual(2, _cloudRecorder.GetRecordingDiagnostics().Written);
        }

        [Test]
        public void InterleavedEmptyClearsDoNotLoseAFailedFileRetry()
        {
            _cloudRecorder.StartRecording();
            var output = typeof(RerunManager).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic);
            var recording = output.GetValue(_cloudRecorder);
            var viewer = ViewerThatNeverAnswers();
            using (var congested = new RerunOutputSession(new RerunOutputSessionOptions
                {
                    RrdPath = Path.Combine(CloudFolder, "congested.rrd"),
                    OutputMode = RerunOutputMode.FileAndLive,
                    MaximumQueueBytes = 1
                }, null, viewer))
            {
                output.SetValue(_cloudRecorder, congested);
                try
                {
                    _cloud.SetFrame(new RerunPointCloudFrame(new[] { Vector3.one }));
                    _cloud.PublishOnce();
                    _cloud.ClearFrame();
                    Assert.IsTrue(SpinWait.SpinUntil(() =>
                    {
                        _cloud.PublishPoints(Array.Empty<Vector3>());
                        _cloud.PublishOnce();
                        return congested.Diagnostics.Dropped >= 4 && viewer.DroppedCount >= 4;
                    }, 5000));
                    var rows = (RerunBackgroundRows)typeof(RerunPointCloudPublisher)
                        .GetField("_rows", BindingFlags.Instance | BindingFlags.NonPublic)
                        .GetValue(_cloud);
                    Assert.IsTrue(rows.WaitForAll(5000));
                }
                finally
                {
                    output.SetValue(_cloudRecorder, recording);
                }
            }

            Assert.IsTrue(SpinWait.SpinUntil(() =>
            {
                _cloud.PublishOnce();
                return _cloudRecorder.GetRecordingDiagnostics().Written > 0;
            }, 2000));
            FinishCloudFile();
            Assert.AreEqual(1, _cloudRecorder.GetRecordingDiagnostics().Written);
        }

        [Test]
        public void NegativeRadiiBecomeZero()
        {
            var positions = new[] { Vector3.one, Vector3.zero, Vector3.one };
            _cloud.SetFrame(new RerunPointCloudFrame(positions, radii: new[] { -1f, 0.37f, float.NaN }));
            _cloudRecorder.StartRecording();
            _cloud.PublishOnce();
            var expected = new[] { 0f, 0.37f, 0f }.SelectMany(BitConverter.GetBytes).ToArray();
            StringAssert.Contains(BitConverter.ToString(expected), FinishCloudFile());
        }

        [Test]
        public void TicksWithoutPointsKeepACloudPublishedByScript()
        {
            _cloudRecorder.StartRecording();
            _cloud.PublishPoints(new[] { Vector3.one });
            _cloud.PublishOnce();
            FinishCloudFile();

            Assert.AreEqual(1, _cloudRecorder.GetRecordingDiagnostics().Written);
        }

        [Test]
        public void AnEmptyCloudFromAScriptIsWritten()
        {
            _cloudRecorder.StartRecording();
            Assert.IsTrue(_cloud.PublishPoints(Array.Empty<Vector3>()));
            FinishCloudFile();

            Assert.AreEqual(1, _cloudRecorder.GetRecordingDiagnostics().Written);
        }

        [Test]
        public void CloudsThatDoNotFitIntoMemoryDoNotBlockLaterOnes()
        {
            _cloudRecorder.StartRecording();
            var one = new[] { new Vector3(1, 2, 3) };
            for (var i = 0; i < 4; i++)
                Assert.Throws<OverflowException>(() => _cloud.PublishPoints(MemoryMarshal.CreateReadOnlySpan(ref one[0], int.MaxValue)));

            Assert.AreEqual(4, _cloud.SkippedClouds);
            Assert.IsTrue(_cloud.PublishPoints(one));
            StringAssert.Contains(PositionsInFile(one), FinishCloudFile());
        }

        [Test]
        public void PointsAreRefusedWithoutARecording()
            => Assert.IsFalse(_cloud.PublishPoints(new[] { Vector3.one }));
    }
}
