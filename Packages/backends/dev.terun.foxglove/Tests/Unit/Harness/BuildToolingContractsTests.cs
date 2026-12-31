// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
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

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class BuildToolingContractsTests
    {
        /// <summary>
        /// Verifies Phase112, Phase112B, Phase115G, Phase116, and Phase126 Terun/Replay/MCAP/Architecture contracts.
        /// </summary>
        [Fact]
        public void TerunReplayMcapAndArchitectureContractsHold()
        {
            var debugOverlayRoots = B2BrParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveDebugOverlay.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(debugOverlayRoots, "GetOrRegisterSchemaChannel");
            B2BrAssertNoIdentifierNamed(debugOverlayRoots, "GetOrRegisterSchemaChannel");
            foreach (var token in new[]
            {
                "TerunManifest",
                "ManifestHasher",
                "TerunSchemaInfo",
                "ReplayController",
                "McapReplayEngine",
                "protobuf",
                "ROS2",
                "R2FU",
            })
            {
                B2BrAssertNoSymbolOrLiteralContaining(debugOverlayRoots, token, StringComparison.OrdinalIgnoreCase);
            }

            var playModeHookRoots = B2BrParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestPlayModeHook.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(playModeHookRoots, "GenerateSourceFiles");
            B2BrAssertNoStringLiteralContaining(playModeHookRoots, "Scripts/Generated", StringComparison.Ordinal);

            var terunDocPaths = new[]
            {
                "Packages/backends/dev.terun.foxglove/Documentation~/en/07_Terun_Zero_Code_Publishing.md",
                "Packages/backends/dev.terun.foxglove/Documentation~/zh/07_Terun自动发布.md",
                "docs/research-shared-emitter-architecture.md",
            };
            foreach (var docPath in terunDocPaths)
            {
                var doc = MarkdownContractDocument.LoadRepositoryFile(docPath);
                foreach (var term in new[] { "debug overlay", "non-contract", "not included", "replay" })
                {
                    Assert.Contains(doc.ProseLines, line =>
                        line.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
                }
                foreach (var term in new[] { "canonical manifest", "governance", "timestamps", "machine-local" })
                {
                    Assert.Contains(doc.ProseLines, line =>
                        line.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
                }
            }

            var replayAdapterRoots = B2BrParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            foreach (var root in replayAdapterRoots)
            {
                var badTimestampDeferral = root.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.LessThanOrEqualExpression))
                    .Where(b =>
                        b.Left.ToString().IndexOf("LogTimeNs", StringComparison.Ordinal) >= 0
                        && b.Right.ToString().IndexOf("ReplayStartTimeNs", StringComparison.Ordinal) >= 0)
                    .ToArray();
                Assert.Empty(badTimestampDeferral);
            }

            var modelRoots = new[]
                {
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModel.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunNormalizedScheduleTuple.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunEncodingVariantAvailability.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationType.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationMember.cs",
                }
                .SelectMany(path => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path))
                .ToArray();
            var canonicalSelectors = modelRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "SelectCanonicalSourceType", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(canonicalSelectors);
            foreach (var selector in canonicalSelectors)
            {
                var idents = selector.DescendantNodes()
                    .OfType<IdentifierNameSyntax>()
                    .Select(id => id.Identifier.ValueText)
                    .ToArray();
                Assert.DoesNotContain("RawObservedTypeName", idents);
                Assert.Contains("EmissionTypeName", idents);
            }
            foreach (var root in modelRoots)
            {
                var rawFallbackLocals = root.DescendantNodes()
                    .OfType<VariableDeclaratorSyntax>()
                    .Where(v => string.Equals(v.Identifier.ValueText, "sourceType", StringComparison.Ordinal)
                                && v.Initializer != null
                                && v.Initializer.Value is ConditionalExpressionSyntax cond
                                && cond.Condition.ToString().IndexOf("IsArray", StringComparison.Ordinal) >= 0
                                && cond.WhenFalse.ToString().IndexOf("RawObservedTypeName", StringComparison.Ordinal) >= 0)
                    .ToArray();
                Assert.Empty(rawFallbackLocals);
            }

            var shippedRows = B2BrLoadAnalyzerReleaseRows(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            Assert.Contains(shippedRows, row =>
                string.Equals(row.RuleId, "TERUN006", StringComparison.Ordinal)
                && string.Equals(row.Category, "Terun", StringComparison.Ordinal)
                && string.Equals(row.Severity, "Error", StringComparison.Ordinal));

            var enMcap = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/08_MCAP_Recording_and_Replay.md");
            var zhMcap = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/zh/08_MCAP录制回放.md");
            Assert.True(enMcap.HasInlineCodeToken("McapDataLoader"));
            Assert.True(zhMcap.HasInlineCodeToken("McapDataLoader"));

            var archDoc = MarkdownContractDocument.LoadRepositoryFile("docs/architecture-patterns.md");
            Assert.Contains(archDoc.Headings, h =>
                h.Text.IndexOf("Architecture Health Gate", StringComparison.Ordinal) >= 0);
            Assert.True(archDoc.HasInlineCodeToken("Experimental/"));
        }

        /// <summary>
        /// Verifies that Phase138M negative guards catch reflection strings, preprocessor directives,
        /// and missing or unlisted partial files in fail-closed partial source sets.
        /// </summary>
        [Fact]
        public void NegativeGuardsCatchReflectionStringPreprocessorAndPartialDriftMutations()
        {
            var cleanPolicy = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "internal static class Ros2NativeOutputPolicy { public static bool IsEnabled() => true; }",
                "SyntheticCleanOutputPolicy.cs");
            B3R2AssertNoSymbolOrLiteralContaining(cleanPolicy, "_ros2NativeEnabled", StringComparison.Ordinal);

            foreach (var badPolicy in new[]
            {
                "internal static class Ros2NativeOutputPolicy { private static bool _ros2NativeEnabled; }",
                "internal static class Ros2NativeOutputPolicy { public static object Get() => typeof(Ros2NativeOutputPolicy).GetField(\"_ros2NativeEnabled\"); }",
                "internal static class Ros2NativeOutputPolicy { public static string Name() => $\"_ros2NativeEnabled\"; }",
                "#if _ros2NativeEnabled\ninternal static class Ros2NativeOutputPolicy {}\n#else\ninternal static class Ros2NativeOutputPolicy {}\n#endif\n",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badPolicy, "SyntheticBadOutputPolicy.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    B3R2AssertNoSymbolOrLiteralContaining(roots, "_ros2NativeEnabled", StringComparison.Ordinal));
            }

            var badDirective = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY\nclass A {}\n#else\nclass A {}\n#endif\n",
                "SyntheticBadRos2Directive.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                B3R2AssertNoSymbolOrLiteralContaining(badDirective, "ROS2", StringComparison.Ordinal));

            var tempRoot = Path.Combine(Path.GetTempPath(), "b3r2_partial_guard_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var edDir = Path.Combine(tempRoot, "Editor");
                Directory.CreateDirectory(edDir);
                File.WriteAllText(Path.Combine(edDir, "CamEd.cs"), "namespace Unity.FoxgloveSDK.Editor { public partial class CamEd {} }");
                File.WriteAllText(Path.Combine(edDir, "CamEd.Paths.cs"), "namespace Unity.FoxgloveSDK.Editor { public partial class CamEd {} }");
                File.WriteAllText(Path.Combine(edDir, "CamEd.Sections.cs"), "namespace Unity.FoxgloveSDK.Editor { public partial class CamEd {} }");
                Assert.Throws<InvalidDataException>(() =>
                    B3R2ParseRequiredSourceSetFromRoot(tempRoot, "Editor/CamEd.cs",
                        new[] { "CamEd.Paths.cs", "CamEd.Sections.cs", "CamEd.Windows.cs" }));

                File.WriteAllText(Path.Combine(edDir, "CamEd.Windows.cs"), "namespace Unity.FoxgloveSDK.Editor { public partial class CamEd {} }");
                var ok = B3R2ParseRequiredSourceSetFromRoot(tempRoot, "Editor/CamEd.cs",
                    new[] { "CamEd.Paths.cs", "CamEd.Sections.cs", "CamEd.Windows.cs" });
                Assert.NotEmpty(ok);

                File.WriteAllText(Path.Combine(edDir, "UnlistedPartial.cs"), "namespace Unity.FoxgloveSDK.Editor { public partial class CamEd {} }");
                Assert.Throws<InvalidDataException>(() =>
                    B3R2ParseRequiredSourceSetFromRoot(tempRoot, "Editor/CamEd.cs",
                        new[] { "CamEd.Paths.cs", "CamEd.Sections.cs", "CamEd.Windows.cs" }));
                File.Delete(Path.Combine(edDir, "UnlistedPartial.cs"));

                File.WriteAllText(Path.Combine(edDir, "CamEdLegacy.cs"),
                    "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class CamEd { private string L => \"ROS2 Outputs\"; } }\n#endif\n");
                Assert.Throws<InvalidDataException>(() =>
                    B3R2ParseRequiredSourceSetFromRoot(tempRoot, "Editor/CamEd.cs",
                        new[] { "CamEd.Paths.cs", "CamEd.Sections.cs", "CamEd.Windows.cs" }));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        /// <summary>
        /// Verifies Phase 164-38 cursor endpoint/extension and Phase 164-41/43 Python tooling fast-path contracts.
        /// </summary>
        [Fact]
        public void CursorExtensionAndPythonToolingContractsHold()
        {
            var cursorRoots = B1dTcParseAcrossProfiles(CursorEndpointPath);
            foreach (var root in cursorRoots)
            {
                var sharedReadBuf = root.DescendantNodes()
                    .OfType<VariableDeclaratorSyntax>()
                    .Where(v => string.Equals(v.Identifier.ValueText, "_readBodyBuffer", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(sharedReadBuf);
            }

            var corsMethods = B1dTcFindMethods(cursorRoots, "IsCorsOriginAllowed");
            Assert.NotEmpty(corsMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(corsMethods, "TrimEnd",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && ma.Expression is InvocationExpressionSyntax inner
                        && inner.Expression is MemberAccessExpressionSyntax innerMa
                        && string.Equals(innerMa.Expression.ToString(), "origin", StringComparison.Ordinal)
                        && string.Equals(innerMa.Name.Identifier.ValueText, "Trim", StringComparison.Ordinal));

            var tsReport = B1dTcRunTypeScriptProbe(useStdin: false);
            B1dTcAssertJsonFlag(tsReport, "no_inline_headers", true);
            B1dTcAssertJsonFlag(tsReport, "no_start_spread", true);
            B1dTcAssertJsonFlag(tsReport, "no_end_spread", true);
            B1dTcAssertJsonFlag(tsReport, "no_render_interval", true);

            var pyReport = PythonAstProbeHelpers.B1dRunPythonReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + PythonAstProbeHelpers.B1dBuildPythonFacadeAstHelpers()
                + "smoke_files = resolve_facade_files(root / 'Scripts/smoke/test_core_smoke_scripts.py')\n"
                + "fn_loader = find_unique_func(smoke_files, 'load_smoke_module', require_exported_in_all=True)\n"
                + "fn_p110 = find_unique_func(smoke_files, 'test_phase110_import_does_not_exit_when_ros2_env_helper_is_missing', require_exported_in_all=True)\n"
                + "def has_orig_path(fn):\n"
                + "    return any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'original_path' for t in n.targets) for n in ast.walk(fn))\n"
                + "def has_slice_restore(fn):\n"
                + "    return any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Subscript) and qname(t.value) == 'sys.path' for t in n.targets) for n in ast.walk(fn))\n"
                + "def has_sys_path_listcomp(fn):\n"
                + "    return any(isinstance(n, ast.Assign) and any(qname(t) == 'sys.path' for t in n.targets) and isinstance(n.value, ast.ListComp) for n in ast.walk(fn))\n"
                + "fn_gen = find_unique_func([root / 'Scripts/schema/generate_ros2_msg_schema_catalog.py'], 'generate')\n"
                + "has_direct_write = any(\n"
                + "    isinstance(n, ast.Call) and qname(n.func) == 'output.write_text' for n in ast.walk(fn_gen))\n"
                + "print(json.dumps({\n"
                + "    'loader_clean': not has_orig_path(fn_loader) and not has_slice_restore(fn_loader),\n"
                + "    'p110_clean': not has_orig_path(fn_p110) and not has_sys_path_listcomp(fn_p110),\n"
                + "    'catalog_clean': not has_direct_write,\n"
                + "}))\n");
            Assert.Contains("\"loader_clean\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"p110_clean\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"catalog_clean\": true", pyReport, StringComparison.Ordinal);
        }

        [Fact]
        public void ToolingBuildAndNativeHelperContracts()
        {
            VerifyScriptContractPin();

            var perfProgram = ParseTree("Packages/backends/dev.terun.foxglove/Tests/Performance/Program.cs", null);
            Assert.Contains("GitCommitTimeoutMs", CollectIdentifiers(perfProgram));
            Assert.Contains(perfProgram.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "startedAtUtc"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString().IndexOf("DateTime.UtcNow.ToString", StringComparison.Ordinal) >= 0);

            var dracoNativeLines = File.ReadAllLines(RepoPath("Scripts/native/draco_native/Unity2FoxgloveDracoNative.cpp"));
            Assert.True(dracoNativeLines.Any(l => l.IndexOf("#ifndef _WIN32", StringComparison.Ordinal) >= 0));
            Assert.True(dracoNativeLines.Any(l => l.IndexOf("Windows-only Unity native plugin", StringComparison.Ordinal) >= 0));

            var dracoProbeLines = File.ReadAllLines(RepoPath("Scripts/native/draco_probe/draco_probe_encoder.cpp"));
            Assert.True(dracoProbeLines.Any(l => l.IndexOf("Draco POINT_CLOUD probe encoder helper", StringComparison.Ordinal) >= 0));
            Assert.True(dracoProbeLines.Any(l => l.IndexOf("if (point_count == 0)", StringComparison.Ordinal) >= 0));
            Assert.True(dracoProbeLines.Any(l => l.IndexOf("WriteUint32(0)", StringComparison.Ordinal) >= 0));

            var openH264ProbeLines = File.ReadAllLines(RepoPath("Scripts/native/openh264_probe/openh264_probe_encoder.cpp"));
            Assert.True(openH264ProbeLines.Any(l => l.IndexOf("enum class FrameReadStatus", StringComparison.Ordinal) >= 0));
            Assert.True(openH264ProbeLines.Any(l => l.IndexOf("PartialFrame", StringComparison.Ordinal) >= 0));
            Assert.True(openH264ProbeLines.Any(l => l.IndexOf("--openh264-dll is ignored on non-Windows builds", StringComparison.Ordinal) >= 0));

            var serializerRegistry = ParseTree("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrSerializerRegistry.g.cs", null);
            RequireLiteralPresent(CollectStrings(serializerRegistry), "does not have a deterministic sample factory");

            var catalog = ParseTree("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/FoxgloveRos2MsgSchemaCatalog.cs", null);
            Assert.Contains(catalog.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "BySchemaName.TryGetValue"
                    && inv.ArgumentList.Arguments.Count == 2);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B2BrParseWithPartials(string primaryRelativePath)
        {
            var rootDir = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            var parsedDecomposedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var full = RoslynNegativeContractAssert.ResolveRepositoryFile(file);
                var fileDir = Path.GetDirectoryName(full) ?? string.Empty;
                var stemDecomposedDir = Path.Combine(fileDir, "Decomposed", Path.GetFileNameWithoutExtension(full));
                IReadOnlyList<CompilationUnitSyntax> fileRoots;
                if (Directory.Exists(stemDecomposedDir))
                {
                    parsedDecomposedDirs.Add(stemDecomposedDir);
                    fileRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(file);
                }
                else
                {
                    fileRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file);
                }

                roots.AddRange(fileRoots);

                foreach (var typeName in fileRoots
                    .SelectMany(r => r.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                    .Select(t => t.Identifier.ValueText)
                    .Distinct(StringComparer.Ordinal))
                {
                    var typeDecomposedDir = Path.Combine(fileDir, "Decomposed", typeName);
                    if (Directory.Exists(typeDecomposedDir) && parsedDecomposedDirs.Add(typeDecomposedDir))
                    {
                        foreach (var part in Directory.GetFiles(typeDecomposedDir, "*.cs", SearchOption.AllDirectories)
                            .OrderBy(p => p, StringComparer.Ordinal))
                        {
                            var partRel = Path.GetRelativePath(rootDir, part).Replace('\\', '/');
                            roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(partRel));
                        }
                    }
                }
            }
            return roots;
        }

        private static string B2BrFormatSpan(FileLinePositionSpan span)
        {
            var path = string.IsNullOrEmpty(span.Path) ? "<memory>" : span.Path;
            return path + ":" + (span.StartLinePosition.Line + 1);
        }

        private static void B2BrAssertNoIdentifierNamed(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string exactIdentifier)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && string.Equals(t.ValueText, exactIdentifier, StringComparison.Ordinal));
                Assert.True(hit == default,
                    "Forbidden identifier '" + exactIdentifier + "' found at " + B2BrFormatSpan(hit.GetLocation().GetLineSpan()) + ".");
            }
        }

        private static void B2BrAssertNoStringLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(literalHit == null,
                    "Forbidden string literal containing '" + fragment + "' at "
                    + (literalHit == null ? string.Empty : B2BrFormatSpan(literalHit.GetLocation().GetLineSpan()) + ": " + literalHit));

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(interpHit == null,
                    "Forbidden interpolated string text containing '" + fragment + "' at "
                    + (interpHit == null ? string.Empty : B2BrFormatSpan(interpHit.GetLocation().GetLineSpan()) + ": " + interpHit.TextToken.ValueText));
            }
        }

        private static void B2BrAssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found at "
                    + B2BrFormatSpan(identHit.GetLocation().GetLineSpan()) + ": " + identHit.ValueText);
            }

            B2BrAssertNoStringLiteralContaining(roots, fragment, comparison);
        }

        private static IReadOnlyList<(string RuleId, string Category, string Severity, string Notes)> B2BrLoadAnalyzerReleaseRows(
            string relativePath)
        {
            var rawDoc = MarkdownContractDocument.LoadRepositoryFile(relativePath);
            var normalizedLines = rawDoc.ProseLines
                .Select(line =>
                {
                    var trimmed = line.Trim();
                    return trimmed.IndexOf('|') >= 0 && !trimmed.StartsWith("|", StringComparison.Ordinal)
                        ? "| " + trimmed + " |"
                        : line;
                })
                .ToArray();
            var parsedDoc = MarkdownContractDocument.ParseLines(normalizedLines);
            var rows = new List<(string RuleId, string Category, string Severity, string Notes)>();
            foreach (var row in parsedDoc.TableRows)
            {
                if (row.IsHeader || row.Cells.Count < 4)
                    continue;
                rows.Add((row.Cells[0], row.Cells[1], row.Cells[2], row.Cells[3]));
            }
            return rows;
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseRequiredSourceSetFromRoot(
            string rootDir,
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames)
        {
            var primaryFull = Path.Combine(rootDir, primaryRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(primaryFull))
                throw new FileNotFoundException("Expected source file was not found: " + primaryRelativePath, primaryFull);

            var dir = Path.GetDirectoryName(primaryFull)
                      ?? throw new DirectoryNotFoundException("Missing directory for: " + primaryRelativePath);
            var primaryName = Path.GetFileName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            var expectedNames = new HashSet<string>(StringComparer.Ordinal) { primaryName };
            if (expectedSiblingFileNames != null)
            {
                foreach (var sibling in expectedSiblingFileNames)
                    expectedNames.Add(sibling);
            }

            var missingExpected = expectedNames
                .Where(n => !File.Exists(Path.Combine(dir, n)))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var actualStemSiblings = Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetFileName(p))
                .Append(primaryName)
                .ToHashSet(StringComparer.Ordinal);
            var unexpectedStemSiblings = actualStemSiblings
                .Except(expectedNames)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            if (missingExpected.Length > 0 || unexpectedStemSiblings.Length > 0)
            {
                throw new InvalidDataException(
                    "Partial source set mismatch for " + primaryRelativePath
                    + ". Missing: " + string.Join(", ", missingExpected)
                    + "; unexpected: " + string.Join(", ", unexpectedStemSiblings));
            }

            var roots = new List<CompilationUnitSyntax>();
            var primaryRoots = RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, primaryRelativePath);
            roots.AddRange(primaryRoots);

            var primaryPartialTypes = primaryRoots
                .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .Where(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)))
                .Select(t => B3R2GetQualifiedTypeKey(t))
                .ToHashSet(StringComparer.Ordinal);

            var dirRel = Path.GetRelativePath(rootDir, dir).Replace('\\', '/');
            foreach (var siblingName in expectedNames.Where(n => !string.Equals(n, primaryName, StringComparison.Ordinal))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                var siblingRel = string.IsNullOrEmpty(dirRel) || dirRel == "."
                    ? siblingName
                    : dirRel + "/" + siblingName;
                roots.AddRange(RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, siblingRel));
            }

            if (primaryPartialTypes.Count > 0)
            {
                foreach (var otherFile in Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var fileName = Path.GetFileName(otherFile);
                    if (expectedNames.Contains(fileName))
                        continue;

                    var otherRoots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(File.ReadAllText(otherFile), fileName);
                    var unexpectedPartial = otherRoots
                        .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                        .FirstOrDefault(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))
                                             && primaryPartialTypes.Contains(B3R2GetQualifiedTypeKey(t)));
                    if (unexpectedPartial != null)
                    {
                        throw new InvalidDataException(
                            "Unexpected partial declaration of '" + B3R2GetQualifiedTypeKey(unexpectedPartial)
                            + "' found in unlisted file '" + fileName + "' alongside " + primaryRelativePath + ".");
                    }
                }
            }

            return roots;
        }

        private static string B3R2GetQualifiedTypeKey(TypeDeclarationSyntax typeDecl)
        {
            var typeParts = typeDecl.AncestorsAndSelf()
                .OfType<TypeDeclarationSyntax>()
                .Reverse()
                .Select(t => t.Identifier.ValueText + (t.Arity > 0 ? "`" + t.Arity : string.Empty));
            var nsParts = typeDecl.Ancestors()
                .OfType<BaseNamespaceDeclarationSyntax>()
                .Reverse()
                .Select(ns => ns.Name.ToString());
            var nsPrefix = string.Join(".", nsParts);
            var typeChain = string.Join("+", typeParts);
            return string.IsNullOrEmpty(nsPrefix) ? typeChain : nsPrefix + "." + typeChain;
        }

        private static void B3R2AssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var directiveTokenHit = root.DescendantNodes(descendIntoTrivia: true)
                    .OfType<DirectiveTriviaSyntax>()
                    .SelectMany(d => d.DescendantTokens())
                    .FirstOrDefault(t => (t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken))
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(directiveTokenHit == default,
                    "Forbidden preprocessor directive token containing '" + fragment + "' found: " + directiveTokenHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private const string CursorEndpointPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs";

        private static void B1dTcAssertJsonFlag(string jsonReport, string propertyName, bool expected)
        {
            using var document = JsonDocument.Parse(jsonReport);
            Assert.True(
                document.RootElement.TryGetProperty(propertyName, out var value),
                $"Expected JSON property '{propertyName}' in report: {jsonReport}");
            Assert.Equal(expected, value.GetBoolean());
        }

        private static string B1dTcRunTypeScriptProbe(bool useStdin, string stdinText = null)
        {
            if (TypeScriptAstProbeHelpers.B1dTcTryLocateTypeScriptRuntime(out var nodeExe, out var tsModulePath))
                return TypeScriptAstProbeHelpers.B1dTcRunNodeTypeScriptAstProbe(nodeExe, tsModulePath, useStdin, stdinText);
            return PythonAstProbeHelpers.B1dRunPythonReport(B1dTcBuildTypeScriptProbeScript(useStdin), stdinText: stdinText);
        }

        private static string B1dTcBuildTypeScriptProbeScript(bool useStdin)
        {
            var sourceExpr = useStdin
                ? "src = sys.stdin.read().replace('\\r\\n', '\\n')\n"
                : "root = pathlib.Path(sys.argv[1])\n"
                  + "src = '\\n'.join(p.read_text(encoding='utf-8').replace('\\r\\n', '\\n') for p in sorted((root / 'Tools/foxglove-extensions/unity-cursor-bridge/src').rglob('*.ts')))\n";

            return "import json, pathlib, sys\n"
                + sourceExpr
                + "REGEX_PRECEDING_KW = {'return', 'case', 'throw', 'typeof', 'void', 'delete', 'in', 'instanceof', 'of', 'new', 'yield', 'await', 'else', 'do'}\n"
                + "CONTROL_KW = {'if', 'while', 'for', 'with'}\n"
                + "def tokenize_ts(s):\n"
                + "    toks, i, n = [], 0, len(s)\n"
                + "    brace_depth = 0\n"
                + "    tpl_depths = []\n"
                + "    paren_stack = []\n"
                + "    slash_mode = 'regex'\n"
                + "    def read_tpl_chunk(idx):\n"
                + "        buf = []\n"
                + "        while idx < n:\n"
                + "            ch = s[idx]\n"
                + "            if ch == '\\\\':\n"
                + "                if idx + 1 >= n: raise ValueError('unterminated template escape')\n"
                + "                buf.append(s[idx:idx+2]); idx += 2; continue\n"
                + "            if ch == '`':\n"
                + "                toks.append(('str', ''.join(buf)))\n"
                + "                return idx + 1, False\n"
                + "            if ch == '$' and idx + 1 < n and s[idx + 1] == '{':\n"
                + "                toks.append(('str', ''.join(buf)))\n"
                + "                return idx + 2, True\n"
                + "            buf.append(ch); idx += 1\n"
                + "        raise ValueError('unterminated template literal')\n"
                + "    while i < n:\n"
                + "        c = s[i]\n"
                + "        nxt = s[i+1] if i+1 < n else ''\n"
                + "        if c.isspace(): i += 1; continue\n"
                + "        if c == '/' and nxt == '/':\n"
                + "            i += 2\n"
                + "            while i < n and s[i] != '\\n': i += 1\n"
                + "            continue\n"
                + "        if c == '/' and nxt == '*':\n"
                + "            end = s.find('*/', i + 2)\n"
                + "            if end < 0: raise ValueError('unterminated block comment')\n"
                + "            i = end + 2; continue\n"
                + "        if c in ('\"', \"'\"):\n"
                + "            q = c; i += 1; buf = []\n"
                + "            while i < n and s[i] != q:\n"
                + "                if s[i] == '\\n': raise ValueError('unterminated string literal')\n"
                + "                if s[i] == '\\\\':\n"
                + "                    if i + 1 >= n: raise ValueError('unterminated string escape')\n"
                + "                    buf.append(s[i+1]); i += 2\n"
                + "                else:\n"
                + "                    buf.append(s[i]); i += 1\n"
                + "            if i >= n: raise ValueError('unterminated string literal')\n"
                + "            toks.append(('str', ''.join(buf))); i += 1; slash_mode = 'div'; continue\n"
                + "        if c == '`':\n"
                + "            i, opened_expr = read_tpl_chunk(i + 1)\n"
                + "            if opened_expr:\n"
                + "                tpl_depths.append(brace_depth)\n"
                + "                brace_depth += 1\n"
                + "                slash_mode = 'regex'\n"
                + "            else:\n"
                + "                slash_mode = 'div'\n"
                + "            continue\n"
                + "        if c == '/':\n"
                + "            if slash_mode == 'ambiguous':\n"
                + "                raise ValueError('ambiguous slash after ' + str(toks[-1] if toks else None))\n"
                + "            if slash_mode == 'regex':\n"
                + "                i += 1; in_cls = False; closed = False\n"
                + "                while i < n:\n"
                + "                    rc = s[i]\n"
                + "                    if rc == '\\n': raise ValueError('unterminated regex literal')\n"
                + "                    if rc == '\\\\':\n"
                + "                        if i + 1 >= n: raise ValueError('unterminated regex escape')\n"
                + "                        i += 2; continue\n"
                + "                    if rc == '[': in_cls = True; i += 1; continue\n"
                + "                    if rc == ']': in_cls = False; i += 1; continue\n"
                + "                    if rc == '/' and not in_cls:\n"
                + "                        i += 1; closed = True; break\n"
                + "                    i += 1\n"
                + "                if not closed: raise ValueError('unterminated regex literal')\n"
                + "                while i < n and (s[i].isalpha() or s[i] == '_'): i += 1\n"
                + "                toks.append(('regex', '/.../')); slash_mode = 'div'; continue\n"
                + "            if nxt == '=':\n"
                + "                toks.append(('op', '/=')); i += 2; slash_mode = 'regex'; continue\n"
                + "            toks.append(('punct', '/')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if (c == '+' and nxt == '+') or (c == '-' and nxt == '-'):\n"
                + "            toks.append(('op', c + nxt)); i += 2; continue\n"
                + "        if c == '!' and s[i:i+3] == '!==':\n"
                + "            toks.append(('op', '!==')); i += 3; slash_mode = 'regex'; continue\n"
                + "        if c == '!' and nxt == '=':\n"
                + "            toks.append(('op', '!=')); i += 2; slash_mode = 'regex'; continue\n"
                + "        if c == '!':\n"
                + "            toks.append(('punct', '!')); i += 1; continue\n"
                + "        if c == '?' and nxt == '.':\n"
                + "            toks.append(('op', '?.')); i += 2; slash_mode = 'regex'; continue\n"
                + "        if c == '.' and s[i:i+3] == '...':\n"
                + "            toks.append(('op', '...')); i += 3; slash_mode = 'regex'; continue\n"
                + "        if c == '=' and nxt == '>':\n"
                + "            toks.append(('op', '=>')); i += 2; slash_mode = 'regex'; continue\n"
                + "        if c == '>' and nxt == '=':\n"
                + "            toks.append(('op', '>=')); i += 2; slash_mode = 'regex'; continue\n"
                + "        if c.isalpha() or c in ('_', '$'):\n"
                + "            st = i; i += 1\n"
                + "            while i < n and (s[i].isalnum() or s[i] in ('_', '$')): i += 1\n"
                + "            w = s[st:i]\n"
                + "            prev_is_dot = bool(toks) and toks[-1] in (('punct', '.'), ('op', '?.'))\n"
                + "            toks.append(('ident', w))\n"
                + "            slash_mode = 'regex' if ((not prev_is_dot) and (w in REGEX_PRECEDING_KW)) else 'div'\n"
                + "            continue\n"
                + "        if c.isdigit():\n"
                + "            st = i; i += 1\n"
                + "            while i < n and (s[i].isalnum() or s[i] in ('_', '.')):\n"
                + "                if s[i] in ('e', 'E') and i + 1 < n and s[i+1] in ('+', '-'):\n"
                + "                    i += 2; continue\n"
                + "                i += 1\n"
                + "            toks.append(('num', s[st:i])); slash_mode = 'div'; continue\n"
                + "        if c == '{':\n"
                + "            brace_depth += 1; toks.append(('punct', '{')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if c == '}':\n"
                + "            if tpl_depths and brace_depth - 1 == tpl_depths[-1]:\n"
                + "                tpl_depths.pop(); brace_depth -= 1\n"
                + "                i, opened_expr = read_tpl_chunk(i + 1)\n"
                + "                if opened_expr:\n"
                + "                    tpl_depths.append(brace_depth); brace_depth += 1; slash_mode = 'regex'\n"
                + "                else:\n"
                + "                    slash_mode = 'div'\n"
                + "                continue\n"
                + "            brace_depth -= 1; toks.append(('punct', '}')); i += 1; slash_mode = 'ambiguous'; continue\n"
                + "        if c == '>':\n"
                + "            toks.append(('punct', '>')); i += 1; slash_mode = 'ambiguous'; continue\n"
                + "        if c == '(':\n"
                + "            prev = toks[-1] if toks else ('', '')\n"
                + "            paren_stack.append(prev[0] == 'ident' and prev[1] in CONTROL_KW)\n"
                + "            toks.append(('punct', '(')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if c == ')':\n"
                + "            is_ctrl = paren_stack.pop() if paren_stack else False\n"
                + "            toks.append(('punct', ')')); i += 1; slash_mode = 'regex' if is_ctrl else 'div'; continue\n"
                + "        if c == ']':\n"
                + "            toks.append(('punct', ']')); i += 1; slash_mode = 'div'; continue\n"
                + "        toks.append(('punct', c)); i += 1; slash_mode = 'regex'\n"
                + "    if tpl_depths: raise ValueError('unterminated template interpolation')\n"
                + "    return toks\n"
                + "def match_balanced(toks, open_idx, op, cl):\n"
                + "    if open_idx >= len(toks) or toks[open_idx] != ('punct', op):\n"
                + "        raise ValueError('expected ' + op)\n"
                + "    depth, j = 0, open_idx\n"
                + "    while j < len(toks):\n"
                + "        if toks[j] == ('punct', op): depth += 1\n"
                + "        elif toks[j] == ('punct', cl):\n"
                + "            depth -= 1\n"
                + "            if depth == 0: return j\n"
                + "        j += 1\n"
                + "    raise ValueError('unterminated ' + op + cl)\n"
                + "def extract_unique_function_body(toks, sig):\n"
                + "    matches = []\n"
                + "    m = len(sig)\n"
                + "    for idx in range(len(toks) - m):\n"
                + "        if toks[idx:idx+m] == sig and toks[idx+m] == ('punct', '('):\n"
                + "            end_p = match_balanced(toks, idx + m, '(', ')')\n"
                + "            k = end_p + 1\n"
                + "            expect_type = False\n"
                + "            body = None\n"
                + "            while k < len(toks):\n"
                + "                tk = toks[k]\n"
                + "                if tk == ('punct', '{'):\n"
                + "                    end_b = match_balanced(toks, k, '{', '}')\n"
                + "                    if not expect_type:\n"
                + "                        body = toks[k:end_b+1]; break\n"
                + "                    k = end_b + 1; expect_type = False; continue\n"
                + "                if tk == ('punct', '<'):\n"
                + "                    k = match_balanced(toks, k, '<', '>') + 1; expect_type = False; continue\n"
                + "                if tk == ('punct', '('):\n"
                + "                    k = match_balanced(toks, k, '(', ')') + 1; expect_type = False; continue\n"
                + "                if tk in (('punct', ':'), ('punct', '&'), ('punct', '|')):\n"
                + "                    expect_type = True; k += 1; continue\n"
                + "                if tk == ('punct', ';'): break\n"
                + "                expect_type = False; k += 1\n"
                + "            if body is None: raise ValueError('missing body for ' + str(sig))\n"
                + "            matches.append(body)\n"
                + "    if len(matches) != 1: raise ValueError(f'expected unique {sig}, found {len(matches)}')\n"
                + "    return matches[0]\n"
                + "def extract_unique_on_render_body(toks):\n"
                + "    sig = [('ident', 'context'), ('punct', '.'), ('ident', 'onRender'), ('punct', '='), ('punct', '(')]\n"
                + "    matches = []\n"
                + "    for idx in range(len(toks) - len(sig)):\n"
                + "        if toks[idx:idx+len(sig)] == sig:\n"
                + "            end_p = match_balanced(toks, idx + len(sig) - 1, '(', ')')\n"
                + "            k = end_p + 1\n"
                + "            if k < len(toks) and toks[k] == ('op', '=>') and k + 1 < len(toks) and toks[k + 1] == ('punct', '{'):\n"
                + "                end_b = match_balanced(toks, k + 1, '{', '}')\n"
                + "                matches.append(toks[k+1:end_b+1])\n"
                + "            else:\n"
                + "                raise ValueError('unsupported context.onRender handler form')\n"
                + "    if len(matches) != 1: raise ValueError(f'expected unique context.onRender, found {len(matches)}')\n"
                + "    return matches[0]\n"
                + "def extract_unique_return_obj(fn_toks):\n"
                + "    matches = []\n"
                + "    for idx in range(len(fn_toks) - 1):\n"
                + "        if fn_toks[idx] == ('ident', 'return') and fn_toks[idx + 1] == ('punct', '{'):\n"
                + "            end_b = match_balanced(fn_toks, idx + 1, '{', '}')\n"
                + "            matches.append(fn_toks[idx+1:end_b+1])\n"
                + "    if len(matches) != 1: raise ValueError(f'expected unique return object, found {len(matches)}')\n"
                + "    return matches[0]\n"
                + "def has_inline_headers_alloc(fn_toks):\n"
                + "    for idx in range(len(fn_toks)):\n"
                + "        if fn_toks[idx] == ('ident', 'headers'):\n"
                + "            k = idx + 1\n"
                + "            if k < len(fn_toks) and fn_toks[k] == ('punct', ':'):\n"
                + "                k += 1\n"
                + "                while k < len(fn_toks) and fn_toks[k] not in (('punct', '='), ('punct', ';')):\n"
                + "                    if fn_toks[k] == ('punct', '<'): k = match_balanced(fn_toks, k, '<', '>') + 1\n"
                + "                    else: k += 1\n"
                + "            if k + 1 < len(fn_toks) and fn_toks[k] == ('punct', '=') and fn_toks[k + 1] == ('punct', '{'):\n"
                + "                end_b = match_balanced(fn_toks, k + 1, '{', '}')\n"
                + "                inner = fn_toks[k+2:end_b]\n"
                + "                if inner and inner[-1] == ('punct', ','): inner = inner[:-1]\n"
                + "                if inner == [('str', 'Content-Type'), ('punct', ':'), ('str', 'application/json')]:\n"
                + "                    return True\n"
                + "    return False\n"
                + "def has_seq(toks, seq):\n"
                + "    m = len(seq)\n"
                + "    return any(toks[idx:idx+m] == seq for idx in range(len(toks) - m + 1))\n"
                + "toks = tokenize_ts(src)\n"
                + "send_cursor = extract_unique_function_body(toks, [('ident', 'async'), ('ident', 'function'), ('ident', 'sendCursor')])\n"
                + "follow = extract_unique_function_body(toks, [('ident', 'function'), ('ident', 'buildFollowPayload')])\n"
                + "on_render = extract_unique_on_render_body(toks)\n"
                + "ret_obj = extract_unique_return_obj(follow)\n"
                + "print(json.dumps({\n"
                + "    'no_inline_headers': not has_inline_headers_alloc(send_cursor),\n"
                + "    'no_start_spread': not has_seq(ret_obj, [('op', '...'), ('ident', 'startTime')]),\n"
                + "    'no_end_spread': not has_seq(ret_obj, [('op', '...'), ('ident', 'endTime')]),\n"
                + "    'no_render_interval': not has_seq(on_render, [('ident', 'const'), ('ident', 'minIntervalMs'), ('punct', '='), ('num', '1000'), ('punct', '/'), ('ident', 'state'), ('punct', '.'), ('ident', 'maxHz')]),\n"
                + "}))\n";
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1dTcParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                files.Add(Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/'));
            }
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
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

        private static MethodDeclarationSyntax[] B1dTcFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private const string ScriptTestPath = "Scripts/smoke/ros2/regression_checks/test_schema_and_timeline_script_contracts.py";

        private const string ScriptTestModule = "Scripts.smoke.ros2.regression_checks.test_schema_and_timeline_script_contracts";

        private const string ScriptTestSha256 = "b0f961940903734e1d41524e2a3156cf817eafa6233e76313f10a6f921d4beb9";

        private static void VerifyScriptContractPin()
        {
            var fullPath = RepoPath(ScriptTestPath);
            var normalized = File.ReadAllText(fullPath, Encoding.UTF8).Replace("\r\n", "\n");
            using (var sha = SHA256.Create())
            {
                var digest = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(normalized)))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
                Assert.Equal(ScriptTestSha256, digest);
            }

            var invLines = File.ReadAllLines(RepoPath("Scripts/release/regression_inventory.py"));
            var regLines = File.ReadAllLines(RepoPath("Scripts/release/regression_checks/test_regression_inventory.py"));
            Assert.True(invLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
            Assert.True(regLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
        }

        private static void RequireLiteralPresent(List<string> literals, string needle)
        {
            Assert.True(literals.Any(s => s.IndexOf(needle, StringComparison.Ordinal) >= 0), "Missing literal: " + needle);
        }

        private static HashSet<string> CollectIdentifiers(SyntaxNode root)
            => new HashSet<string>(
                root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText),
                StringComparer.Ordinal);

        private static List<string> CollectStrings(SyntaxNode root)
            => root.DescendantTokens()
                .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(t => t.ValueText)
                .ToList();

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode ParseTree(string relativePath, string[] symbols)
        {
            var fullPath = RepoPath(relativePath);
            var options = symbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }
    }
}
