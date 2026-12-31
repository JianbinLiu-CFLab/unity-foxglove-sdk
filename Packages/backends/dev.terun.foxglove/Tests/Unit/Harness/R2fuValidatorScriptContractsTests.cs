// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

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
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class R2fuValidatorScriptContractsTests
    {
        [Fact]
        public void Ros2ForUnityRuntimeSelectorAndDistroLifecycleContractsHold()
        {
            var selector = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P44RbPath("Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelectorInspector.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR")).GetCompilationUnitRoot();
            var selectorMethods = selector.DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();
            Assert.Contains(selectorMethods, m => m.Identifier.ValueText == "DrawRestartStatus"
                && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Contains(selectorMethods, m => m.Identifier.ValueText == "SwitchAndResolve"
                && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.Modifiers.Any(SyntaxKind.StaticKeyword));

            var jazzyTrees = P44RbParseWithPartials(
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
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
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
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

        /// <summary>
        /// Verifies Phase 163-30, 163-31, and 163-32 Humble/Jazzy/Lyrical runtime and selector contracts.
        /// </summary>
        [Fact]
        public void R2fuDistroAndSelectorContractsHold()
        {
            var humbleRoots = B1bEdParseAcrossProfiles(HumbleRos2ForUnityPath);
            B1bEdAssertNoStackTraceReference(humbleRoots);

            var selectionRoots = B1bEdParseAcrossProfiles(R2fuSelectionPath);
            B1bEdAssertNoIdentifier(selectionRoots, "IsZenohCapableDistro");
            foreach (var root in selectionRoots)
            {
                var regexUsings = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .Where(u => u.Alias == null
                                && string.Equals(u.Name?.ToString(), "System.Text.RegularExpressions", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(regexUsings);
            }

            var addDepMethods = B1bEdFindMethods(selectionRoots, "AddRuntimePackageDependency");
            Assert.NotEmpty(addDepMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(addDepMethods, "Add",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "lines", StringComparison.Ordinal));

            var capRoots = B1bEdParseAcrossProfiles(R2fuCapabilitiesPath)
                .Concat(B1bEdParseAcrossProfiles(R2fuCapabilityParserPath))
                .ToArray();
            foreach (var root in capRoots)
            {
                var lyricalLiterals = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken)
                                && string.Equals(t.ValueText, "lyrical", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(lyricalLiterals);
            }

            var jazzyRoots = B1bEdParseAcrossProfiles(JazzyRos2ForUnityPath);
            B1bEdAssertNoStackTraceReference(jazzyRoots);
            foreach (var root in jazzyRoots)
            {
                var obsoleteErrors = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken)
                                && t.ValueText.Contains(
                                    "ROS2 version in standalone process environment does not match this runtime package",
                                    StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(obsoleteErrors);
            }

            var lyricalRoots = B1bEdParseAcrossProfiles(LyricalRos2ForUnityPath);
            B1bEdAssertNoStackTraceReference(lyricalRoots);

            var lyricalCtors = lyricalRoots
                .SelectMany(r => r.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
                .Where(c => string.Equals(c.Identifier.ValueText, "ROS2ForUnity", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(lyricalCtors);
            foreach (var ctor in lyricalCtors)
            {
                var windowsIf = ctor.DescendantNodes()
                    .OfType<IfStatementSyntax>()
                    .FirstOrDefault(s => s.Condition is BinaryExpressionSyntax bin
                                         && bin.IsKind(SyntaxKind.EqualsExpression)
                                         && string.Equals(bin.Left.ToString(), "GetOS()", StringComparison.Ordinal)
                                         && string.Equals(bin.Right.ToString(), "Platform.Windows", StringComparison.Ordinal)
                                         && s.Else != null);
                Assert.NotNull(windowsIf);
                var scope = new SyntaxNode[] { windowsIf.Statement };
                RoslynNegativeContractAssert.AssertNoInvocation(scope, "SetStandaloneRosDistro");
                RoslynNegativeContractAssert.AssertNoInvocation(scope, "SetStandalonePrefixPath");
                RoslynNegativeContractAssert.AssertNoInvocation(scope, "SetStandaloneRmwImplementation");
                RoslynNegativeContractAssert.AssertNoInvocation(scope, "SetStandaloneRcutilsConsoleMode");
            }
        }

        [Fact]
        public void JazzyBuilderSafetyAndValidatorContracts()
        {
            var scriptPath = Path.Combine(TestSources.RepoRoot, ProbeTestPath.Replace('/', Path.DirectorySeparatorChar));
            var actualHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(scriptPath))).ToLowerInvariant();
            Assert.Equal(ProbeTestSha256, actualHash);

        }

        private static readonly string P44RbRepoRoot = P44RbFindRepoRoot();

        private static string P44RbPath(string relativePath)
            => Path.Combine(P44RbRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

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

        private const string R2fuSelectionPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs";

        private const string R2fuCapabilitiesPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeCapabilityModel.cs";
        private const string R2fuCapabilityParserPath = "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeCapabilityParser.cs";

        private const string HumbleRos2ForUnityPath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs";

        private const string JazzyRos2ForUnityPath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs";

        private const string LyricalRos2ForUnityPath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs";

        private static void B1bEdAssertNoStackTraceReference(IEnumerable<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                var stackTraceIds = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && t.ValueText.Contains("StackTrace", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(stackTraceIds);

                var stackTraceStrings = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains("StackTrace", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(stackTraceStrings);
            }
        }

        private static void B1bEdAssertNoIdentifier(IEnumerable<SyntaxNode> scopes, string identifier)
        {
            foreach (var scope in scopes)
            {
                var matches = scope.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, identifier, StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(matches);
            }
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

        private static MethodDeclarationSyntax[] B1bEdFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private const string ProbeTestPath = "Scripts/smoke/ros2/regression_checks/test_schema_sample_and_r2fu_builder_contracts.py";

        private const string ProbeTestSha256 = "efde1a2c4b6c8cfd283643206fa74c51d3164d0cfd3743f72a164968ccfe883c";
    }
}
