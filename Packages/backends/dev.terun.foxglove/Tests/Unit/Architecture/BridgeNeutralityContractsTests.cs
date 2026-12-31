// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Consolidated Architecture contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Domain", "Architecture")]
    public sealed class BridgeNeutralityContractsTests
    {
        [Fact]
        public void BridgeCameraInfoAndProviderSessionContractsHold()
        {
            var camInfoRoot = ReviewBridgeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            Assert.True(camInfoRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "PublishOrdinaryTransport"
                && inv.ArgumentList.Arguments.Count >= 2
                && inv.ArgumentList.Arguments[1].ToString() == "typeof(SensorCameraInfoFrame).FullName"));

            var providerRoot = ReviewBridgeParse(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.cs",
                "UNITY_5_3_OR_NEWER");
            var providerClass = providerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "Ros2BridgeTransportProvider");
            Assert.NotNull(providerClass.BaseList);
            var baseTypes = providerClass.BaseList.Types.Select(t => t.Type.ToString()).ToArray();
            Assert.Contains("ITerunTransportProvider", baseTypes);
            Assert.Contains("ITerunOrdinaryPayloadMapper", baseTypes);
            Assert.NotNull(ReviewBridgeFindMethod(providerClass, "TryCaptureSession"));

            var sessionRoot = ReviewBridgeParse(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.Session.cs",
                "UNITY_5_3_OR_NEWER");
            var dispose = sessionRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Dispose"
                    && m.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                        inv.Expression is MemberBindingExpressionSyntax mb
                        && mb.Name.Identifier.ValueText == "ReleaseSession"));
            var terminalTry = Assert.Single(dispose.Body?.Statements.OfType<TryStatementSyntax>() ?? Enumerable.Empty<TryStatementSyntax>());
            Assert.NotNull(terminalTry.Finally);
            Assert.True(terminalTry.Finally.Block.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>().Any(ca =>
                ca.Expression.ToString() == "owner"
                && ca.WhenNotNull.ToString() == ".ReleaseSession(Generation)"));
        }

        [Fact]
        public void Ros2BridgeCodecsCatalogAndNativeSubscribeSampleContractsHold()
        {
            var bridgeCodecs = P44RbParse(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeMcapCodecs.cs");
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
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.cs",
                "UNITY_5_3_OR_NEWER");
            Assert.Contains(
                bridgeProviderTrees.SelectMany(t => t.DescendantNodes().OfType<BaseTypeSyntax>()),
                b => b.Type.ToString() == "ITerunOrdinaryPayloadMapper");
            Assert.Contains(
                bridgeProviderTrees.SelectMany(t => t.DescendantNodes().OfType<MemberAccessExpressionSyntax>()),
                m => m.ToString() == "Ros2BridgeMessageCodec.MessageEncoding");

            var ros2Catalog = P44RbParse(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/FoxgloveRos2MsgSchemaCatalog.cs");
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
                "Packages/ros2/dev.terun.ros2.native/Samples~/Terun ROS2 Native Subscribe/TerunRos2NativeSubscribeSample.cs");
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

            var pkgJson = JObject.Parse(File.ReadAllText(P44RbPath("Packages/ros2/dev.terun.ros2.native/package.json")));
            var samples = pkgJson["samples"] as JArray;
            Assert.NotNull(samples);
            Assert.Contains(samples!, s => string.Equals((string)s["displayName"], "Terun ROS2 Native Subscribe", StringComparison.Ordinal));

            var coreDiag = P44RbParse(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");

            var shippedLines = File.ReadLines(P44RbPath("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/AnalyzerReleases.Shipped.md")).ToList();
            var unshippedLines = File.ReadLines(P44RbPath("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md")).ToList();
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

            var r2fuDiag = P44RbParse("Packages/ros2/dev.terun.ros2.native/Editor/SourceGenerators/src/TerunR2fuDiagnostics.cs");
            var r2fuLiterals = r2fuDiag.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            var r2fuUnshippedLines = File.ReadLines(
                P44RbPath("Packages/ros2/dev.terun.ros2.native/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md")).ToList();
            for (var n = 1; n <= 16; n++)
            {
                var id = "FOXR2F" + n.ToString("000");
                Assert.Contains(id, r2fuLiterals);
                Assert.Contains(r2fuUnshippedLines, l => l.StartsWith(id + " | Terun.R2FU |", StringComparison.Ordinal));
            }
        }

        /// <summary>
        /// Verifies the ROS-free core generation fanout/origin boundary, reflection-free Bridge
        /// typed CDR generation, CMake/C++ duplex and origin probe contracts, and Python pin.
        /// </summary>
        [Fact]
        public void Ros2BridgeBidirectionalAuthorityAndDuplexProbeContractsHold()
        {
            AssertPinnedScriptHash();

            var coreFiles = CollectCSharpFiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/ClassFrameEmitter.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Transport/TerunTransportContributions.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Transport/TerunGeneratedTransportFanout.cs");
            var coreRoots = coreFiles.Select(f => ParseSyntax(f, Array.Empty<string>())).ToList();

            Assert.Contains(coreRoots.SelectMany(r => r.DescendantNodes().OfType<ClassDeclarationSyntax>()),
                c => c.Identifier.ValueText == "TerunGeneratedTransportFanout"
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && c.Members.OfType<MethodDeclarationSyntax>().Any(m =>
                        m.Identifier.ValueText == "Publish"
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword))
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                        && m.ReturnType.ToString() == "TerunGeneratedTransportFanoutResult"));

            Assert.Contains(coreRoots.SelectMany(r => CollectStringLiterals(r)),
                s => s.IndexOf("ITerunRemoteOwnershipSource", StringComparison.Ordinal) >= 0);

            var forbiddenCoreTokens = new[] { "Ros2Bridge", "Ros2Cdr", "U2R2" };
            foreach (var file in coreFiles)
            {
                var tokens = CollectSyntaxAndDisabledTokensFromFile(file);
                foreach (var forbidden in forbiddenCoreTokens)
                {
                    Assert.False(
                        tokens.Any(t => t.IndexOf(forbidden, StringComparison.Ordinal) >= 0),
                        $"Forbidden token {forbidden} found in {file}");
                }
            }

            var bridgeEmitterFiles = CollectCSharpFiles(
                "Packages/ros2/dev.terun.ros2.bridge/Editor/Terun/TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.cs",
                "Packages/ros2/dev.terun.ros2.bridge/Editor/Terun/TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.Dispatch.cs");
            var bridgeDir = Path.Combine(
                FindRepoRootDirectory(),
                "Packages/ros2/dev.terun.ros2.bridge/Editor/Terun/TerunBridgeSourceEmitter".Replace('/', Path.DirectorySeparatorChar));
            foreach (var extra in Directory.EnumerateFiles(bridgeDir, "*.cs", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(FindRepoRootDirectory(), extra).Replace('\\', '/');
                if (!bridgeEmitterFiles.Contains(rel, StringComparer.Ordinal))
                    bridgeEmitterFiles.Add(rel);
            }
            var bridgeLiterals = bridgeEmitterFiles
                .SelectMany(f => CollectStringLiterals(ParseSyntax(f, new[] { "TERUN_BRIDGE_ANALYZER" })))
                .Concat(bridgeEmitterFiles
                    .SelectMany(f => CollectStringLiterals(ParseSyntax(f, Array.Empty<string>()))))
                .ToList();
            Assert.Contains(bridgeLiterals, s => s.IndexOf("ITerunBridgeGeneratedSubscribeSource", StringComparison.Ordinal) >= 0);
            Assert.Contains(bridgeLiterals, s => s.IndexOf("Ros2CdrDeserializerRegistry.TryGetByClrType", StringComparison.Ordinal) >= 0);
            Assert.Contains(bridgeLiterals, s => s.IndexOf("EnsureFullyConsumed", StringComparison.Ordinal) >= 0);

            foreach (var file in bridgeEmitterFiles)
            {
                Assert.False(
                    ContainsDottedReferenceOrLiteralInFile(file, "System", "Reflection"),
                    $"Forbidden System.Reflection reference found in {file}");
            }

            var providerSession = ParseSyntax(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.Session.cs",
                new[] { "UNITY_5_3_OR_NEWER" });
            Assert.Contains(providerSession.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => !f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && f.Declaration.Type.ToString() == "Ros2BridgeGeneratedSubscriptionRuntime");
            Assert.Contains(providerSession.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "Ros2BridgeGeneratedSubscriptionRuntime");

            var cmakeLines = File.ReadAllLines(ResolveRepoFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/CMakeLists.txt"));
            AssertLinesContain(cmakeLines, "ament_add_gtest(test_generated_duplex");

            var originLines = File.ReadAllLines(ResolveRepoFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/test/test_origin_suppression.cpp"));
            AssertLinesContain(originLines, "take_serialized(", "publisher_gid", "ignore_local_publications = true");

            var duplexLines = File.ReadAllLines(ResolveRepoFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/test/test_generated_duplex.cpp"));
            AssertLinesContain(
                duplexLines,
                "GeneratedFoxgloveLogIsSuppressedLocallyAndForwardedExternally",
                "Phase181EnvelopeIsSuppressedLocallyAndForwardedExternally",
                "\"terun_interfaces_v1/msg/\"",
                "\"SampleCustomStateE57FAE86F8FEEnvelope\"");
        }

        /// <summary>
        /// Verifies Phase 93 Manager/Bridge separation and Phase 97 C++ health-ping / options immutability contracts.
        /// </summary>
        [Fact]
        public void BridgeBoundaryAndHealthContractsHold()
        {
            var pubRoots = B1dJsParseAcrossProfiles(ManagerPublishingPath);
            foreach (var root in pubRoots)
            {
                var protoRos2Methods = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "PublishRos2", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count >= 3
                                && string.Equals(m.ParameterList.Parameters[2].Type?.ToString(), "IMessage", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(protoRos2Methods);
            }

            var srvRoots = B1dJsParseAcrossProfiles(ManagerServerPath);
            foreach (var root in srvRoots)
            {
                Assert.Empty(root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) && string.Equals(t.ValueText, "cdr", StringComparison.Ordinal)));
                Assert.Empty(root.DescendantTokens()
                    .Where(t => (t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                                && t.ValueText.Contains("Ros2Bridge", StringComparison.Ordinal)));
            }

            using (var doc = StructuredConfigContract.LoadJsonDocument(BridgePackageJsonPath))
            {
                var desc = doc.RootElement.GetProperty("description").GetString() ?? string.Empty;
                Assert.Contains("CDR codecs", desc, StringComparison.Ordinal);
                Assert.Contains("ROS schema adapters", desc, StringComparison.Ordinal);
            }

            var cppReport = PythonAstProbeHelpers.B1dRunPythonReport(
                B1dJsBuildCppHealthPingProbeScript(useStdin: false));
            Assert.Contains("\"found\": true", cppReport, StringComparison.Ordinal);
            Assert.Contains("\"no_publisher_create\": true", cppReport, StringComparison.Ordinal);

            var optRoots = B1dJsParseAcrossProfiles(BridgeHealthOptionsPath);
            foreach (var root in optRoots)
            {
                var mutableProgress = root.DescendantNodes()
                    .OfType<PropertyDeclarationSyntax>()
                    .Where(p => string.Equals(p.Identifier.ValueText, "Progress", StringComparison.Ordinal)
                                && p.AccessorList != null
                                && p.AccessorList.Accessors.Any(a => a.IsKind(SyntaxKind.SetAccessorDeclaration)
                                                                     && !a.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))))
                    .ToArray();
                Assert.Empty(mutableProgress);
            }
        }

        private static readonly string ReviewBridgeRepoRoot = ReviewBridgeFindRepoRoot();

        private static MethodDeclarationSyntax ReviewBridgeFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode ReviewBridgeParse(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(ReviewBridgeReadText(relativePath), options).GetRoot();
        }

        private static string ReviewBridgeReadText(string relativePath)
        {
            var full = Path.Combine(ReviewBridgeRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string ReviewBridgeFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private static readonly string P44RbRepoRoot = P44RbFindRepoRoot();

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
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }

        private const string SmokeScriptRelPath =
            "Scripts/smoke/ros2/regression_checks/test_ros2_smoke_rviz_and_bridge_script_contracts.py";

        private const string SmokeScriptSha256 =
            "6ad5b09368c4d88dccab8ee212a1e18ae079c2748ac62d65b5e3e8963a898efc";

        private static void AssertPinnedScriptHash()
        {
            var raw = File.ReadAllBytes(ResolveRepoFile(SmokeScriptRelPath));
            var normalized = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(raw).Replace("\r\n", "\n"));
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized)).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(SmokeScriptSha256, actual);
        }

        private static void AssertLinesContain(string[] lines, params string[] requiredFragments)
        {
            foreach (var fragment in requiredFragments)
            {
                Assert.True(
                    lines.Any(l => l.IndexOf(fragment, StringComparison.Ordinal) >= 0),
                    $"Missing required fragment: {fragment}");
            }
        }

        private static List<string> CollectCSharpFiles(params string[] primaryFiles)
        {
            var root = FindRepoRootDirectory();
            var result = new List<string>();
            foreach (var primary in primaryFiles)
            {
                result.Add(primary);
                var stem = Path.GetFileNameWithoutExtension(primary);
                var parent = Path.GetDirectoryName(primary)?.Replace('\\', '/') ?? string.Empty;
                var decomposed = Path.Combine(root, parent, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var file in Directory.EnumerateFiles(decomposed, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        result.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
                    }
                }
            }

            return result;
        }

        private static List<string> CollectSyntaxAndDisabledTokensFromFile(string relativePath)
        {
            var source = File.ReadAllText(ResolveRepoFile(relativePath)).Replace("\r\n", "\n");
            var tokens = new List<string>();
            var tree = CSharpSyntaxTree.ParseText(source);
            foreach (var token in tree.GetRoot().DescendantTokens(descendIntoTrivia: true))
            {
                if (token.IsKind(SyntaxKind.IdentifierToken)
                    || token.IsKind(SyntaxKind.StringLiteralToken)
                    || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                {
                    tokens.Add(token.ValueText);
                }
                else if (token.IsKind(SyntaxKind.DisabledTextTrivia))
                {
                    // Handled below via trivia inspection.
                }
            }

            foreach (var trivia in tree.GetRoot().DescendantTrivia(descendIntoTrivia: true))
            {
                if (!trivia.IsKind(SyntaxKind.DisabledTextTrivia))
                    continue;
                foreach (var sub in SyntaxFactory.ParseTokens(trivia.ToFullString()))
                {
                    if (sub.IsKind(SyntaxKind.IdentifierToken)
                        || sub.IsKind(SyntaxKind.StringLiteralToken)
                        || sub.IsKind(SyntaxKind.InterpolatedStringTextToken)
                        || sub.IsKind(SyntaxKind.InterpolatedStringToken))
                    {
                        tokens.Add(sub.IsKind(SyntaxKind.InterpolatedStringToken) ? sub.Text : sub.ValueText);
                    }
                }
            }

            return tokens;
        }

        private static bool ContainsDottedReferenceOrLiteralInFile(string relativePath, string firstSegment, string secondSegment)
        {
            var source = File.ReadAllText(ResolveRepoFile(relativePath)).Replace("\r\n", "\n");
            var dotted = firstSegment + "." + secondSegment;
            var tree = CSharpSyntaxTree.ParseText(source);
            if (TokenStreamContainsDottedReference(
                    tree.GetRoot().DescendantTokens(descendIntoTrivia: false),
                    firstSegment,
                    secondSegment,
                    dotted))
            {
                return true;
            }

            foreach (var trivia in tree.GetRoot().DescendantTrivia(descendIntoTrivia: true))
            {
                if (!trivia.IsKind(SyntaxKind.DisabledTextTrivia))
                    continue;
                var stripped = StripDirectiveLines(trivia.ToFullString());
                if (TokenStreamContainsDottedReference(
                        SyntaxFactory.ParseTokens(stripped),
                        firstSegment,
                        secondSegment,
                        dotted))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TokenStreamContainsDottedReference(
            IEnumerable<SyntaxToken> tokens,
            string firstSegment,
            string secondSegment,
            string dotted)
        {
            var stage = 0;
            foreach (var token in tokens)
            {
                if ((token.IsKind(SyntaxKind.StringLiteralToken)
                     || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    && token.ValueText.IndexOf(dotted, StringComparison.Ordinal) >= 0)
                {
                    return true;
                }

                if (token.IsKind(SyntaxKind.InterpolatedStringToken)
                    && token.Text.IndexOf(dotted, StringComparison.Ordinal) >= 0)
                {
                    return true;
                }

                if (stage == 0)
                {
                    stage = token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == firstSegment ? 1 : 0;
                }
                else if (stage == 1)
                {
                    if (token.IsKind(SyntaxKind.DotToken))
                        stage = 2;
                    else
                        stage = token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == firstSegment ? 1 : 0;
                }
                else
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == secondSegment)
                        return true;
                    stage = token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == firstSegment ? 1 : 0;
                }
            }

            return false;
        }

        private static string StripDirectiveLines(string text)
        {
            var sb = new StringBuilder(text.Length);
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].TrimStart().StartsWith("#", StringComparison.Ordinal))
                    sb.Append(lines[i]);
                if (i < lines.Length - 1)
                    sb.Append('\n');
            }

            return sb.ToString();
        }

        private static List<string> CollectStringLiterals(SyntaxNode root)
        {
            var result = root.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            result.AddRange(root.DescendantNodes()
                .OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText));
            return result;
        }

        private static CompilationUnitSyntax ParseSyntax(string relativePath, string[] preprocessorSymbols)
        {
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveRepoFile(relativePath)).Replace("\r\n", "\n"), options).GetCompilationUnitRoot();
        }

        private static string ResolveRepoFile(string relativePath)
        {
            return Path.Combine(FindRepoRootDirectory(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string FindRepoRootDirectory()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return current.FullName;
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private const string ManagerPublishingPath = "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs";

        private const string ManagerServerPath = "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs";

        private const string BridgePackageJsonPath = "Packages/ros2/dev.terun.ros2.bridge/package.json";

        private const string BridgeHealthOptionsPath = "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthOptions.cs";

        private static string B1dJsBuildCppHealthPingProbeScript(bool useStdin)
        {
            var sourceExpr = useStdin
                ? "src = sys.stdin.read().replace('\\r\\n', '\\n')\n"
                : "root = pathlib.Path(sys.argv[1])\n"
                  + "src = (root / 'Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/PublisherRuntime.inl').read_text(encoding='utf-8').replace('\\r\\n', '\\n')\n";

            return "import json, pathlib, sys\n"
                + sourceExpr
                + "QUALIFIERS = {'const', 'noexcept', 'override', 'final'}\n"
                + "def splice_cpp_outside_raw_strings(s):\n"
                + "    out, i, n = [], 0, len(s)\n"
                + "    while i < n:\n"
                + "        raw_prefix = None\n"
                + "        for pfx in ('u8R\"', 'uR\"', 'UR\"', 'LR\"', 'R\"'):\n"
                + "            if s.startswith(pfx, i):\n"
                + "                raw_prefix = pfx; break\n"
                + "        if raw_prefix is not None:\n"
                + "            qpos = i + len(raw_prefix)\n"
                + "            lp = s.find('(', qpos)\n"
                + "            if lp < 0: raise ValueError('unterminated raw string delimiter')\n"
                + "            delim = s[qpos:lp]\n"
                + "            if len(delim) > 16 or any(ch in ' ()\\\\\\t\\v\\f\\n\\r' for ch in delim):\n"
                + "                raise ValueError('invalid raw string delimiter')\n"
                + "            end = s.find(')' + delim + '\"', lp + 1)\n"
                + "            if end < 0: raise ValueError('unterminated raw string literal')\n"
                + "            nxt_i = end + len(delim) + 2\n"
                + "            out.append(s[i:nxt_i]); i = nxt_i; continue\n"
                + "        if s[i] == '\\\\' and i + 1 < n and s[i+1] == '\\n':\n"
                + "            i += 2; continue\n"
                + "        out.append(s[i]); i += 1\n"
                + "    return ''.join(out)\n"
                + "def tokenize_cpp(raw_s):\n"
                + "    s = splice_cpp_outside_raw_strings(raw_s)\n"
                + "    toks, i, n = [], 0, len(s)\n"
                + "    at_line_start = True\n"
                + "    while i < n:\n"
                + "        c = s[i]\n"
                + "        nxt = s[i+1] if i+1 < n else ''\n"
                + "        if c == '\\n': at_line_start = True; i += 1; continue\n"
                + "        if c.isspace(): i += 1; continue\n"
                + "        if c == '/' and nxt == '/':\n"
                + "            i += 2\n"
                + "            while i < n and s[i] != '\\n': i += 1\n"
                + "            continue\n"
                + "        if c == '/' and nxt == '*':\n"
                + "            end = s.find('*/', i + 2)\n"
                + "            if end < 0: raise ValueError('unterminated block comment')\n"
                + "            i = end + 2; continue\n"
                + "        if c == '#' and at_line_start:\n"
                + "            st = i; i += 1\n"
                + "            while i < n and s[i] != '\\n': i += 1\n"
                + "            line = s[st:i]\n"
                + "            rest = line[1:].lstrip()\n"
                + "            kw = ''\n"
                + "            for ch in rest:\n"
                + "                if ch.isalnum() or ch == '_': kw += ch\n"
                + "                else: break\n"
                + "            toks.append(('pp', kw, line)); at_line_start = False; continue\n"
                + "        at_line_start = False\n"
                + "        raw_prefix = None\n"
                + "        for pfx in ('u8R\"', 'uR\"', 'UR\"', 'LR\"', 'R\"'):\n"
                + "            if s.startswith(pfx, i):\n"
                + "                raw_prefix = pfx; break\n"
                + "        if raw_prefix is not None:\n"
                + "            qpos = i + len(raw_prefix)\n"
                + "            lp = s.find('(', qpos)\n"
                + "            if lp < 0: raise ValueError('unterminated raw string delimiter')\n"
                + "            delim = s[qpos:lp]\n"
                + "            if len(delim) > 16 or any(ch in ' ()\\\\\\t\\v\\f\\n\\r' for ch in delim):\n"
                + "                raise ValueError('invalid raw string delimiter')\n"
                + "            end = s.find(')' + delim + '\"', lp + 1)\n"
                + "            if end < 0: raise ValueError('unterminated raw string literal')\n"
                + "            toks.append(('str', s[lp+1:end])); i = end + len(delim) + 2; continue\n"
                + "        str_prefix = None\n"
                + "        for pfx in ('u8\"', 'u\"', 'U\"', 'L\"', '\"'):\n"
                + "            if s.startswith(pfx, i):\n"
                + "                str_prefix = pfx; break\n"
                + "        if str_prefix is not None:\n"
                + "            i += len(str_prefix)\n"
                + "            while i < n and s[i] != '\"':\n"
                + "                if s[i] == '\\n': raise ValueError('unterminated string literal')\n"
                + "                if s[i] == '\\\\':\n"
                + "                    if i + 1 >= n: raise ValueError('unterminated string escape')\n"
                + "                    i += 2\n"
                + "                else: i += 1\n"
                + "            if i >= n: raise ValueError('unterminated string literal')\n"
                + "            toks.append(('str', '')); i += 1; continue\n"
                + "        if c.isdigit():\n"
                + "            i += 1\n"
                + "            while i < n and (s[i].isalnum() or s[i] in ('_', \"'\", '.')): i += 1\n"
                + "            toks.append(('num', '')); continue\n"
                + "        char_prefix = None\n"
                + "        for pfx in (\"u8'\", \"u'\", \"U'\", \"L'\", \"'\"):\n"
                + "            if s.startswith(pfx, i):\n"
                + "                char_prefix = pfx; break\n"
                + "        if char_prefix is not None:\n"
                + "            i += len(char_prefix)\n"
                + "            while i < n and s[i] != \"'\":\n"
                + "                if s[i] == '\\n': raise ValueError('unterminated char literal')\n"
                + "                if s[i] == '\\\\':\n"
                + "                    if i + 1 >= n: raise ValueError('unterminated char escape')\n"
                + "                    i += 2\n"
                + "                else: i += 1\n"
                + "            if i >= n: raise ValueError('unterminated char literal')\n"
                + "            toks.append(('char', '')); i += 1; continue\n"
                + "        if c.isalpha() or c == '_':\n"
                + "            st = i; i += 1\n"
                + "            while i < n and (s[i].isalnum() or s[i] == '_'): i += 1\n"
                + "            toks.append(('ident', s[st:i])); continue\n"
                + "        toks.append(('punct', c)); i += 1\n"
                + "    return toks\n"
                + "def validate_preprocessor_safety(toks):\n"
                + "    pp_braces = []\n"
                + "    pp_depths = []\n"
                + "    for tk in toks:\n"
                + "        pp_depths.append(len(pp_braces))\n"
                + "        if tk[0] == 'pp':\n"
                + "            kw, line = tk[1], tk[2]\n"
                + "            if kw == 'define' and any(x in line for x in ('{', '}', 'handle_health_ping', 'create_generic_publisher')):\n"
                + "                raise ValueError('unsupported #define affecting health ping probe: ' + line)\n"
                + "            if kw in ('if', 'ifdef', 'ifndef'):\n"
                + "                pp_braces.append(0)\n"
                + "            elif kw in ('elif', 'else'):\n"
                + "                if not pp_braces: raise ValueError('unmatched #' + kw)\n"
                + "                if pp_braces[-1] != 0: raise ValueError('unbalanced braces in preprocessor branch before #' + kw)\n"
                + "            elif kw == 'endif':\n"
                + "                if not pp_braces: raise ValueError('unmatched #endif')\n"
                + "                if pp_braces.pop() != 0: raise ValueError('unbalanced braces in preprocessor branch before #endif')\n"
                + "        elif pp_braces:\n"
                + "            if tk == ('punct', '{'): pp_braces[-1] += 1\n"
                + "            elif tk == ('punct', '}'):\n"
                + "                pp_braces[-1] -= 1\n"
                + "                if pp_braces[-1] < 0: raise ValueError('closing brace escapes preprocessor conditional branch')\n"
                + "    if pp_braces: raise ValueError('unterminated preprocessor conditional block')\n"
                + "    return pp_depths\n"
                + "def match_balanced(toks, open_idx, op, cl):\n"
                + "    depth, j = 0, open_idx\n"
                + "    while j < len(toks):\n"
                + "        if toks[j] == ('punct', op): depth += 1\n"
                + "        elif toks[j] == ('punct', cl):\n"
                + "            depth -= 1\n"
                + "            if depth == 0: return j\n"
                + "        j += 1\n"
                + "    raise ValueError('unterminated ' + op + cl)\n"
                + "toks = tokenize_cpp(src)\n"
                + "pp_depths = validate_preprocessor_safety(toks)\n"
                + "defs = []\n"
                + "sig = [('ident', 'void'), ('ident', 'handle_health_ping'), ('punct', '(')]\n"
                + "for idx in range(len(toks) - len(sig) + 1):\n"
                + "    if toks[idx:idx+len(sig)] == sig:\n"
                + "        if pp_depths[idx] > 0:\n"
                + "            raise ValueError('handle_health_ping appears inside conditional compilation')\n"
                + "        end_p = match_balanced(toks, idx + 2, '(', ')')\n"
                + "        k = end_p + 1\n"
                + "        while k < len(toks) and toks[k][0] == 'ident' and toks[k][1] in QUALIFIERS:\n"
                + "            k += 1\n"
                + "        if k < len(toks) and toks[k] == ('punct', ';'):\n"
                + "            continue\n"
                + "        if k < len(toks) and toks[k] == ('punct', '{'):\n"
                + "            end_b = match_balanced(toks, k, '{', '}')\n"
                + "            body_toks = toks[k+1:end_b]\n"
                + "            if any(t[0] == 'pp' for t in body_toks):\n"
                + "                raise ValueError('preprocessor directive inside handle_health_ping body')\n"
                + "            defs.append(body_toks)\n"
                + "        else:\n"
                + "            raise ValueError('unexpected handle_health_ping syntax')\n"
                + "if len(defs) != 1:\n"
                + "    raise ValueError(f'expected unique handle_health_ping definition, found {len(defs)}')\n"
                + "body = defs[0]\n"
                + "print(json.dumps({'found': True, 'no_publisher_create': not any(t == ('ident', 'create_generic_publisher') for t in body)}))\n";
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1dJsParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var decomposedDir = Path.Combine(Path.GetDirectoryName(fullPath), "Decomposed", Path.GetFileNameWithoutExtension(fullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }
    }
}
