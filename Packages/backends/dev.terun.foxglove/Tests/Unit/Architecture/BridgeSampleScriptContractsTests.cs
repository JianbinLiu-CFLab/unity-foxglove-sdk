// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Domain", "Architecture")]
    public sealed class BridgeSampleScriptContractsTests
    {
        [Fact]
        public void BridgeSampleScriptsDoNotLaunchExternalTools()
        {
            var sampleDir = Path.Combine(TestSources.RepoRoot,
                "Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample");
            var scripts = Directory.GetFiles(sampleDir, "*.cs", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(scripts);

            var forbiddenCommandPattern = new Regex(
                @"(?:ros2\s+launch|ros2\s+run|colcon\s+build|cmd\.exe|powershell\.exe)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_5_3_OR_NEWER", "UNITY_EDITOR");

            foreach (var script in scripts)
            {
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(script), parseOptions, script).GetRoot();
                Assert.DoesNotContain(root.DescendantNodes().OfType<IdentifierNameSyntax>(),
                    id => id.Identifier.ValueText is "Process" or "ProcessStartInfo");
                foreach (var literal in root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                             .Where(node => node.IsKind(SyntaxKind.StringLiteralExpression)))
                {
                    Assert.DoesNotMatch(forbiddenCommandPattern, literal.Token.ValueText);
                }
            }
        }
    }
}
