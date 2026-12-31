// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Domain", "Architecture")]
    public sealed class SchemaEvidenceDocsTests
    {
        [Fact]
        public void SchemaEvidenceAndRuntimeSchemaInfoDocsDocumentRequiredModesAndBoundaries()
        {
            var repoRoot = LocateBoundaryRepoRoot();

            // 115B-E1: Schema evidence docs
            var phase115bDocs = new[]
            {
                "Packages/backends/dev.terun.foxglove/Documentation~/en/08_MCAP_Recording_and_Replay.md",
                "Packages/backends/dev.terun.foxglove/Documentation~/en/13_Schema_Coverage.md",
                "Packages/backends/dev.terun.foxglove/Documentation~/zh/08_MCAP录制回放.md",
                "docs/research-shared-emitter-architecture.md",
            };
            var phase115bTerms = new[] { "Schema Evidence", "Off", "Warn", "Strict", ".schema", "Unity2Foxglove" };
            foreach (var relPath in phase115bDocs)
            {
                var content = LoadUtf8Text(repoRoot, relPath);
                AssertMarkdownDocumentsAllTerms(content, relPath, phase115bTerms, ignoreCase: false);
            }

            // 113-E1: Runtime schema info docs
            var phase113Docs = new[]
            {
                "Packages/backends/dev.terun.foxglove/Documentation~/en/07_Terun_Zero_Code_Publishing.md",
                "Packages/backends/dev.terun.foxglove/Documentation~/zh/07_Terun自动发布.md",
                "docs/research-shared-emitter-architecture.md",
            };
            var phase113Terms = new[] { "runtime schema info", "manifest hash", "Editor Play Mode", "MCAP" };
            foreach (var relPath in phase113Docs)
            {
                var content = LoadUtf8Text(repoRoot, relPath);
                AssertMarkdownDocumentsAllTerms(content, relPath, phase113Terms, ignoreCase: true);
            }
        }

        private static void AssertMarkdownDocumentsAllTerms(
            string content,
            string label,
            IEnumerable<string> requiredTerms,
            bool ignoreCase)
        {
            var options = RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
            foreach (var term in requiredTerms)
            {
                Assert.True(
                    Regex.IsMatch(content, Regex.Escape(term), options),
                    $"Expected '{term}' in {label}.");
            }
        }

        private static string LoadUtf8Text(string repoRoot, string relativePath)
        {
            var fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string LocateBoundaryRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
