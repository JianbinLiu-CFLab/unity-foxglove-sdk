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
                b => b.Type.ToString() == "ITerunOrdinaryPayloadMapper");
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
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/Terun ROS2 Native Subscribe/Phase179TerunRos2NativeSubscribe.cs");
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
                .Count(m => m.ToString() == "TerunRos2TransportProvider.IdValue"));
            Assert.Contains(
                sampleTree.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CopyBounded");

            var pkgJson = JObject.Parse(File.ReadAllText(P44RbPath("Packages/dev.unity2foxglove.ros2forunity/package.json")));
            var samples = pkgJson["samples"] as JArray;
            Assert.NotNull(samples);
            Assert.Contains(samples!, s => string.Equals((string)s["displayName"], "Terun ROS2 Native Subscribe", StringComparison.Ordinal));

            var coreDiag = P44RbParse(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            var coreDiagTrivia = string.Concat(coreDiag.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains(
                "Legacy Terun diagnostic IDs 023 through 044 and unshipped IDs 201, 205, 206, 214, 400, 401, and 601 are permanently retired and must never be reused.",
                coreDiagTrivia,
                StringComparison.Ordinal);

            var shippedLines = File.ReadLines(P44RbPath("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Shipped.md")).ToList();
            var unshippedLines = File.ReadLines(P44RbPath("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md")).ToList();
            var retired = new[]
            {
                ("TERUN023", "TERUN600"), ("TERUN024", "TERUN200"), ("TERUN025", "TERUN201"),
                ("TERUN026", "TERUN400"), ("TERUN027", "TERUN202"), ("TERUN028", "TERUN203"),
                ("TERUN029", "TERUN601"), ("TERUN030", "TERUN602"), ("TERUN031", "TERUN603"),
                ("TERUN032", "TERUN604"), ("TERUN033", "TERUN605"), ("TERUN034", "TERUN401"),
                ("TERUN035", "TERUN204"), ("TERUN036", "TERUN205"), ("TERUN037", "TERUN206"),
                ("TERUN038", "TERUN207"), ("TERUN039", "TERUN208"), ("TERUN040", "TERUN209"),
                ("TERUN041", "TERUN210"), ("TERUN042", "TERUN211"), ("TERUN043", "TERUN212"),
                ("TERUN044", "TERUN213"),
            };
            foreach (var (oldId, newId) in retired)
            {
                Assert.Contains(shippedLines, l => l.StartsWith(oldId + " | Terun |", StringComparison.Ordinal));
                Assert.Contains(unshippedLines, l => l.StartsWith(oldId + " | Terun |", StringComparison.Ordinal)
                    && l.IndexOf("Retired; renumbered as " + newId + " and permanently reserved.", StringComparison.Ordinal) >= 0);
            }
            foreach (var activeId in new[]
                     {
                         "TERUN200", "TERUN202", "TERUN203", "TERUN215", "TERUN216",
                         "TERUN600", "TERUN602", "TERUN603", "TERUN604", "TERUN605",
                         "TERUN609", "TERUN610", "TERUN616", "TERUN617", "TERUN618",
                         "TERUN619", "TERUN620", "TERUN621", "TERUN622",
                     })
            {
                Assert.Contains(unshippedLines, l => l.StartsWith(activeId + " | Terun |", StringComparison.Ordinal));
            }
            Assert.Contains(unshippedLines, l => l.IndexOf(
                "TERUN204, TERUN207-TERUN212, TERUN402, TERUN606-TERUN608, and TERUN611-TERUN615 are retired before release with the removed closed transport model and remain permanently reserved.",
                StringComparison.Ordinal) >= 0);

            var r2fuDiag = P44RbParse("Packages/dev.unity2foxglove.ros2forunity/Editor/SourceGenerators/src/TerunR2fuDiagnostics.cs");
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
                Assert.Contains(r2fuUnshippedLines, l => l.StartsWith(id + " | Terun.R2FU |", StringComparison.Ordinal));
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
