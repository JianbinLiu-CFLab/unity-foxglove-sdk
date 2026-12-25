// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Resolves the recording file and converts the output path of older scenes.

using System;
using System.IO;
using Unity.RerunSDK.Core;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    public partial class RerunManager
    {
        private string ResolvePath() => RerunRecordingPath.Build(
            _recordingDirectory,
            _recordingPrefix,
            Path.Combine(Application.dataPath, ".."),
            Application.persistentDataPath,
            DateTime.UtcNow);

        private void MigrateLegacyOutputPath()
        {
            if (!RerunRecordingPath.TryMigrate(_outputPath, out var directory, out var prefix))
                return;
            _recordingDirectory = directory;
            _recordingPrefix = prefix;
            _outputPath = string.Empty;
        }
    }
}
