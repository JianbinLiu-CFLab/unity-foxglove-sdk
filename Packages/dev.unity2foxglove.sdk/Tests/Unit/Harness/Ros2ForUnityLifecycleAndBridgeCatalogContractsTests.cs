// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class Ros2ForUnityLifecycleAndBridgeCatalogContractsTests
    {
        private static readonly string P44RbRepoRoot = P44RbFindRepoRoot();

        [Fact]
        public void Ros2ForUnityRuntimeSelectorAndDistroLifecycleContractsHold()
        {
            var selector = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P44RbPath("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelectorInspector.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR")).GetCompilationUnitRoot();
            var selectorMethods = selector.DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();
            Assert.Contains(selectorMethods, m => m.Identifier.ValueText == "DrawRestartStatus"
                && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Contains(selectorMethods, m => m.Identifier.ValueText == "SwitchAndResolve"
                && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.Modifiers.Any(SyntaxKind.StaticKeyword));

            var jazzyTrees = P44RbParseWithPartials(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            Assert.Contains(
                jazzyTrees.SelectMany(t => t.DescendantNodes().OfType<EnumDeclarationSyntax>()),
                e => e.Identifier.ValueText == "LifecycleState");
            Assert.Contains(
                jazzyTrees.SelectMany(t => t.DescendantNodes().OfType<FieldDeclarationSyntax>()),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "referenceCount"));
            Assert.Contains(
                jazzyTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "AcquireContextOwner");
            Assert.Contains(
                jazzyTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "Dispose"
                    && m.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 0);
            Assert.Contains(
                jazzyTrees.SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                i => i.Expression.ToString() == "GC.SuppressFinalize"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.ThisExpression));

            var lyricalTrees = P44RbParseWithPartials(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var lyricalCtor = lyricalTrees.SelectMany(t => t.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
                .First(c => c.Identifier.ValueText == "ROS2ForUnity");
            var winIf = lyricalCtor.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString() == "GetOS() == Platform.Windows" && s.Else != null);
            var winCalls = winIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Select(i => i.Expression.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.DoesNotContain("SetStandaloneRosDistro", winCalls);
            Assert.DoesNotContain("SetStandalonePrefixPath", winCalls);
            Assert.DoesNotContain("SetStandaloneRmwImplementation", winCalls);
            Assert.DoesNotContain("SetStandaloneRcutilsConsoleMode", winCalls);

            var completeShutdown = lyricalTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "CompleteShutdownShared");
            Assert.Contains(
                completeShutdown.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ROS2UnityComponent.StopAllExecutorsForRosShutdown");
            Assert.Contains(
                completeShutdown.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CompleteNativeShutdownLocked");
            Assert.Contains(
                lyricalTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "TryReleaseNativeContextLocked");
        }

        [Fact]
        public void Ros2BridgeCodecsCatalogAndNativeSubscribeSampleContractsHold()
        {
            var bridgeCodecs = P44RbParse(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeMcapCodecs.cs");
            Assert.Contains(
                bridgeCodecs.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "RegisterRos2MsgSchemaChannel");
            var codecCalls = bridgeCodecs.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Select(i => i.Expression.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("runtime.RegisterSchemaChannel", codecCalls);
            Assert.Contains("session.RegisterSchemaChannel", codecCalls);
            var codecIds = bridgeCodecs.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(id => id.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("MessageEncoding", codecIds);
            Assert.Contains("SchemaEncoding", codecIds);

            var bridgeProviderTrees = P44RbParseWithPartials(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs",
                "UNITY_5_3_OR_NEWER");
            Assert.Contains(
                bridgeProviderTrees.SelectMany(t => t.DescendantNodes().OfType<BaseTypeSyntax>()),
                b => b.Type.ToString() == "IFoxRunOrdinaryPayloadMapper");
            Assert.Contains(
                bridgeProviderTrees.SelectMany(t => t.DescendantNodes().OfType<MemberAccessExpressionSyntax>()),
                m => m.ToString() == "Ros2BridgeMcapCodecs.MessageEncoding");

            var ros2Catalog = P44RbParse(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/FoxgloveRos2MsgSchemaCatalog.cs");
            var catTrivia = string.Concat(ros2Catalog.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains("deterministic startup cost", catTrivia, StringComparison.Ordinal);
            Assert.Contains(
                ros2Catalog.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("Duplicate ROS2 schema name in Foxglove catalog", StringComparison.Ordinal));
            Assert.Contains(
                ros2Catalog.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ros2StandardMsgSchemaCatalog.TryGet"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "schemaName"
                    && i.ArgumentList.Arguments[1].ToString() == "out entry");

            var samplePath = P44RbPath(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/FoxRun ROS2 Native Subscribe/Phase179FoxRunRos2NativeSubscribe.cs");
            var sampleTree = CSharpSyntaxTree.ParseText(
                File.ReadAllText(samplePath),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN")).GetCompilationUnitRoot();
            Assert.Contains(
                sampleTree.DescendantTrivia().Select(t => t.GetStructure()).OfType<IfDirectiveTriviaSyntax>(),
                d => d.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "UNITY2FOXGLOVE_ROS2_FOR_UNITY"));
            var sampleTypes = sampleTree.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Select(f => f.Declaration.Type.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("std_msgs.msg.String", sampleTypes);
            Assert.Contains("geometry_msgs.msg.Twist", sampleTypes);
            Assert.Contains("sensor_msgs.msg.Joy", sampleTypes);
            Assert.Contains("sensor_msgs.msg.Imu", sampleTypes);
            Assert.Equal(4, sampleTree.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Count(m => m.ToString() == "FoxRunRos2TransportProvider.IdValue"));
            Assert.Contains(
                sampleTree.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CopyBounded");

            var pkgJson = JObject.Parse(File.ReadAllText(P44RbPath("Packages/dev.unity2foxglove.ros2forunity/package.json")));
            var samples = pkgJson["samples"] as JArray;
            Assert.NotNull(samples);
            Assert.Contains(samples!, s => string.Equals((string)s["displayName"], "FoxRun ROS2 Native Subscribe", StringComparison.Ordinal));

            var coreDiag = P44RbParse(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            var coreDiagTrivia = string.Concat(coreDiag.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains(
                "Legacy FoxRun diagnostic IDs 023 through 044 and unshipped IDs 201, 205, 206, 214, 400, 401, and 601 are permanently retired and must never be reused.",
                coreDiagTrivia,
                StringComparison.Ordinal);

            var shippedLines = File.ReadLines(P44RbPath("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Shipped.md")).ToList();
            var unshippedLines = File.ReadLines(P44RbPath("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md")).ToList();
            var retired = new[]
            {
                ("FOXRUN023", "FOXRUN600"), ("FOXRUN024", "FOXRUN200"), ("FOXRUN025", "FOXRUN201"),
                ("FOXRUN026", "FOXRUN400"), ("FOXRUN027", "FOXRUN202"), ("FOXRUN028", "FOXRUN203"),
                ("FOXRUN029", "FOXRUN601"), ("FOXRUN030", "FOXRUN602"), ("FOXRUN031", "FOXRUN603"),
                ("FOXRUN032", "FOXRUN604"), ("FOXRUN033", "FOXRUN605"), ("FOXRUN034", "FOXRUN401"),
                ("FOXRUN035", "FOXRUN204"), ("FOXRUN036", "FOXRUN205"), ("FOXRUN037", "FOXRUN206"),
                ("FOXRUN038", "FOXRUN207"), ("FOXRUN039", "FOXRUN208"), ("FOXRUN040", "FOXRUN209"),
                ("FOXRUN041", "FOXRUN210"), ("FOXRUN042", "FOXRUN211"), ("FOXRUN043", "FOXRUN212"),
                ("FOXRUN044", "FOXRUN213"),
            };
            foreach (var (oldId, newId) in retired)
            {
                Assert.Contains(shippedLines, l => l.StartsWith(oldId + " | FoxRun |", StringComparison.Ordinal));
                Assert.Contains(unshippedLines, l => l.StartsWith(oldId + " | FoxRun |", StringComparison.Ordinal)
                    && l.IndexOf("Retired; renumbered as " + newId + " and permanently reserved.", StringComparison.Ordinal) >= 0);
            }
            foreach (var activeId in new[]
                     {
                         "FOXRUN200", "FOXRUN202", "FOXRUN203", "FOXRUN215", "FOXRUN216",
                         "FOXRUN600", "FOXRUN602", "FOXRUN603", "FOXRUN604", "FOXRUN605",
                         "FOXRUN609", "FOXRUN610", "FOXRUN616", "FOXRUN617", "FOXRUN618",
                         "FOXRUN619", "FOXRUN620", "FOXRUN621", "FOXRUN622",
                     })
            {
                Assert.Contains(unshippedLines, l => l.StartsWith(activeId + " | FoxRun |", StringComparison.Ordinal));
            }
            Assert.Contains(unshippedLines, l => l.IndexOf(
                "FOXRUN204, FOXRUN207-FOXRUN212, FOXRUN402, FOXRUN606-FOXRUN608, and FOXRUN611-FOXRUN615 are retired before release with the removed closed transport model and remain permanently reserved.",
                StringComparison.Ordinal) >= 0);

            var r2fuDiag = P44RbParse("Packages/dev.unity2foxglove.ros2forunity/Editor/SourceGenerators/src/FoxRunR2fuDiagnostics.cs");
            var r2fuLiterals = r2fuDiag.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            var r2fuUnshippedLines = File.ReadLines(
                P44RbPath("Packages/dev.unity2foxglove.ros2forunity/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md")).ToList();
            for (var n = 1; n <= 16; n++)
            {
                var id = "FOXR2F" + n.ToString("000");
                Assert.Contains(id, r2fuLiterals);
                Assert.Contains(r2fuUnshippedLines, l => l.StartsWith(id + " | FoxRun.R2FU |", StringComparison.Ordinal));
            }
        }

        private static string P44RbPath(string relativePath)
            => Path.Combine(P44RbRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax P44RbParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P44RbPath(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P44RbParseWithPartials(string relativePath, params string[] symbols)
        {
            var opts = symbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            var full = P44RbPath(relativePath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full), opts).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            if (dir != null)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                {
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(sibling), opts).GetCompilationUnitRoot());
                }
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                    {
                        list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part), opts).GetCompilationUnitRoot());
                    }
                }
            }
            return list;
        }

        private static string P44RbFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
