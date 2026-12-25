// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140F point-cloud publisher structure checks.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140F")]
    [Trait("Domain", "Harness")]
    public sealed class PointCloudPublisherStructureTests
    {
        private static readonly string[] ExpectedPartials =
        {
            "FoxglovePointCloudPublisher.Draco.cs",
            "FoxglovePointCloudPublisher.PackedPointCloud.cs",
            "FoxglovePointCloudPublisher.MotionCompensation.cs",
            "FoxglovePointCloudPublisher.Raw.cs",
            "FoxglovePointCloudPublisher.Diagnostics.cs"
        };

        [Fact]
        public void PointCloudPublisherIsSplitIntoFocusedPartials()
        {
            var core = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");

            foreach (var file in ExpectedPartials)
            {
                var relativePath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/" + file;
                Assert.True(File.Exists(PathOf(relativePath)), relativePath + " should exist.");
                var source = Text(relativePath);
                var root = CSharpSyntaxTree.ParseText(source).GetRoot();
                Assert.True(root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                    .Any(c => c.Identifier.ValueText == "FoxglovePointCloudPublisher"
                        && c.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))));
                var headerLines = source.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).Take(12).ToArray();
                Assert.True(headerLines.Any(l => string.Equals(l.Trim(), "// Module: Runtime/Schemas/Proto/Publishers", StringComparison.Ordinal)));
                Assert.True(headerLines.Any(l => l.Trim().StartsWith("// Purpose:", StringComparison.Ordinal)));
            }

            Assert.DoesNotContain("private void LogPointCloudDiagnosticMessage", core, StringComparison.Ordinal);
        }

        [Fact]
        public void PointCloudSchemaNameComesFromNeutralOutputProfile()
        {
            var publisher = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");

            Assert.DoesNotContain("switch (_outputMode)", TestSources.Slice(publisher, "protected override string SchemaName", "public override bool SupportsJsonEncoding"), StringComparison.Ordinal);
        }

        private static string Text(string relativePath)
            => File.ReadAllText(PathOf(relativePath));

        private static string PathOf(string relativePath)
            => Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string RepoRoot
        {
            get
            {
                var overrideRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
                if (!string.IsNullOrWhiteSpace(overrideRoot) && LooksLikeRepoRoot(overrideRoot))
                    return overrideRoot;

                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                while (dir != null)
                {
                    if (LooksLikeRepoRoot(dir.FullName))
                        return dir.FullName;

                    dir = dir.Parent;
                }

                throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
            }
        }

        private static bool LooksLikeRepoRoot(string path)
            => File.Exists(Path.Combine(path, "README.md"))
               && Directory.Exists(Path.Combine(path, "Unity2Foxglove"))
               && File.Exists(Path.Combine(path, "Packages", "dev.unity2foxglove.sdk", "package.json"));
    }
}
