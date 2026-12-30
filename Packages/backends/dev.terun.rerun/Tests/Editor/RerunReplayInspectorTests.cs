// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Checks what the Inspector says about a replay before and during it.

using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public class RerunReplayInspectorTests
    {
        private static string CheckFolder => Path.Combine(Path.GetTempPath(), "unity2rerun-replay-check-tests");

        private RerunManager _checked;
        private SerializedObject _checkedSettings;

        [SetUp]
        public void AddCheckedManager()
        {
            _checked = new GameObject("Rerun").AddComponent<RerunManager>();
            _checkedSettings = new SerializedObject(_checked);
            _checkedSettings.FindProperty("_recordingDirectory").stringValue = CheckFolder;
            _checkedSettings.ApplyModifiedPropertiesWithoutUndo();
        }

        [TearDown]
        public void RemoveCheckedManager()
        {
            _checked.StopReplay();
            _checked.StopRecording();
            Object.DestroyImmediate(_checked.gameObject);
            if (Directory.Exists(CheckFolder)) Directory.Delete(CheckFolder, recursive: true);
        }

        private string RecordTwoPoses()
        {
            _checked.StartRecording();
            for (var second = 0; second < 3; second++)
            {
                _checked.SetTimeTimestampNs("source_time", 5_000_000_000 + second * 1_000_000_000L);
                _checked.LogTransform("world/Rerun", Vector3.one, Quaternion.identity);
                _checked.LogTransform("world/nobody", Vector3.one, Quaternion.identity);
            }
            _checked.StopRecording();
            return _checked.ResolvedOutputPath;
        }

        private string[] MessagesAbout(string file)
            => RerunReplayCheck.StartAsync(file).GetAwaiter().GetResult().MessagesFor(_checked)
                .Select(message => $"{message.Severity}: {message.Message}").ToArray();

        [Test]
        public void CheckComparesTheFileWithTheScene()
        {
            var file = RecordTwoPoses();
            var messages = MessagesAbout(file);
            Assert.AreEqual("Info: 2.0 s. Entities with a pose: 2, with boxes: 0.", messages[0]);
            StringAssert.StartsWith("Warning: 1 of 2 poses have no object in the scene: /world/nobody. ", messages[1]);
            Assert.AreEqual(2, messages.Length);

            _checked.SetReplayTarget("world/nobody", _checked.transform);
            Assert.AreEqual(1, MessagesAbout(file).Length);
        }

        [Test]
        public void CheckReportsDamagedAndMissingFiles()
        {
            var file = RecordTwoPoses();
            var bytes = File.ReadAllBytes(file);
            File.WriteAllBytes(file, bytes.Take(bytes.Length * 3 / 4).ToArray());
            Assert.Contains("Warning: The end of the recording is missing. The replay stops there.", MessagesAbout(file));
            StringAssert.StartsWith("Error: ", MessagesAbout(Path.Combine(CheckFolder, "missing.rrd")).Single());
        }

        [Test]
        public void LatestRecordingIsTheNewestFile()
        {
            Assert.IsNull(RerunReplayCheck.LatestIn(CheckFolder));
            Directory.CreateDirectory(CheckFolder);
            Assert.IsNull(RerunReplayCheck.LatestIn(CheckFolder));
            foreach (var (name, minutes) in new[] { ("b.rrd", 2), ("a.rrd", 3), ("c.txt", 4), ("d.rrd", 1) })
            {
                var file = Path.Combine(CheckFolder, name);
                File.WriteAllText(file, "");
                File.SetLastWriteTimeUtc(file, new System.DateTime(2026, 1, 1, 0, minutes, 0, System.DateTimeKind.Utc));
            }
            Assert.AreEqual("a.rrd", Path.GetFileName(RerunReplayCheck.LatestIn(CheckFolder)));
        }

        [Test]
        public void SettingsOfTheReplayAreChecked()
        {
            string[] Messages(bool enabled, string file)
            {
                _checkedSettings.FindProperty("_enableReplay").boolValue = enabled;
                _checkedSettings.FindProperty("_replayFilePath").stringValue = file;
                return RerunInspectorDiagnostics.CollectManagerDiagnostics(_checkedSettings, _checked)
                    .Select(message => message.Message).ToArray();
            }

            CollectionAssert.AreEqual(new[] { RerunInspectorDiagnostics.NoIssues }, Messages(false, ""));
            StringAssert.Contains("Replay File Path is empty", Messages(true, "")[0]);
            StringAssert.Contains("does not exist", Messages(true, "missing.rrd")[0]);
            StringAssert.Contains("nothing is recorded", Messages(true, RecordTwoPoses()).Single());
        }

        [Test]
        public void StatusShowsTheReplay()
        {
            var file = RecordTwoPoses();
            Assert.AreEqual(RerunReplayState.Off, RerunManagerStatus.From(_checked, _checkedSettings).Replay);
            _checked.ReplayFilePath = file;
            _checked.StartReplay();
            Assert.AreEqual(RerunReplayState.Opening, RerunManagerStatus.From(_checked, _checkedSettings).Replay);
        }
    }
}
