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
using System.Text.Json;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class CiWorkflowContractsTests
    {
        /// <summary>
        /// Verifies Phase181 custom ROS2 DTO model neutrality, diagnostic ledger boundaries,
        /// static interface package isolation, typesupport preflight/acceptance constraints,
        /// Python peer script safety, CI workflow wiring, and operational docs.
        /// </summary>
        [Fact]
        public void CustomRos2InterfaceDiagnosticsPreflightAndCiContractsHold()
        {
            var customShapeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Native/Terun/TerunRos2CustomDtoShape.cs");
            foreach (var root in customShapeRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                    f => f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "ImplementsRos2Message", StringComparison.Ordinal)));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                    p => string.Equals(p.Identifier.ValueText, "ImplementsRos2Message", StringComparison.Ordinal));
            }

            var r2fuValidatorRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                R2fuRoot + "/Editor/SourceGenerators/src/Shared/TerunGenerationModelValidator.cs");
            Assert.Contains(r2fuValidatorRoots, r => r.SyntaxTree.FilePath.EndsWith("ValidationRules.cs", StringComparison.Ordinal));
            Assert.Contains(r2fuValidatorRoots, r => r.SyntaxTree.FilePath.EndsWith("ValidationTopology.cs", StringComparison.Ordinal));
            R2CrdAssertNoRetiredR2fuValidatorDiagnostics(r2fuValidatorRoots);

            var coreEmitterRoots = R2CrdParseWithPartials(
                CoreRoot + "/Editor/Shared/FoxgloveSourceEmitter/FoxgloveSourceEmitter.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(coreEmitterRoots, "Ros2InputDispatchEmitter");
            R2CrdAssertNoTokenOrLiteral(coreEmitterRoots, "Ros2InputDispatchEmitter", StringComparison.Ordinal);

            var r2fuUnshipped = MarkdownContractDocument.LoadRepositoryFile(
                R2fuRoot + "/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md");
            Assert.DoesNotContain(R2CrdAllDocLines(r2fuUnshipped), l => l.IndexOf("TERUN", StringComparison.Ordinal) >= 0);
            Assert.DoesNotContain(r2fuUnshipped.InlineCodeTokens, t => t.IndexOf("TERUN", StringComparison.Ordinal) >= 0);

            var coreDiagRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            foreach (var retiredDiag in new[]
            {
                "TERUN402", "TERUN606", "TERUN607", "TERUN608", "TERUN612",
                "TERUN205", "TERUN206", "TERUN214", "TERUN036",
            })
            {
                foreach (var root in coreDiagRoots)
                {
                    Assert.DoesNotContain(
                        root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                        l => string.Equals(l.Token.ValueText, retiredDiag, StringComparison.Ordinal));
                }
            }

            var coreUnshippedLines = R2CrdAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                CoreRoot + "/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md"));
            foreach (var required in new[]
            {
                "TERUN204, TERUN207-TERUN212, TERUN402, TERUN606-TERUN608, and TERUN611-TERUN615 are retired before release with the removed closed transport model and remain permanently reserved.",
                "TERUN205 | Terun | Error | Retired before release;",
                "TERUN206 | Terun | Error | Retired before release;",
                "TERUN214 | Terun | Error | Retired before release;",
                "TERUN036 | Terun | Error | Retired;",
            })
            {
                Assert.Contains(coreUnshippedLines, l => l.IndexOf(required, StringComparison.Ordinal) >= 0);
            }

            var coreShippedLines = R2CrdAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                CoreRoot + "/Editor/SourceGenerators/AnalyzerReleases.Shipped.md"));
            Assert.Contains(coreShippedLines, l => l.IndexOf("TERUN036 | Terun |", StringComparison.Ordinal) >= 0);

            var identityRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Runtime/TerunRos2InterfaceIdentity.cs");
            R2CrdAssertNoRos2NamespaceOrPrefix(identityRoots);

            var rendererRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Native/Terun/TerunRos2InterfacePackageRenderer.cs");
            R2CrdAssertNoTokenOrLiteral(rendererRoots, "Typesupport", StringComparison.Ordinal);

            var writerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Native/Terun/TerunRos2InterfacePackageWriter.cs");
            R2CrdAssertNoRos2NamespaceOrPrefix(writerRoots);

            var preflightRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Native/Terun/TerunRos2InterfacePackagePreflight.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(preflightRoots, "ROS2");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(preflightRoots, "DllImport");
            R2CrdAssertNoQualifiedStaticMember(preflightRoots, "Assembly", "Load");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(preflightRoots, "Ros2ForUnityRuntimeSelection");
            R2CrdAssertNoTokenOrLiteral(preflightRoots, "RMW_IMPLEMENTATION", StringComparison.Ordinal);

            var sgCsproj = StructuredConfigContract.LoadXmlDocument(
                R2fuRoot + "/Editor/SourceGenerators/TerunR2fuSourceGenerator.csproj");
            var sgCompiles = StructuredConfigContract.ExtractMsBuildCompileItems(sgCsproj);
            foreach (var excluded in new[]
            {
                "TerunRos2InterfaceDigest.cs",
                "TerunRos2InterfaceLock.cs",
                "TerunRos2InterfaceJsonWriter.cs",
            })
            {
                Assert.DoesNotContain(sgCompiles, c => c.Include.IndexOf(excluded, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var descWriterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorJsonWriter.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(descWriterRoots, "Unity.FoxgloveSDK.Components");

            var outboundPolicyRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Runtime/Native/Terun/TerunRos2CustomOutboundMappingPolicy.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(outboundPolicyRoots, "terunRos2NativeCopyBudget");
            R2CrdAssertNoTokenOrLiteral(outboundPolicyRoots, "terunRos2NativeCopyBudget", StringComparison.Ordinal);

            var discoveryRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Ros2ForUnityCustomTypesupportDiscovery.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(discoveryRoots, "ROS2");
            R2CrdAssertNoQualifiedStaticMember(discoveryRoots, "Client", "Resolve");
            R2CrdAssertNoQualifiedStaticMember(discoveryRoots, "Assembly", "Load");
            R2CrdAssertNoQualifiedStaticMember(discoveryRoots, "NativeLibrary", "Load");
            R2CrdAssertNoQualifiedStaticMember(discoveryRoots, "Ros2cs", "Init");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(discoveryRoots, "CreateNode");

            var inspectorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/TerunRos2CustomTypesupportInspector.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(inspectorRoots, "PendingAddOnByProject");
            RoslynNegativeContractAssert.AssertNoInvocation(inspectorRoots, "Popup",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R2CrdIsTypeReceiver(ma.Expression, "EditorGUILayout")
                       && inv.ArgumentList.Arguments.Any(a =>
                           a.Expression is LiteralExpressionSyntax lit
                           && lit.IsKind(SyntaxKind.StringLiteralExpression)
                           && string.Equals(lit.Token.ValueText, "Matching Add-On", StringComparison.Ordinal)));
            R2CrdAssertNoQualifiedStaticMember(inspectorRoots, "Client", "Resolve");
            R2CrdAssertNoTokenOrLiteral(inspectorRoots, "packages-lock.json", StringComparison.Ordinal);

            var drawerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Native/TerunR2fuProviderDrawer.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(drawerRoots, "GetGeneratedCustomNativeContracts");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(drawerRoots, "GetGeneratedCustomNativeContracts");

            var acceptanceRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase181TerunCustomRos2InterfaceAcceptance.cs");
            foreach (var root in acceptanceRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                    c => string.Equals(c.Identifier.ValueText, "SampleCustomState", StringComparison.Ordinal)
                         || string.Equals(c.Identifier.ValueText, "SampleNestedState", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoUsingDirective(acceptanceRoots, "ROS2");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(acceptanceRoots, "CreateNode");
            R2CrdAssertNoQualifiedStaticMember(acceptanceRoots, "Ros2cs", "Init");
            R2CrdAssertNoTokenOrLiteral(acceptanceRoots, "TERUN400", StringComparison.Ordinal);

            foreach (var samplePath in new[]
            {
                R2fuRoot + "/Samples~/Terun Custom ROS2 Interface/TerunCustomRos2InterfaceSample.cs",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/Terun Custom ROS2 Interface/TerunCustomRos2InterfaceSample.cs",
            })
            {
                var sampleRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(samplePath);
                R2CrdAssertNoTokenOrLiteral(sampleRoots, "TERUN400", StringComparison.Ordinal);
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(sampleRoots, "_nativeSubscribe");
                R2CrdAssertNoTokenOrLiteral(sampleRoots, "_nativeSubscribe", StringComparison.Ordinal);
            }

            var batchProbeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/Phase181BatchModeCustomRos2InteropProbe.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(batchProbeRoots, "ROS2");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(batchProbeRoots, "CreateNode");

            foreach (var pyPath in new[]
            {
                "Scripts/smoke/ros2/phase181_custom_ros2_peer_protocol.py",
                "Scripts/smoke/ros2/phase181_custom_ros2_peer.py",
                "Scripts/smoke/ros2/phase181_custom_ros2_linux_peer.py",
                "Scripts/smoke/ros2/phase181_custom_ros2_matrix_profiles.py",
            })
            {
                R2CrdAssertPythonNoShellTrueOrOsSystem(pyPath);
            }

            var runCiModules = R2CrdInspectPythonScriptOrPackage("Scripts/release/run_ci.py");
            var runCiLiterals = runCiModules.SelectMany(m => m.AllStringLiterals).ToArray();
            var runCiNames = runCiModules
                .SelectMany(m => m.TopLevelStringConstants.Keys
                    .Concat(m.TopLevelStringLists.Keys)
                    .Concat(m.InvalidatedTopLevelNames))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains(runCiLiterals, s => s.IndexOf("phase181-ros2-regression", StringComparison.Ordinal) >= 0);
            Assert.Contains("PHASE181_ROS2_PEER_REGRESSION", runCiNames);
            Assert.Contains(runCiLiterals, s => s.IndexOf("validate_terun_custom_typesupport_addon.py", StringComparison.Ordinal) >= 0);

            var dotnetWorkflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            Assert.Contains(
                dotnetWorkflow.Jobs.Values.SelectMany(j => j.Steps),
                s => string.Equals(s.Name, "Run Phase181 custom ROS2 acceptance helper regressions", StringComparison.Ordinal));

            var packageWorkflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/package-check.yml");
            Assert.Contains(
                packageWorkflow.Jobs.Values.SelectMany(j => j.Steps),
                s => string.Equals(s.Name, "Validate Phase181 custom ROS2 typesupport add-ons", StringComparison.Ordinal));

            using (var r2fuPkg = StructuredConfigContract.LoadJsonDocument(R2fuRoot + "/package.json"))
            {
                var samples = r2fuPkg.RootElement.GetProperty("samples").EnumerateArray().ToArray();
                Assert.Contains(samples, s =>
                    string.Equals(s.GetProperty("displayName").GetString(), "Terun Custom ROS2 Interface", StringComparison.Ordinal)
                    && string.Equals(s.GetProperty("path").GetString(), "Samples~/Terun Custom ROS2 Interface", StringComparison.Ordinal));
            }

            var sampleReadmeLines = R2CrdAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                R2fuRoot + "/Samples~/Terun Custom ROS2 Interface/README.md"));
            Assert.Contains(sampleReadmeLines, l => l.IndexOf("static interface lock", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(sampleReadmeLines, l => l.IndexOf("Windows-local", StringComparison.Ordinal) >= 0);
            Assert.Contains(sampleReadmeLines, l => l.IndexOf("exactly one matching", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(sampleReadmeLines, l => l.IndexOf("PublishAndSubscribe", StringComparison.Ordinal) >= 0);

            var smokeReadmeLines = R2CrdAllDocLines(MarkdownContractDocument.LoadRepositoryFile("Scripts/smoke/ros2/README.md"));
            foreach (var token in new[]
            {
                "Phase181 Windows-local Editor bring-up",
                "phase181_humble_fastrtps_acceptance.py",
                "phase181_lyrical_zenoh_acceptance.py",
                "FixedRate",
                "Linux",
                "Player",
            })
            {
                Assert.Contains(smokeReadmeLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }
            foreach (var tokenIgnoreCase in new[]
            {
                "exactly one matching add-on",
                "echo-on-apply",
                "same-origin",
                "not individually recorded to MCAP",
            })
            {
                Assert.Contains(smokeReadmeLines, l => l.IndexOf(tokenIgnoreCase, StringComparison.OrdinalIgnoreCase) >= 0);
            }
        }

        /// <summary>
        /// Verifies Phase 163-26 Zenoh setup, R2FU settings JSON, CI workflow validators, and diagnostics contracts.
        /// </summary>
        [Fact]
        public void EditorSettingsWorkflowAndDiagnosticsContractsHold()
        {
            var zenohRoots = B1bEdParseAcrossProfiles(ZenohPlaySetupPath);
            foreach (var root in zenohRoots)
            {
                var nativeEnabledLiterals = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken)
                                && string.Equals(t.ValueText, "_ros2NativeEnabled", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(nativeEnabledLiterals);
            }

            using (var doc = StructuredConfigContract.LoadJsonDocument(R2fuSettingsJsonPath))
            {
                B1bEdAssertJsonHasNoMachineLocalPaths(doc.RootElement);
            }

            var packageWorkflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/package-check.yml");
            var packageRuns = packageWorkflow.Jobs.Values
                .SelectMany(j => j.Steps)
                .Select(s => s.Run ?? string.Empty)
                .ToArray();
            Assert.Contains(packageRuns, r => r.Contains("Scripts/package/validate_unity_package.py", StringComparison.Ordinal));
            Assert.Contains(packageRuns, r => r.Contains("Scripts/package/validate_local_entrypoints.py", StringComparison.Ordinal));

            var dotnetWorkflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            var dotnetRuns = dotnetWorkflow.Jobs.Values
                .SelectMany(j => j.Steps)
                .Select(s => s.Run ?? string.Empty)
                .ToArray();
            Assert.Contains(dotnetRuns, r => r.Contains("Scripts/package/validate_source_generator_dll.py", StringComparison.Ordinal));

            var runCiReport = PackageToolingAstContractsTests.RunPythonAstReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "files = [root / 'Scripts/release/run_ci.py'] + sorted((root / 'Scripts/release/run_ci').glob('*.py'))\n"
                + "lits = set()\n"
                + "for f in files:\n"
                + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Constant) and isinstance(n.value, str):\n"
                + "            lits.add(n.value)\n"
                + "print(json.dumps({\n"
                + "    'has_unity_pkg': 'Scripts/package/validate_unity_package.py' in lits,\n"
                + "    'has_entrypoints': 'Scripts/package/validate_local_entrypoints.py' in lits,\n"
                + "    'has_sg_dll': 'Scripts/package/validate_source_generator_dll.py' in lits,\n"
                + "}))\n");
            Assert.Contains("\"has_unity_pkg\": true", runCiReport, StringComparison.Ordinal);
            Assert.Contains("\"has_entrypoints\": true", runCiReport, StringComparison.Ordinal);
            Assert.Contains("\"has_sg_dll\": true", runCiReport, StringComparison.Ordinal);

            var diagRoots = B1bEdParseAcrossProfiles(ManagerEditorDiagnosticsPath);
            RoslynNegativeContractAssert.AssertNoInvocation(diagRoots, "Format",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && (string.Equals(ma.Expression.ToString(), "string", StringComparison.Ordinal)
                            || string.Equals(ma.Expression.ToString(), "String", StringComparison.Ordinal)
                            || string.Equals(ma.Expression.ToString(), "System.String", StringComparison.Ordinal)));
        }

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private const string R2fuRoot = "Packages/ros2/dev.terun.ros2.native";

        private static void R2CrdAssertNoRetiredR2fuValidatorDiagnostics(IReadOnlyList<CompilationUnitSyntax> validatorRoots)
        {
            foreach (var retiredId in new[]
            {
                "CustomNativeBidirectionalContractDiagnosticId",
                "NativeSubscribeDiagnosticId",
                "NativeEncodingDiagnosticId",
                "NativeSourcePublishDiagnosticId",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(validatorRoots, retiredId);
                R2CrdAssertNoTokenOrLiteral(validatorRoots, retiredId, StringComparison.Ordinal);
            }
        }

        private static void R2CrdAssertNoQualifiedStaticMember(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string simpleTypeName,
            string memberName)
        {
            foreach (var root in roots)
            {
                var staticUsing = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .FirstOrDefault(u => u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
                                         && R2CrdIsTypeReceiver(u.Name, simpleTypeName));
                Assert.Null(staticUsing);
            }

            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, memberName,
                node => node is MemberAccessExpressionSyntax ma
                        && R2CrdIsTypeReceiver(ma.Expression, simpleTypeName));
        }

        private static bool R2CrdIsTypeReceiver(ExpressionSyntax expr, string simpleTypeName)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            string terminal = null;
            if (expr is IdentifierNameSyntax id)
                terminal = id.Identifier.ValueText;
            else if (expr is GenericNameSyntax gen)
                terminal = gen.Identifier.ValueText;
            else if (expr is MemberAccessExpressionSyntax ma)
                terminal = ma.Name.Identifier.ValueText;
            else if (expr is AliasQualifiedNameSyntax aq)
                terminal = aq.Name.Identifier.ValueText;
            else if (expr is QualifiedNameSyntax qn)
                terminal = qn.Right.Identifier.ValueText;

            return string.Equals(terminal, simpleTypeName, StringComparison.Ordinal);
        }

        private static IReadOnlyList<CompilationUnitSyntax> R2CrdParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

        private static void R2CrdAssertNoRos2NamespaceOrPrefix(IEnumerable<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoUsingDirective(roots, "ROS2");
            foreach (var root in roots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<QualifiedNameSyntax>(),
                    q => string.Equals(q.Left.ToString(), "ROS2", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                    ma => string.Equals(ma.Expression.ToString(), "ROS2", StringComparison.Ordinal));
                R2CrdAssertNoTokenOrLiteral(new SyntaxNode[] { root }, "ROS2.", StringComparison.Ordinal);
            }
        }

        private static void R2CrdAssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static IReadOnlyList<string> R2CrdAllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static IReadOnlyList<PythonModuleAstSummary> R2CrdInspectPythonScriptOrPackage(string facadeRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFull = RoslynNegativeContractAssert.ResolveRepositoryFile(facadeRelativePath);
            var results = new List<PythonModuleAstSummary>
            {
                StructuredConfigContract.InspectPythonModule(facadeRelativePath),
            };
            var dir = Path.GetDirectoryName(facadeFull);
            var stem = Path.GetFileNameWithoutExtension(facadeFull);
            var pkgDir = Path.Combine(dir, stem);
            if (Directory.Exists(pkgDir))
            {
                foreach (var child in Directory.GetFiles(pkgDir, "*.py", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, child).Replace('\\', '/');
                    results.Add(StructuredConfigContract.InspectPythonModule(rel));
                }
            }
            return results;
        }

        private static void R2CrdAssertPythonNoShellTrueOrOsSystem(string facadeRelativePath)
        {
            var facadeFull = RoslynNegativeContractAssert.ResolveRepositoryFile(facadeRelativePath);
            var paths = new List<string> { facadeFull };
            var dir = Path.GetDirectoryName(facadeFull);
            var stem = Path.GetFileNameWithoutExtension(facadeFull);
            var pkgDir = Path.Combine(dir, stem);
            if (Directory.Exists(pkgDir))
            {
                paths.AddRange(Directory.GetFiles(pkgDir, "*.py", SearchOption.AllDirectories)
                    .OrderBy(p => p, StringComparer.Ordinal));
            }

            R2CrdAssertPythonFilesNoShellTrueOrOsSystem(paths);
        }

        private static void R2CrdAssertPythonFilesNoShellTrueOrOsSystem(IReadOnlyList<string> paths)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "for fp in sys.argv[1:]:\n"
                + "    tree = ast.parse(pathlib.Path(fp).read_text(encoding='utf-8'), filename=fp)\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Attribute) and isinstance(n.value, ast.Name) and n.value.id == 'os' and n.attr == 'system':\n"
                + "            sys.exit('FORBIDDEN_OS_SYSTEM_ATTR:' + fp)\n"
                + "        if isinstance(n, ast.ImportFrom) and n.module == 'os' and any(a.name == 'system' for a in n.names):\n"
                + "            sys.exit('FORBIDDEN_OS_SYSTEM_IMPORT:' + fp)\n"
                + "        if isinstance(n, ast.Call):\n"
                + "            if isinstance(n.func, ast.Name) and n.func.id == 'getattr' and len(n.args) >= 2:\n"
                + "                if isinstance(n.args[0], ast.Name) and n.args[0].id == 'os' and isinstance(n.args[1], ast.Constant) and n.args[1].value == 'system':\n"
                + "                    sys.exit('FORBIDDEN_OS_SYSTEM_GETATTR:' + fp)\n"
                + "            for kw in n.keywords:\n"
                + "                if kw.arg == 'shell' and isinstance(kw.value, ast.Constant) and kw.value.value is True:\n"
                + "                    sys.exit('FORBIDDEN_SHELL_TRUE:' + fp)\n";

            string pythonExe = null;
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var probe = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    probe.ArgumentList.Add("--version");
                    using (var p = Process.Start(probe))
                    {
                        if (p != null && p.WaitForExit(5000) && p.ExitCode == 0)
                        {
                            pythonExe = candidate;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for AST probe.");

            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            foreach (var p in paths)
                psi.ArgumentList.Add(p);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "Python AST safety probe timed out.");
                Assert.True(proc.ExitCode == 0, "Python script violated shell=True/os.system AST guard: " + stderr + stdout);
            }
        }

        private const string ManagerEditorDiagnosticsPath = "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs";

        private const string ZenohPlaySetupPath = "Unity2Foxglove/Assets/Editor/ManualAcceptance/LocalZenohPlaySetup.cs";

        private const string R2fuSettingsJsonPath = "Unity2Foxglove/ProjectSettings/Unity2FoxgloveRos2ForUnitySettings.json";

        private static void B1bEdAssertJsonHasNoMachineLocalPaths(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        B1bEdAssertStringHasNoMachineLocalPath(prop.Name);
                        B1bEdAssertJsonHasNoMachineLocalPaths(prop.Value);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        B1bEdAssertJsonHasNoMachineLocalPaths(item);
                    break;
                case JsonValueKind.String:
                    B1bEdAssertStringHasNoMachineLocalPath(element.GetString() ?? string.Empty);
                    break;
            }
        }

        private static void B1bEdAssertStringHasNoMachineLocalPath(string value)
        {
            Assert.False(value.Contains("C:\\", StringComparison.OrdinalIgnoreCase),
                "Committed settings must not contain C:\\ path: " + value);
            Assert.False(value.Contains("D:\\", StringComparison.OrdinalIgnoreCase),
                "Committed settings must not contain D:\\ path: " + value);
            Assert.False(value.Contains("/Users/", StringComparison.Ordinal),
                "Committed settings must not contain /Users/ path: " + value);
            Assert.False(value.Contains("/home/", StringComparison.Ordinal),
                "Committed settings must not contain /home/ path: " + value);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1bEdParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in B1bEdCollectSourceSet(relativePath))
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static IReadOnlyList<string> B1bEdCollectSourceSet(string relativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var results = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs").OrderBy(p => p, StringComparer.Ordinal))
                results.Add(Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/'));
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    results.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }
            return results;
        }
    }
}
