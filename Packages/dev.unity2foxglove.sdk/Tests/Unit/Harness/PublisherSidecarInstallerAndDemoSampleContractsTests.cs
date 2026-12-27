// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R3 (Publishers, C++ sidecar, OpenH264 installer, R2FU adapter samples, FullDemo, manual acceptance, and experimental OpenH264 probes).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces multi-profile Roslyn AST and C++20-aware lexer contracts replacing
    /// source-text assertions in Phase134_12, Phase134_16, Phase134_19, Phase134_23,
    /// Phase134_24, Phase134_25, and Phase134_26 validations (Wave 233-R3).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class PublisherSidecarInstallerAndDemoSampleContractsTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string R2fuRoot = "Packages/dev.unity2foxglove.ros2forunity";

        /// <summary>
        /// Verifies Phase134_12 transform/scene-cube publishers, Phase134_16 C++ bridge sidecar,
        /// Phase134_19 OpenH264 installer, and Phase134_26 R2FU adapter sample boundaries.
        /// </summary>
        [Fact]
        public void PublisherSidecarOpenH264AndR2fuAdapterSampleContractsHold()
        {
            var transformRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            Assert.NotEmpty(transformRoots);
            foreach (var root in transformRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "ParentFrameId", StringComparison.Ordinal)
                         && string.Equals(a.Right.ToString(), "_parentFrameId", StringComparison.Ordinal));
                R3PsiAssertNoInlineSecondsDivision(root);
            }

            var cubeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            Assert.NotEmpty(cubeRoots);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(cubeRoots, "PublishRos2SceneUpdate");
            foreach (var root in cubeRoots)
                R3PsiAssertNoInlineSecondsDivision(root);

            R3PsiAssertCppSidecarContracts(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp");

            var installerRoots = R3PsiParseWithPartials(
                CoreRoot + "/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                installerRoots,
                "ReadToEnd",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "process.StandardOutput", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoObjectCreation(installerRoots, "WebClient");
            foreach (var root in installerRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<InitializerExpressionSyntax>(),
                    init =>
                    {
                        var lits = init.Expressions
                            .OfType<LiteralExpressionSyntax>()
                            .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                            .Select(l => l.Token.ValueText)
                            .ToArray();
                        for (var i = 0; i + 2 < lits.Length; i++)
                        {
                            if (string.Equals(lits[i], "2026", StringComparison.Ordinal)
                                && string.Equals(lits[i + 1], "2022", StringComparison.Ordinal)
                                && string.Equals(lits[i + 2], "2019", StringComparison.Ordinal))
                            {
                                return true;
                            }
                        }
                        return false;
                    });
            }

            var p110ContextRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Samples~/ROS2 For Unity External Adapter/Phase110Ros2ForUnityContext.cs");
            foreach (var propName in new[] { "IsAvailable", "Status", "StatusMessage" })
            {
                var props = p110ContextRoots
                    .SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                    .Where(p => string.Equals(p.Identifier.ValueText, propName, StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(props);
                RoslynNegativeContractAssert.AssertNoInvocation(props, "TryEnsureReady");
                RoslynNegativeContractAssert.AssertNoInvocation(
                    props,
                    "AddComponent",
                    inv => inv.Expression is GenericNameSyntax gn
                           && gn.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "ROS2UnityComponent", StringComparison.Ordinal))
                           || (inv.Expression is MemberAccessExpressionSyntax ma
                               && ma.Name is GenericNameSyntax mgn
                               && mgn.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "ROS2UnityComponent", StringComparison.Ordinal))));
            }

            var p128SmokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Samples~/RViz2 Standard Visualization Acceptance/Phase128Rviz2TfLaserScanSmoke.cs");
            R3PsiAssertNoTokenOrLiteral(p128SmokeRoots, "runtime.jazzy.win64/runtime/ros2forunity", StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase134_23 FullDemo sample scripts, Phase134_24 manual acceptance scripts,
        /// and Phase134_25 experimental OpenH264 probe boundaries.
        /// </summary>
        [Fact]
        public void FullDemoManualAcceptanceAndExperimentalProbeContractsHold()
        {
            var pkgDemoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pkgDemoRoots, "_resetSvcId");
            foreach (var root in pkgDemoRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                         && a.Left.ToString().EndsWith("Session.OnClientMessage", StringComparison.Ordinal)
                         && string.Equals(a.Right.ToString(), "OnClientMessageReceived", StringComparison.Ordinal));
            }
            R3PsiAssertDemoSetupGuards(pkgDemoRoots, "using Player-tagged fallback object");

            var testLogRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Samples~/FullDemoVisualization/Scripts/TestLog.cs");
            foreach (var root in testLogRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                    f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                         && string.Equals(f.Declaration.Type.ToString(), "Vector3", StringComparison.Ordinal)
                         && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "position", StringComparison.Ordinal)));
            }

            var triggerSmokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Samples~/FullDemoVisualization/Scripts/FoxRunTriggerTelemetrySmoke.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                triggerSmokeRoots,
                "Log",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Debug", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Any(a =>
                           a.Expression is InterpolatedStringExpressionSyntax interp
                           && interp.Contents.FirstOrDefault() is InterpolatedStringTextSyntax txt
                           && txt.TextToken.ValueText.StartsWith("[FoxRunTriggerSmoke]", StringComparison.Ordinal)));

            var p109CtxRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContext.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                p109CtxRoots,
                "CreateNode",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "_ros2Unity", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && string.Equals(lit.Token.ValueText, "unity2foxglove_phase109", StringComparison.Ordinal));

            foreach (var runInBgPath in new[]
            {
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityStringSmoke.cs",
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(runInBgPath);
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(roots, "_previousRunInBackground");
            }

            var p110BatchRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase110StringSmokeBatchAcceptance.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(p110BatchRoots, "GetPrivateField");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(p110BatchRoots, "SetPrivateField");

            var p125ManualRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase125Ros2CdrTypedDecodeAcceptance.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                p125ManualRoots,
                "ToString",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "DateTime.Now", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && string.Equals(lit.Token.ValueText, "yyyyMMdd_HHmmss", StringComparison.Ordinal));

            var assetsDemoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(assetsDemoRoots, "_resetSvcId");
            RoslynNegativeContractAssert.AssertNoInvocation(
                assetsDemoRoots,
                "RegisterService",
                inv => inv.ArgumentList.Arguments.Any(a =>
                    a.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString().EndsWith("ServiceDescriptor", StringComparison.Ordinal)));
            foreach (var root in assetsDemoRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CatchClauseSyntax>(),
                    c => c.Declaration == null && c.Filter == null && c.Block.Statements.Count == 0);
            }
            R3PsiAssertDemoSetupGuards(assetsDemoRoots, "Player-tagged fallback object");

            var probePubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                probePubRoots,
                "WaitAllRequests",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "AsyncGPUReadback", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(probePubRoots, "_cleanupWhenReadbacksDrain");
            RoslynNegativeContractAssert.AssertNoInvocation(
                probePubRoots,
                "EnsureCaptureResources",
                inv => inv.ArgumentList.Arguments.Count == 0);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(probePubRoots, "ComputeY");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(probePubRoots, "GetVerticallyFlippedRgbIndex");
            foreach (var root in probePubRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                           && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                           && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                               SyntaxFactory.AreEquivalent(s, SyntaxFactory.ParseExpression("width * height * 3 / 2")))));
            }

            var probeSidecarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs");
            foreach (var root in probeSidecarRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("Width * Height * 3 / 2")));
            }
        }

        private static void R3PsiAssertDemoSetupGuards(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fallbackMessageFragment)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                roots,
                "GetString",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Encoding.UTF8", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "payload", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                roots,
                "FindGameObjectWithTag",
                inv => inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && string.Equals(lit.Token.ValueText, "Player", StringComparison.Ordinal));
            R3PsiAssertNoTokenOrLiteral(roots, fallbackMessageFragment, StringComparison.Ordinal);
        }

        private static void R3PsiAssertNoInlineSecondsDivision(CompilationUnitSyntax root)
        {
            Assert.DoesNotContain(
                root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.DivideExpression)
                     && string.Equals(b.Left.ToString(), "unixNs", StringComparison.Ordinal)
                     && b.Right is LiteralExpressionSyntax lit
                     && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                     && ((lit.Token.Value is ulong u && u == 1_000_000_000UL)
                         || (lit.Token.Value is long l && l == 1_000_000_000L)));
        }

        private static IReadOnlyList<CompilationUnitSyntax> R3PsiParseWithPartials(string primaryRelativePath)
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

        private static void R3PsiAssertNoTokenOrLiteral(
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

        /// <summary>
        /// Verifies that SceneCube rejects uncalled retired PublishRos2SceneUpdate declarations and that
        /// the C++ sidecar contract scans all manifest-included .inl sections and fails closed on manifest drift.
        /// </summary>
        [Fact]
        public void Phase13412And13416SceneCubeDeclarationAndCppInlManifestContractsCatchMutations()
        {
            var cleanCube = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "public class FoxgloveSceneCubePublisher { private void PublishSceneUpdate() {} }",
                "SyntheticCleanCube.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(cleanCube, "PublishRos2SceneUpdate");

            var badUncalledDecl = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "public class FoxgloveSceneCubePublisher { private void PublishRos2SceneUpdate() {} }",
                "SyntheticBadCubeDecl.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(badUncalledDecl, "PublishRos2SceneUpdate"));

            var tempSrc = Path.Combine(Path.GetTempPath(), "r3psi_cpp_inl_" + Guid.NewGuid().ToString("N"));
            var fragDir = Path.Combine(tempSrc, "unity2foxglove_ros2_bridge");
            Directory.CreateDirectory(fragDir);
            try
            {
                var expectedInls = new[]
                {
                    "SocketAndOptions.inl",
                    "ModelsAndBinding.inl",
                    "FramingAndParsing.inl",
                    "PublisherRuntime.inl",
                    "SessionWriter.inl",
                    "ProtocolDispatchAndMainSupport.inl",
                };
                var facadePath = Path.Combine(tempSrc, "unity2foxglove_ros2_bridge.cpp");
                File.WriteAllText(
                    facadePath,
                    string.Join("\n", expectedInls.Select(n => "#include \"unity2foxglove_ros2_bridge/" + n + "\"")) + "\n");
                foreach (var inl in expectedInls)
                    File.WriteAllText(Path.Combine(fragDir, inl), "void ok_" + Path.GetFileNameWithoutExtension(inl) + "() {}\n");

                R3PsiAssertCppSidecarContractsFromFullPath(facadePath);

                File.WriteAllText(
                    Path.Combine(fragDir, "ModelsAndBinding.inl"),
                    "const char* msg = \"Phase 94 accepts only IPv4 loopback hosts\";\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3PsiAssertCppSidecarContractsFromFullPath(facadePath));

                File.WriteAllText(Path.Combine(fragDir, "ModelsAndBinding.inl"), "void ok_ModelsAndBinding() {}\n");
                File.WriteAllText(
                    Path.Combine(fragDir, "FramingAndParsing.inl"),
                    "const char* err = \"socket read timed out\";\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3PsiAssertCppSidecarContractsFromFullPath(facadePath));

                File.WriteAllText(Path.Combine(fragDir, "FramingAndParsing.inl"), "void ok_FramingAndParsing() {}\n");
                File.WriteAllText(Path.Combine(fragDir, "Unexpected.inl"), "void extra() {}\n");
                Assert.Throws<InvalidDataException>(() => R3PsiAssertCppSidecarContractsFromFullPath(facadePath));
            }
            finally
            {
                if (Directory.Exists(tempSrc))
                    Directory.Delete(tempSrc, recursive: true);
            }
        }

        private static void R3PsiAssertCppSidecarContracts(string relativeCppPath)
        {
            R3PsiAssertCppSidecarContractsFromFullPath(RoslynNegativeContractAssert.ResolveRepositoryFile(relativeCppPath));
        }

        private static void R3PsiAssertCppSidecarContractsFromFullPath(string fullPath)
        {
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing ROS2 bridge sidecar source: " + fullPath, fullPath);

            var dir = Path.GetDirectoryName(fullPath)
                      ?? throw new DirectoryNotFoundException("Missing directory for sidecar facade: " + fullPath);
            var expectedIncludes = new[]
            {
                "unity2foxglove_ros2_bridge/SocketAndOptions.inl",
                "unity2foxglove_ros2_bridge/ModelsAndBinding.inl",
                "unity2foxglove_ros2_bridge/FramingAndParsing.inl",
                "unity2foxglove_ros2_bridge/PublisherRuntime.inl",
                "unity2foxglove_ros2_bridge/SessionWriter.inl",
                "unity2foxglove_ros2_bridge/ProtocolDispatchAndMainSupport.inl",
            };
            var facadeIncludes = File.ReadLines(fullPath)
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("#include \"unity2foxglove_ros2_bridge/", StringComparison.Ordinal)
                               && line.EndsWith(".inl\"", StringComparison.Ordinal))
                .Select(line => line.Substring(10, line.Length - 11))
                .ToArray();
            var fragmentDir = Path.Combine(dir, "unity2foxglove_ros2_bridge");
            if (!Directory.Exists(fragmentDir))
                throw new DirectoryNotFoundException("Missing ROS2 bridge sidecar .inl fragment directory: " + fragmentDir);

            var actualIncludes = Directory.GetFiles(fragmentDir, "*.inl", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetRelativePath(dir, p).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            if (!expectedIncludes.SequenceEqual(facadeIncludes, StringComparer.Ordinal)
                || !actualIncludes.SetEquals(expectedIncludes))
            {
                throw new InvalidDataException(
                    "ROS2 bridge sidecar .inl include manifest mismatch. Missing: "
                    + string.Join(", ", expectedIncludes.Except(actualIncludes).OrderBy(x => x, StringComparer.Ordinal))
                    + "; unexpected: "
                    + string.Join(", ", actualIncludes.Except(expectedIncludes).OrderBy(x => x, StringComparer.Ordinal)));
            }

            var cppFiles = new List<string> { fullPath };
            foreach (var inc in expectedIncludes)
                cppFiles.Add(Path.Combine(dir, inc.Replace('/', Path.DirectorySeparatorChar)));
            foreach (var extra in Directory.GetFiles(dir, "*.cpp", SearchOption.AllDirectories)
                         .Concat(Directory.GetFiles(dir, "*.hpp", SearchOption.AllDirectories))
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!cppFiles.Contains(extra, StringComparer.OrdinalIgnoreCase))
                    cppFiles.Add(extra);
            }

            const string script =
                "import pathlib, sys\n"
                + "def lex_cpp(src):\n"
                + "    out, i, n = [], 0, len(src)\n"
                + "    while i < n:\n"
                + "        c = src[i]\n"
                + "        if c == '/' and i + 1 < n and src[i + 1] == '/':\n"
                + "            j = src.find('\\n', i + 2); i = n if j < 0 else j + 1\n"
                + "        elif c == '/' and i + 1 < n and src[i + 1] == '*':\n"
                + "            j = src.find('*/', i + 2); i = n if j < 0 else j + 2\n"
                + "        elif c == 'R' and i + 1 < n and src[i + 1] == '\"':\n"
                + "            j = src.find('(', i + 2)\n"
                + "            if j < 0: i += 2; continue\n"
                + "            delim = ')' + src[i + 2:j] + '\"'\n"
                + "            k = src.find(delim, j + 1)\n"
                + "            body = src[j + 1:k] if k >= 0 else src[j + 1:]\n"
                + "            out.append(('STR', body)); i = n if k < 0 else k + len(delim)\n"
                + "        elif c == '\"':\n"
                + "            i += 1; buf = []\n"
                + "            while i < n:\n"
                + "                ch = src[i]\n"
                + "                if ch == '\\\\' and i + 1 < n: buf.append(src[i + 1]); i += 2\n"
                + "                elif ch == '\"': i += 1; break\n"
                + "                else: buf.append(ch); i += 1\n"
                + "            out.append(('STR', ''.join(buf)))\n"
                + "        elif c == \"'\":\n"
                + "            if i > 0 and (src[i - 1].isalnum() or src[i - 1] == '_'):\n"
                + "                i += 1\n"
                + "            else:\n"
                + "                i += 1\n"
                + "                while i < n:\n"
                + "                    if src[i] == '\\\\' and i + 1 < n: i += 2\n"
                + "                    elif src[i] == \"'\": i += 1; break\n"
                + "                    else: i += 1\n"
                + "        elif c.isdigit():\n"
                + "            j = i + 1\n"
                + "            while j < n and (src[j].isalnum() or src[j] in ('_', \"'\")): j += 1\n"
                + "            out.append(('NUM', src[i:j])); i = j\n"
                + "        elif c.isalpha() or c == '_':\n"
                + "            j = i + 1\n"
                + "            while j < n and (src[j].isalnum() or src[j] == '_'): j += 1\n"
                + "            out.append(('ID', src[i:j])); i = j\n"
                + "        else:\n"
                + "            if not c.isspace(): out.append(('SYM', c))\n"
                + "            i += 1\n"
                + "    return out\n"
                + "for fp in sys.argv[1:]:\n"
                + "    toks = lex_cpp(pathlib.Path(fp).read_text(encoding='utf-8'))\n"
                + "    for k, v in toks:\n"
                + "        if k == 'STR':\n"
                + "            if 'Phase 94 accepts only IPv4 loopback hosts' in v: sys.exit('FORBIDDEN_PHASE94_MSG:' + fp)\n"
                + "            if 'socket read timed out' in v: sys.exit('FORBIDDEN_SOCKET_TIMEOUT_MSG:' + fp)\n"
                + "    for i in range(len(toks) - 9):\n"
                + "        if toks[i:i+10] == [('ID','BridgeNode'),('ID','bridge'),('SYM','('),('ID','node'),('SYM',','),('ID','options'),('SYM','.'),('ID','payload_format'),('SYM',')'),('SYM',';')]:\n"
                + "            sys.exit('FORBIDDEN_SHARED_BRIDGE_NODE:' + fp)\n"
                + "    for i in range(len(toks) - 5):\n"
                + "        if toks[i:i+6] == [('ID','value'),('SYM','('),('STR','op'),('SYM',','),('STR','publish'),('SYM',')')]:\n"
                + "            sys.exit('FORBIDDEN_DEFAULT_PUBLISH_OP:' + fp)\n";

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
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for C++ lexer probe.");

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
            foreach (var f in cppFiles)
                psi.ArgumentList.Add(f);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "C++ lexer probe timed out.");
                Assert.True(proc.ExitCode == 0, "C++ sidecar violated contract: " + stderr + stdout);
            }
        }
    }
}
