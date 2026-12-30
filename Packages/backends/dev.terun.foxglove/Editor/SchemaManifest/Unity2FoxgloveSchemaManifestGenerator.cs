// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/SchemaManifest
// Purpose: Editor entry point for SDK schema manifest aggregate generation.

using System;
using System.IO;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>
    /// Generates deterministic SDK schema manifest aggregate artifacts under
    /// the configured schema evidence root.
    /// </summary>
    internal static class Unity2FoxgloveSchemaManifestGenerator
    {
        /// <summary>
        /// Refreshes Terun manifest/schema-info artifacts first, then writes
        /// the SDK aggregate manifest. This method is safe for Editor batch
        /// use and does not write physical <c>_Terun.g.cs</c> fallback files.
        /// </summary>
        public static Unity2FoxgloveSchemaManifest GenerateArtifacts()
        {
            var terunManifest = TerunCodeGenerator.GenerateManifestAndSchemaInfoFilesOnly();
            return GenerateArtifacts(terunManifest);
        }

        /// <summary>
        /// Writes the SDK aggregate manifest from an already refreshed Terun
        /// manifest object. Play Mode uses this overload to preserve the
        /// order: Terun manifest, Terun schema info, then SDK aggregate.
        /// </summary>
        public static Unity2FoxgloveSchemaManifest GenerateArtifacts(TerunCanonicalManifest terunManifest)
        {
            if (terunManifest == null)
                throw new ArgumentNullException(nameof(terunManifest));

            var aggregate = Unity2FoxgloveSchemaManifestBuilder.Build(terunManifest);
            return Unity2FoxgloveSchemaManifestWriter.WriteManifestFiles(
                GetOutputDirectory(),
                aggregate);
        }

        private static string GetOutputDirectory()
        {
            return Unity2FoxgloveSchemaEvidencePaths.ResolveUnity2FoxgloveOutputDirectory();
        }
    }
}
