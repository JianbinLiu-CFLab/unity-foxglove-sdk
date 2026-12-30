// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Lightweight Roslyn guard preventing new source-text assertions in test suites.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using Xunit.Abstractions;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces a narrow, ratchet-down allowlist against direct source-text assertions in
    /// <c>Packages/*/Tests/**/*.cs</c> without requiring external inventory tooling.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class NoSourceTextAssertionsContractTests
    {
        private static readonly CSharpParseOptions ParseOptions = new CSharpParseOptions(
            LanguageVersion.Latest,
            preprocessorSymbols: new[] { "UNITY_EDITOR", "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN" });

        private static readonly string[] DirectFileReadMethods = { "ReadAllText", "ReadAllLines", "ReadLines" };
        private static readonly HashSet<string> DirectFileReadSet = new HashSet<string>(DirectFileReadMethods, StringComparer.Ordinal);
        private static readonly HashSet<string> AllowedHelperReturnTypes = new HashSet<string>(StringComparer.Ordinal)
            { "string", "string[]", "IEnumerable<string>", "IReadOnlyList<string>", "List<string>" };
        private static readonly HashSet<string> StringTransformMethods = new HashSet<string>(StringComparer.Ordinal)
            { "Replace", "Trim", "Substring", "ReplaceLineEndings", "ToLowerInvariant" };
        private static readonly HashSet<string> AssertSecondArgMethods = new HashSet<string>(StringComparer.Ordinal)
            { "Contains", "DoesNotContain", "Matches", "DoesNotMatch", "StartsWith", "EndsWith" };
        private static readonly HashSet<string> RegexFirstArgMethods = new HashSet<string>(StringComparer.Ordinal)
            { "IsMatch", "Match", "Matches" };

        /// <summary>
        /// Ratchet-down allowlist of legacy or justified test files currently matched by the narrow guard.
        /// Counts may only decrease (or entries be removed) unless a justified output-verification reason is documented.
        /// </summary>
        private static readonly IReadOnlyDictionary<string, int> LegacyAllowlist =
            new Dictionary<string, int>(StringComparer.Ordinal)
            {
                // The test runs the manifest writer and checks the file that it wrote.
                { "Packages/backends/dev.terun.foxglove/Tests/Unit/Architecture/SchemaEvidenceManifestWriterContractTests.cs", 6 },
                // CI does not report skipped conformance variants, so a runner that skips too many would stay green.
                { "Packages/backends/dev.terun.foxglove/Tests/Unit/Harness/HandshakeFfmpegDocsAcceptanceConformanceAndBaselineStructuralContractTests.cs", 2 },
                // The native OpenH264 helper needs MSVC and the OpenH264 SDK, and no CI lane compiles it.
                { "Packages/backends/dev.terun.foxglove/Tests/Unit/Harness/PublisherProcessAndAdapterSampleStructuralContractTests.cs", 1 },
                // The test runs the package writer and checks the files that it wrote.
                { "Packages/backends/dev.terun.foxglove/Tests/Unit/Ros2ForUnity/TerunRos2InterfacePackageWriterTests.cs", 1 },
                // The Phase162 setup helper needs Play Mode with the Lyrical Zenoh runtime, and no CI lane has it.
                { "Packages/backends/dev.terun.foxglove/Tests/Unit/SdkRosBoundaryValidation/RosFreeCoreProductionBoundaryTests.cs", 3 },
            };

        private readonly ITestOutputHelper _output;

        /// <summary>Creates the contract test instance with xUnit diagnostic output.</summary>
        public NoSourceTextAssertionsContractTests(ITestOutputHelper output) => _output = output;

        internal sealed class SourceDocument
        {
            public SourceDocument(string relativePath, string text) { RelativePath = relativePath; Text = text; }
            public string RelativePath { get; }
            public string Text { get; }
        }

        internal sealed class ScanResult
        {
            public ScanResult(IReadOnlyDictionary<string, int> countsByFile, IReadOnlyCollection<string> discoveredHelpers, int parsedFilesCount)
            { CountsByFile = countsByFile; DiscoveredHelpers = discoveredHelpers; ParsedFilesCount = parsedFilesCount; }
            public IReadOnlyDictionary<string, int> CountsByFile { get; }
            public IReadOnlyCollection<string> DiscoveredHelpers { get; }
            public int ParsedFilesCount { get; }
        }

        /// <summary>Verifies that no test file adds new source-text assertions and allowlisted counts stay synced.</summary>
        [Fact]
        public void RepositoryHasNoUnapprovedSourceTextAssertions()
        {
            var stopwatch = Stopwatch.StartNew();
            var documents = LoadRepositorySources(LocateRepoRoot());
            var scan = ScanSources(documents);
            var existing = new HashSet<string>(documents.Select(d => d.RelativePath), StringComparer.Ordinal);
            var violations = EvaluateAllowlist(scan.CountsByFile, LegacyAllowlist, existing);
            stopwatch.Stop();

            _output.WriteLine(
                $"NoSourceTextAssertionsContractTests scanned {documents.Count} files (parsed {scan.ParsedFilesCount}), "
                + $"helpers={scan.DiscoveredHelpers.Count}, matchedFiles={scan.CountsByFile.Count}, "
                + $"totalHits={scan.CountsByFile.Values.Sum()}, elapsedMs={stopwatch.ElapsedMilliseconds}");

            Assert.True(violations.Count == 0, "Source-text assertion guard failed:\n" + string.Join("\n", violations));
        }

        [Fact]
        public void UnlistedFileWithSourceTextAssertionFails()
        {
            var docs = new[] { new SourceDocument("Packages/demo/Tests/Unit/NewBadTest.cs",
                "using System.IO; using Xunit; public class NewBadTest { public void Check() { var text = File.ReadAllText(\"Product.cs\"); Assert.Contains(\"secret\", text); } }") };
            var violations = EvaluateAllowlist(ScanSources(docs).CountsByFile, new Dictionary<string, int>(StringComparer.Ordinal),
                new HashSet<string>(docs.Select(d => d.RelativePath), StringComparer.Ordinal));
            Assert.Contains(violations, v => v.Contains("NewBadTest.cs", StringComparison.Ordinal));
        }

        [Fact]
        public void AllowlistedFileWithIncreasedCountFails()
        {
            var docs = new[] { new SourceDocument("Packages/demo/Tests/Unit/ExistingTest.cs",
                "using System.IO; using Xunit; public class ExistingTest { public void Check() { var text = File.ReadAllText(\"Product.cs\"); Assert.Contains(\"one\", text); Assert.Matches(\"two\", text); } }") };
            var allowlist = new Dictionary<string, int>(StringComparer.Ordinal) { { "Packages/demo/Tests/Unit/ExistingTest.cs", 1 } };
            var violations = EvaluateAllowlist(ScanSources(docs).CountsByFile, allowlist,
                new HashSet<string>(docs.Select(d => d.RelativePath), StringComparer.Ordinal));
            Assert.Contains(violations, v => v.Contains("ExistingTest.cs", StringComparison.Ordinal) && v.Contains("2", StringComparison.Ordinal));
        }

        [Fact]
        public void AllowlistedFileWithDecreasedCountOrDeletedFileFails()
        {
            var docs = new[] { new SourceDocument("Packages/demo/Tests/Unit/ImprovedTest.cs",
                "using System.IO; using Xunit; public class ImprovedTest { public void Check() { var text = File.ReadAllText(\"Product.cs\"); Assert.Contains(\"one\", text); } }") };
            var allowlist = new Dictionary<string, int>(StringComparer.Ordinal)
                { { "Packages/demo/Tests/Unit/ImprovedTest.cs", 3 }, { "Packages/demo/Tests/Unit/DeletedTest.cs", 2 } };
            var violations = EvaluateAllowlist(ScanSources(docs).CountsByFile, allowlist,
                new HashSet<string>(docs.Select(d => d.RelativePath), StringComparer.Ordinal));
            Assert.Contains(violations, v => v.Contains("ImprovedTest.cs", StringComparison.Ordinal));
            Assert.Contains(violations, v => v.Contains("DeletedTest.cs", StringComparison.Ordinal));
        }

        [Fact]
        public void ParsedDocumentAssertionsPassWithoutHits()
        {
            var docs = new[] { new SourceDocument("Packages/demo/Tests/Unit/StructuredParserTest.cs",
                "using System.IO; using System.Text.Json; using System.Xml.Linq; using Microsoft.CodeAnalysis.CSharp; using Xunit; "
                + "public class StructuredParserTest { public void Check() { "
                + "var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(\"Product.cs\")); Assert.Contains(\"MyClass\", tree.GetRoot().ToString()); "
                + "var doc = JsonDocument.Parse(File.ReadAllText(\"package.json\")); Assert.Contains(\"name\", doc.RootElement.ToString()); "
                + "var xml = XDocument.Parse(File.ReadAllText(\"Project.csproj\")); Assert.Contains(\"Compile\", xml.ToString()); "
                + "var md = MarkdownContractDocument.Parse(File.ReadAllText(\"README.md\")); Assert.Contains(\"Intro\", md.Headings); } }") };
            Assert.Empty(ScanSources(docs).CountsByFile);
        }

        [Fact]
        public void TwoHopHelperReadIsDetected()
        {
            var docs = new[]
            {
                new SourceDocument("Packages/demo/Tests/Unit/InnerReader.cs",
                    "using System.IO; public static class InnerReader { public static string ReadRaw(string p) => File.ReadAllText(p); public static string[] ReadRawLines(string p) => File.ReadAllLines(p); }"),
                new SourceDocument("Packages/demo/Tests/Unit/OuterReader.cs",
                    "public static class OuterReader { public static string ReadWrapped(string p) => InnerReader.ReadRaw(p); public static string[] ReadWrappedLines(string p) => InnerReader.ReadRawLines(p); }"),
                new SourceDocument("Packages/demo/Tests/Unit/ConsumerTest.cs",
                    "using Xunit; public class ConsumerTest { public void Check() { var t = OuterReader.ReadWrapped(\"Product.cs\"); Assert.Contains(\"forbidden\", t); var lines = OuterReader.ReadWrappedLines(\"Product.cs\"); Assert.Contains(\"line\", lines); } }")
            };
            var scan = ScanSources(docs);
            Assert.True(scan.CountsByFile.TryGetValue("Packages/demo/Tests/Unit/ConsumerTest.cs", out var count));
            Assert.Equal(2, count);
        }

        [Fact]
        public void SameNamedMethodOnDifferentTypeIsNotFlagged()
        {
            var docs = new[]
            {
                new SourceDocument("Packages/demo/Tests/Unit/RealReader.cs",
                    "using System.IO; public static class RealReader { public static string ReadText(string p) => File.ReadAllText(p); }"),
                new SourceDocument("Packages/demo/Tests/Unit/FakeReader.cs",
                    "public static class FakeReader { public static string ReadText(string k) => \"in-memory-\" + k; }"),
                new SourceDocument("Packages/demo/Tests/Unit/UnrelatedTest.cs",
                    "using Xunit; public class UnrelatedTest { private static string ReadText(string k) => \"local-\" + k; public void Check() { var a = FakeReader.ReadText(\"a\"); Assert.Contains(\"in-memory\", a); var b = ReadText(\"b\"); Assert.Contains(\"local\", b); } }")
            };
            Assert.Empty(ScanSources(docs).CountsByFile);
        }

        [Fact]
        public void NestedPackagesAreScannedWithoutDescendingIntoInnerPackageFixturesAndWithoutFlatSdkRoot()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "u2f-nested-source-guard-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(tempRoot, "Scripts", "architecture"));
                File.WriteAllText(Path.Combine(tempRoot, "Scripts", "architecture", "structure_guards.py"), "# guard\n");
                Directory.CreateDirectory(Path.Combine(tempRoot, "Scripts", "package"));
                File.WriteAllText(Path.Combine(tempRoot, "Scripts", "package", "package_catalog.py"), "# catalog\n");

                var backendPkg = Path.Combine(tempRoot, "Packages", "backends", "dev.example.pkg");
                var backendTest = Path.Combine(backendPkg, "Tests", "Unit", "BadBackendTest.cs");
                var runtimePkg = Path.Combine(tempRoot, "Packages", "ros2", "runtimes", "dev.example.pkg");
                var runtimeTest = Path.Combine(runtimePkg, "Tests", "Unit", "BadRuntimeTest.cs");
                var innerFixturePkg = Path.Combine(backendPkg, "Runtime", "Fixtures", "dev.example.inner");
                var innerFixtureTest = Path.Combine(innerFixturePkg, "Tests", "Unit", "InnerFixtureTest.cs");

                foreach (var pkg in new[] { backendPkg, runtimePkg, innerFixturePkg })
                {
                    Directory.CreateDirectory(pkg);
                    File.WriteAllText(Path.Combine(pkg, "package.json"), "{}");
                }

                const string badSource = "using System.IO; using Xunit; public class BadTest { public void Check() { var text = File.ReadAllText(\"Product.cs\"); Assert.Contains(\"token\", text); } }";
                foreach (var testFile in new[] { backendTest, runtimeTest, innerFixtureTest })
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(testFile));
                    File.WriteAllText(testFile, badSource);
                }

                Assert.Equal(Path.GetFullPath(tempRoot), Path.GetFullPath(LocateRepoRoot(Path.GetDirectoryName(backendTest))));

                var docs = LoadRepositorySources(tempRoot);
                var paths = docs.Select(d => d.RelativePath).ToArray();
                Assert.Contains("Packages/backends/dev.example.pkg/Tests/Unit/BadBackendTest.cs", paths);
                Assert.Contains("Packages/ros2/runtimes/dev.example.pkg/Tests/Unit/BadRuntimeTest.cs", paths);
                Assert.DoesNotContain("Packages/backends/dev.example.pkg/Runtime/Fixtures/dev.example.inner/Tests/Unit/InnerFixtureTest.cs", paths);

                var violations = EvaluateAllowlist(
                    ScanSources(docs).CountsByFile,
                    new Dictionary<string, int>(StringComparer.Ordinal),
                    new HashSet<string>(paths, StringComparer.Ordinal));
                Assert.Contains(violations, v => v.Contains("Packages/backends/dev.example.pkg/Tests/Unit/BadBackendTest.cs", StringComparison.Ordinal));
                Assert.Contains(violations, v => v.Contains("Packages/ros2/runtimes/dev.example.pkg/Tests/Unit/BadRuntimeTest.cs", StringComparison.Ordinal));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        internal static ScanResult ScanSources(IReadOnlyList<SourceDocument> documents)
        {
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 4 };
            var parseCache = new ConcurrentDictionary<string, SyntaxNode>(StringComparer.Ordinal);
            SyntaxNode GetRoot(SourceDocument doc) =>
                parseCache.GetOrAdd(doc.RelativePath, _ => CSharpSyntaxTree.ParseText(doc.Text, ParseOptions).GetRoot());

            var directReaders = documents.Where(doc => ContainsAnyToken(doc.Text, DirectFileReadMethods)).ToArray();
            Parallel.ForEach(directReaders, parallelOptions, doc => GetRoot(doc));

            var helpers = new HashSet<string>(StringComparer.Ordinal);
            for (var hop = 0; hop < 32; hop++)
            {
                var before = helpers.Count;
                var callTokens = hop == 0 ? null : ExtractHelperCallTokens(helpers);
                var candidates = hop == 0
                    ? directReaders
                    : documents.Where(doc => ContainsAnyToken(doc.Text, callTokens)).ToArray();
                if (hop > 0) Parallel.ForEach(candidates, parallelOptions, doc => GetRoot(doc));

                var discovered = new List<string>();
                foreach (var doc in candidates)
                {
                    foreach (var method in GetRoot(doc).DescendantNodes().OfType<MethodDeclarationSyntax>())
                    {
                        if (!AllowedHelperReturnTypes.Contains(method.ReturnType.ToString())) continue;
                        var key = GetHelperKey(method);
                        if (key == null || helpers.Contains(key)) continue;
                        if (method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                            .Any(inv => hop == 0 ? IsDirectFileRead(inv) : IsHelperInvocation(inv, helpers)))
                            discovered.Add(key);
                    }
                }
                helpers.UnionWith(discovered);
                if (helpers.Count == before) break;
            }

            var helperTokens = ExtractHelperCallTokens(helpers);
            var targetDocs = documents.Where(doc => ContainsAnyToken(doc.Text, DirectFileReadMethods) || ContainsAnyToken(doc.Text, helperTokens)).ToArray();
            Parallel.ForEach(targetDocs, parallelOptions, doc => GetRoot(doc));

            var counts = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
            Parallel.ForEach(targetDocs, parallelOptions, doc =>
            {
                var hits = CountFileHits(GetRoot(doc), helpers);
                if (hits > 0) counts[doc.RelativePath] = hits;
            });

            return new ScanResult(
                new SortedDictionary<string, int>(counts, StringComparer.Ordinal),
                helpers.OrderBy(h => h, StringComparer.Ordinal).ToArray(),
                parseCache.Count);
        }

        internal static IReadOnlyList<string> EvaluateAllowlist(
            IReadOnlyDictionary<string, int> observedCounts,
            IReadOnlyDictionary<string, int> allowlist,
            ISet<string> existingFiles)
        {
            var violations = new List<string>();
            foreach (var pair in observedCounts.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (!allowlist.TryGetValue(pair.Key, out var allowed))
                    violations.Add($"Unlisted file '{pair.Key}' has {pair.Value} source-text assertion hit(s). Replace with behavior or structured parser checks instead of adding new source-text assertions.");
                else if (pair.Value > allowed)
                    violations.Add($"Allowlisted file '{pair.Key}' increased from {allowed} to {pair.Value} source-text assertion hit(s). Remove the newly added source-text assertion(s) and replace with behavior or structured checks.");
            }
            foreach (var pair in allowlist.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                observedCounts.TryGetValue(pair.Key, out var observed);
                var exists = existingFiles.Contains(pair.Key);
                if (!exists || observed == 0)
                    violations.Add($"Allowlisted file '{pair.Key}' has {observed} hit(s) (file exists={exists}, allowlist={pair.Value}). Remove this entry from NoSourceTextAssertionsContractTests.LegacyAllowlist.");
                else if (observed < pair.Value)
                    violations.Add($"Allowlisted file '{pair.Key}' decreased from {pair.Value} to {observed} hit(s). Lower its entry in NoSourceTextAssertionsContractTests.LegacyAllowlist to {observed}.");
            }
            return violations;
        }

        private static int CountFileHits(SyntaxNode root, HashSet<string> helpers)
        {
            var total = 0;
            foreach (var method in root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
            {
                var readVars = new HashSet<string>(StringComparer.Ordinal);
                foreach (var decl in method.DescendantNodes().OfType<VariableDeclaratorSyntax>())
                    if (decl.Initializer != null && IsReadSourceExpression(decl.Initializer.Value, helpers))
                        readVars.Add(decl.Identifier.Text);

                foreach (var invocation in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (!(invocation.Expression is MemberAccessExpressionSyntax access)) continue;
                    var methodName = access.Name.Identifier.Text;
                    var receiver = access.Expression.ToString();
                    var args = invocation.ArgumentList.Arguments;
                    var isAssert = (string.Equals(receiver, "Assert", StringComparison.Ordinal) || string.Equals(receiver, "StringAssert", StringComparison.Ordinal))
                        && AssertSecondArgMethods.Contains(methodName) && args.Count > 1 && IsReadHaystack(args[1].Expression, readVars, helpers);
                    var isRegex = receiver.EndsWith("Regex", StringComparison.Ordinal)
                        && RegexFirstArgMethods.Contains(methodName) && args.Count > 0 && IsReadHaystack(args[0].Expression, readVars, helpers);
                    var isSearch = (string.Equals(methodName, "Contains", StringComparison.Ordinal) || string.Equals(methodName, "IndexOf", StringComparison.Ordinal))
                        && !string.Equals(receiver, "Assert", StringComparison.Ordinal) && IsReadHaystack(access.Expression, readVars, helpers);
                    if (isAssert || isRegex || isSearch) total++;
                }
            }
            return total;
        }

        private static bool IsReadHaystack(ExpressionSyntax expression, HashSet<string> readVars, HashSet<string> helpers) =>
            IsReadSourceExpression(expression, helpers) || (expression is IdentifierNameSyntax id && readVars.Contains(id.Identifier.Text));

        private static bool IsReadSourceExpression(SyntaxNode node, HashSet<string> helpers)
        {
            for (var current = node; current != null;)
            {
                if (current is InvocationExpressionSyntax invocation)
                {
                    if (IsDirectFileRead(invocation) || IsHelperInvocation(invocation, helpers)) return true;
                    if (invocation.Expression is MemberAccessExpressionSyntax access && StringTransformMethods.Contains(access.Name.Identifier.Text))
                    { current = access.Expression; continue; }
                    return false;
                }
                if (current is ParenthesizedExpressionSyntax paren) { current = paren.Expression; continue; }
                return false;
            }
            return false;
        }

        private static bool IsDirectFileRead(InvocationExpressionSyntax invocation) =>
            invocation.Expression is MemberAccessExpressionSyntax access
            && access.Expression.ToString().EndsWith("File", StringComparison.Ordinal)
            && DirectFileReadSet.Contains(access.Name.Identifier.Text);

        private static bool IsHelperInvocation(InvocationExpressionSyntax invocation, HashSet<string> helpers)
        {
            var name = invocation.Expression is MemberAccessExpressionSyntax ma ? ma.Name.Identifier.Text
                : invocation.Expression is IdentifierNameSyntax id ? id.Identifier.Text : string.Empty;
            if (string.IsNullOrEmpty(name)) return false;
            if (invocation.Expression is MemberAccessExpressionSyntax access)
            {
                var receiver = access.Expression.ToString();
                var dot = receiver.LastIndexOf('.');
                return helpers.Contains((dot >= 0 ? receiver.Substring(dot + 1) : receiver) + "." + name);
            }
            foreach (var typeName in GetOuterTypeNames(invocation))
                if (helpers.Contains(typeName + "." + name)) return true;
            return false;
        }

        private static string GetHelperKey(MethodDeclarationSyntax method)
        {
            foreach (var typeName in GetOuterTypeNames(method)) return typeName + "." + method.Identifier.Text;
            return null;
        }

        private static IEnumerable<string> GetOuterTypeNames(SyntaxNode node)
        {
            for (var parent = node.Parent; parent != null; parent = parent.Parent)
                if (parent is TypeDeclarationSyntax typeDeclaration) yield return typeDeclaration.Identifier.Text;
        }

        private static string[] ExtractHelperCallTokens(HashSet<string> helpers)
        {
            var tokens = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in helpers)
            {
                var dot = key.LastIndexOf('.');
                tokens.Add((dot >= 0 ? key.Substring(dot + 1) : key) + "(");
            }
            return tokens.ToArray();
        }

        private static bool ContainsAnyToken(string text, string[] tokens)
        {
            for (var i = 0; i < tokens.Length; i++)
                if (text.IndexOf(tokens[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        private static IReadOnlyList<SourceDocument> LoadRepositorySources(string repoRoot)
        {
            var paths = new List<string>();
            var packageDirs = new List<string>();
            CollectPackageRoots(Path.Combine(repoRoot, "Packages"), packageDirs);
            foreach (var packageDir in packageDirs)
            {
                var testsDir = Path.Combine(packageDir, "Tests");
                if (Directory.Exists(testsDir)) CollectTestSourceFiles(testsDir, paths);
            }
            var documents = new SourceDocument[paths.Count];
            Parallel.For(0, paths.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            {
                var relativePath = Path.GetRelativePath(repoRoot, paths[i]).Replace('\\', '/');
                documents[i] = new SourceDocument(relativePath, File.ReadAllText(paths[i]));
            });
            Array.Sort(documents, (a, b) => StringComparer.Ordinal.Compare(a.RelativePath, b.RelativePath));
            return documents;
        }

        private static void CollectPackageRoots(string directory, List<string> results)
        {
            foreach (var subDir in Directory.EnumerateDirectories(directory).OrderBy(path => path, StringComparer.Ordinal))
            {
                if (File.Exists(Path.Combine(subDir, "package.json")))
                    results.Add(subDir);
                else
                    CollectPackageRoots(subDir, results);
            }
        }

        private static void CollectTestSourceFiles(string directory, List<string> results)
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.TopDirectoryOnly))
                results.Add(file);
            foreach (var subDir in Directory.EnumerateDirectories(directory))
            {
                var name = Path.GetFileName(subDir);
                if (!string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))
                    CollectTestSourceFiles(subDir, results);
            }
        }

        private static string LocateRepoRoot() => LocateRepoRoot(AppContext.BaseDirectory);

        private static string LocateRepoRoot(string startDirectory)
        {
            for (var dir = startDirectory; !string.IsNullOrEmpty(dir); dir = Directory.GetParent(dir)?.FullName)
                if (File.Exists(Path.Combine(dir, "Scripts", "architecture", "structure_guards.py"))
                    && File.Exists(Path.Combine(dir, "Scripts", "package", "package_catalog.py"))
                    && Directory.Exists(Path.Combine(dir, "Packages")))
                    return dir;
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
