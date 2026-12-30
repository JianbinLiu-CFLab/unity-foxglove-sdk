// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Builds recording file paths from a folder and a name prefix.

using System;
using System.Globalization;
using System.IO;

namespace Unity.RerunSDK.Core
{
    /// <summary>
    /// Names recordings the same way as Foxglove recordings.
    /// </summary>
    internal static class RerunRecordingPath
    {
        internal const string DefaultDirectoryName = "Recordings";
        internal const string DefaultPrefix = "unity_recording";
        internal const string PersistentToken = "{PERSISTENT}";
        internal const string TimestampToken = "{TIMESTAMP}";

        /// <summary>
        /// Never throws for a wrong folder or prefix: opening the returned path fails and names the problem.
        /// </summary>
        internal static string Build(string directory, string prefix, string projectRoot,
            string persistentDataPath, DateTime utcNow)
        {
            var stamp = utcNow.ToString("yyyyMMdd_HHmmss_fffffff'Z'", CultureInfo.InvariantCulture);
            var name = string.IsNullOrWhiteSpace(prefix) ? stamp : prefix.Trim() + "_" + stamp;
            try
            {
                return Path.Combine(Folder(directory, projectRoot, persistentDataPath, stamp), name + ".rrd");
            }
            catch (Exception error) when (error is ArgumentException || error is NotSupportedException
                || error is PathTooLongException)
            {
                return string.Join("/", projectRoot, directory, name + ".rrd");
            }
        }

        internal static string Folder(string directory, string projectRoot, string persistentDataPath, string stamp)
        {
            var folder = string.IsNullOrWhiteSpace(directory) ? DefaultDirectoryName : directory.Trim();
            folder = folder.Replace(PersistentToken, persistentDataPath).Replace(TimestampToken, stamp);
            return Path.GetFullPath(Path.Combine(projectRoot, folder));
        }

        /// <summary>Finds a recording that the user chose. Never throws: opening the returned path names the problem.</summary>
        internal static string File(string path, string projectRoot, string persistentDataPath)
        {
            var file = (path ?? string.Empty).Trim().Replace(PersistentToken, persistentDataPath);
            try
            {
                return file.Length == 0 ? string.Empty : Path.GetFullPath(Path.Combine(projectRoot, file));
            }
            catch (Exception error) when (error is ArgumentException || error is NotSupportedException
                || error is PathTooLongException)
            {
                return file;
            }
        }

        /// <summary>Opens a recording for reading. Other programs can still write to it or delete it.</summary>
        internal static FileStream OpenRead(string file)
            => new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }
}
