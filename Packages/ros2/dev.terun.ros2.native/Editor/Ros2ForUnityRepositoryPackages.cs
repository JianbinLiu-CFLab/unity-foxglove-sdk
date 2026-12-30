// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Editor
// Purpose: Locate repository packages by ID in flat or tiered package folders.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Unity2Foxglove.Ros2ForUnity.Native.Editor")]

namespace Unity2Foxglove.Ros2ForUnity.Editor
{
    /// <summary>
    /// Finds the packages that lie beside the Unity project. A package folder is named after its
    /// package ID, which contains a dot; the tier folders that group packages have no dot.
    /// </summary>
    internal static class Ros2ForUnityRepositoryPackages
    {
        public static string Root(string projectDirectory)
        {
            if (string.IsNullOrWhiteSpace(projectDirectory))
                return string.Empty;

            try
            {
                var project = new DirectoryInfo(projectDirectory);
                return Path.Combine(project.Parent?.FullName ?? string.Empty, "Packages");
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        /// <summary>Returns package folders whose ID starts with a prefix, without searching inside packages.</summary>
        public static IReadOnlyList<string> FindByPrefix(string packagesDirectory, string packageIdPrefix)
        {
            var found = new List<string>();
            Collect(packagesDirectory, packageIdPrefix, found);
            return found;
        }

        /// <summary>Returns the folder of a package, or its flat location when the package is absent.</summary>
        public static string Resolve(string packagesDirectory, string packageId)
            => FindByPrefix(packagesDirectory, packageId)
                   .FirstOrDefault(path => string.Equals(Path.GetFileName(path), packageId, StringComparison.Ordinal))
               ?? Path.Combine(packagesDirectory, packageId);

        private static void Collect(string directory, string packageIdPrefix, ICollection<string> found)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                return;

            foreach (var child in Directory.GetDirectories(directory).OrderBy(path => path, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(child);
                if (name.IndexOf('.') < 0)
                    Collect(child, packageIdPrefix, found);
                else if (name.StartsWith(packageIdPrefix, StringComparison.Ordinal))
                    found.Add(child);
            }
        }
    }
}
