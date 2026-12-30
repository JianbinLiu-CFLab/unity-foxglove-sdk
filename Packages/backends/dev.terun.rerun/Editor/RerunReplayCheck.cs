// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Opens a recording before a replay and says what can be replayed.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Unity;

namespace Unity.RerunSDK.Editor
{
    /// <summary>What a recording has for a replay.</summary>
    internal sealed class RerunReplayCheck
    {
        private const double NanosecondsPerSecond = 1e9;

        private readonly List<RerunInspectorDiagnostic> _messages = new List<RerunInspectorDiagnostic>();
        private List<string> _poses = new List<string>();

        private RerunReplayCheck()
        {
        }

        /// <summary>Reads the file in the background. A problem with the file becomes a message.</summary>
        internal static Task<RerunReplayCheck> StartAsync(string file) => Task.Run(() =>
        {
            var check = new RerunReplayCheck();
            try
            {
                using var reader = RrdReplayReader.Open(RerunRecordingPath.OpenRead(file));
                check.Describe(reader);
            }
            catch (Exception error)
            {
                check._messages.Clear();
                check._poses.Clear();
                check.Add(RerunInspectorDiagnosticSeverity.Error, error.Message);
            }
            return check;
        });

        /// <summary>The newest recording in a folder, or null.</summary>
        internal static string LatestIn(string folder)
            => Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "*.rrd").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
                : null;

        /// <summary>Compares the recording with the open scenes.</summary>
        internal IReadOnlyList<RerunInspectorDiagnostic> MessagesFor(RerunManager manager)
        {
            var messages = new List<RerunInspectorDiagnostic>(_messages);
            var found = RerunReplayTargets.Find(_poses, manager.ReplayTargets);
            var missing = _poses.Where(path => !found.ContainsKey(path)).ToList();
            if (missing.Count > 0)
                messages.Add(new RerunInspectorDiagnostic(RerunInspectorDiagnosticSeverity.Warning,
                    $"{missing.Count} of {_poses.Count} poses have no object in the scene: {RerunManager.NamesOf(missing)}. "
                    + "Add these paths to Replay Targets to select objects for them."));
            return messages;
        }

        private void Describe(RrdReplayReader reader)
        {
            _poses = reader.Entities.Where(entity => entity.HasPose).Select(entity => entity.Path).ToList();
            var boxes = reader.Entities.Count(entity => entity.HasBoxes);
            var length = (reader.LastTime - reader.FirstTime) / NanosecondsPerSecond;
            Add(RerunInspectorDiagnosticSeverity.Info,
                FormattableString.Invariant($"{length:0.0} s. Entities with a pose: {_poses.Count}, with boxes: {boxes}."));
            if (reader.IsTruncated)
                Add(RerunInspectorDiagnosticSeverity.Warning, "The end of the recording is missing. The replay stops there.");
            else if (!reader.HasIndex)
                Add(RerunInspectorDiagnosticSeverity.Info, "The recording has no index, so opening a large file takes longer.");
            foreach (var warning in reader.Warnings) Add(RerunInspectorDiagnosticSeverity.Warning, warning);
        }

        private void Add(RerunInspectorDiagnosticSeverity severity, string message)
            => _messages.Add(new RerunInspectorDiagnostic(severity, message));
    }
}
