// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks clear rows, static rows and empty geometry written through RerunManager.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunManagerRowsTests
    {
        private static string RowsFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-row-tests");

        private RerunManager _rowWriter;

        [SetUp]
        public void StartAnUncompressedRecording()
        {
            _rowWriter = new GameObject("Rerun").AddComponent<RerunManager>();
            var settings = new SerializedObject(_rowWriter);
            settings.FindProperty("_recordingDirectory").stringValue = RowsFolder;
            settings.FindProperty("_recordingCompression").intValue = (int)RerunRecordingCompression.None;
            settings.ApplyModifiedPropertiesWithoutUndo();
            _rowWriter.StartRecording();
        }

        [TearDown]
        public void RemoveTheRecording()
        {
            _rowWriter.StopRecording();
            UnityEngine.Object.DestroyImmediate(_rowWriter.gameObject);
            if (Directory.Exists(RowsFolder)) Directory.Delete(RowsFolder, recursive: true);
        }

        private List<RerunRecordedRow> FinishRows(string path)
        {
            _rowWriter.StopRecording();
            Assert.AreEqual(string.Empty, _rowWriter.LastError);
            return RerunRecordedRow.RowsIn(_rowWriter.ResolvedOutputPath).Where(row => row.Path == path).ToList();
        }

        [Test]
        public void ClearIsWrittenAtTheCurrentTime()
        {
            _rowWriter.LogScalar("test/a", 1);
            _rowWriter.LogClear("test/a");
            _rowWriter.LogClear("test/a", recursive: true);
            var rows = FinishRows("test/a");

            Assert.AreEqual(3, rows.Count);
            Assert.IsFalse(rows[1].FlagOf("Clear:is_recursive"));
            Assert.IsTrue(rows[2].FlagOf("Clear:is_recursive"));
            Assert.IsTrue(rows.All(row => !row.IsStatic));
            Assert.GreaterOrEqual(rows[1].SourceTime, rows[0].SourceTime);
            Assert.GreaterOrEqual(rows[2].SourceTime, rows[1].SourceTime);
        }

        private void WriteEveryGeometry(bool isStatic)
        {
            var two = new[] { Vector3.zero, Vector3.one };
            _rowWriter.LogTransform("test/a", _rowWriter.transform, isStatic);
            _rowWriter.LogTransform("test/a", Vector3.one, Quaternion.identity, isStatic);
            _rowWriter.LogPinhole("test/a", new RerunPinhole(4, 3, 1, 1, 2, 1.5f), isStatic);
            _rowWriter.LogBox3D("test/a", _rowWriter.transform, Color.red, isStatic);
            _rowWriter.LogBox3D("test/a", Vector3.one, Vector3.one, Quaternion.identity, Color.red, isStatic);
            _rowWriter.LogBoxes3D("test/a", two, two, isStatic: isStatic);
            _rowWriter.LogLineStrip3D("test/a", two, Color.red, isStatic);
            _rowWriter.LogLineStrips3D("test/a", two, Color.red, isStatic);
            _rowWriter.LogPoints3D("test/a", two, Color.red, 0.1f, isStatic);
            _rowWriter.LogPoints3D("test/a", two, isStatic: isStatic);
        }

        [Test]
        public void GeometryCanBeWrittenWithoutATime([Values] bool isStatic)
        {
            WriteEveryGeometry(isStatic);
            var rows = FinishRows("test/a");

            Assert.AreEqual(10, rows.Count);
            Assert.IsTrue(rows.All(row => row.IsStatic == isStatic && row.HasColumn("source_time") == !isStatic));
        }

        [Test]
        public void EmptyListsEmptyTheEntity()
        {
            _rowWriter.LogBoxes3D("test/a", Array.Empty<Vector3>(), Array.Empty<Vector3>());
            _rowWriter.LogPoints3D("test/a", Array.Empty<Vector3>(), Color.red);
            _rowWriter.LogPoints3D("test/a", new List<Vector3>());
            var rows = FinishRows("test/a");

            Assert.AreEqual(3, rows.Count);
            Assert.AreEqual(0, rows[0].CountOf("Boxes3D:half_sizes"));
            Assert.AreEqual(0, rows[1].CountOf("Points3D:positions"));
            Assert.AreEqual(0, rows[2].CountOf("Points3D:positions"));
        }
    }
}
