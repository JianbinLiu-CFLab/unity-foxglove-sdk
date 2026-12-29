// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Enforce test placement (R1), batch-word naming (R2), no forwarding (R3), and CI coverage (R4).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Guards SDK and Bridge unit test placement, batch-word filenames, cross-class test forwarding,
    /// and xUnit project execution in <c>.github/workflows/dotnet-tests.yml</c>.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed partial class TestPlacementContractTests
    {
        private const string SdkUnitRoot = "Packages/dev.unity2foxglove.sdk/Tests/Unit/";
        private const string BridgeUnitRoot = "Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/";
        private const string GuideHint = "See CONTRIBUTING.md (## Testing).";

        private static readonly HashSet<string> SdkNonTestDirectories = new HashSet<string>(StringComparer.Ordinal)
        {
            "Fixtures",
            "TestHelpers",
        };

        private static readonly HashSet<string> SdkAllowedDirectories = new HashSet<string>(StringComparer.Ordinal)
        {
            "Ros2ForUnity",
            "Harness",
            "Architecture",
            "Terun",
            "TerunService",
            "Core",
            "Transport",
            "Certificates",
            "Protocol",
            "Schemas",
            "ComponentMessagePack",
            "Mcap",
            "Replay",
            "Sensors",
            "Profiling",
            "Routing",
            "Components",
            "Manager",
            "Editor",
            "Fixtures",
            "TestHelpers",
        };

        private static readonly HashSet<string> BridgeAllowedDirectories = new HashSet<string>(StringComparer.Ordinal)
        {
            "Protocol",
            "Schemas",
            "Terun",
            "Harness",
            "Runtime",
            "Architecture",
        };

        private static readonly IReadOnlyDictionary<string, int> SdkLegacyCounts =
            new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "Harness", 219 },
                { "Decomposed", 123 },
                { "SdkRosBoundaryValidation", 1 },
                { "(root)", 4 },
            };

        private static readonly IReadOnlyDictionary<string, int> BridgeLegacyCounts =
            new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "Ros2BridgeRuntimeValidation", 43 },
                { "(root)", 2 },
            };

        private static readonly string[] ForbiddenBatchWords =
        {
            "Review",
            "Optimization",
            "Closure",
            "Workstream",
            "StructuralContract",
            "RuntimeValidation",
        };

        private const int LegacyBatchWordCount = 98;

        // Composite conformance vectors executed by name via Scripts/validation/conformance/run_conformance.py.
        private static readonly HashSet<string> AllowedForwardingMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "Phase190ConformanceVectorTests.DeclarationDefaultsVector",
            "Phase190ConformanceVectorTests.DualHostVector",
            "Phase190ConformanceVectorTests.SharedEmitterVector",
            "Phase190ConformanceVectorTests.OutputFanoutVector",
            "Phase190ConformanceVectorTests.InputAdmissionVector",
            "Phase190ConformanceVectorTests.OwnershipVector",
            "Phase190ConformanceVectorTests.LifecycleVector",
            "Phase190ConformanceVectorTests.SchemaReplayVector",
            "Phase190ConformanceVectorTests.AotGeneratedSourceVector",
        };

        private static readonly CSharpParseOptions[] CompileProfiles =
        {
            // default
            new CSharpParseOptions(LanguageVersion.Latest),
            // native
            new CSharpParseOptions(
                LanguageVersion.Latest,
                preprocessorSymbols: new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN" }),
            // manager-production-boundary
            new CSharpParseOptions(
                LanguageVersion.Latest,
                preprocessorSymbols: new[] { "MANAGER_PRODUCTION_BOUNDARY" }),
        };

        /// <summary>Verifies R1: tracked unit test files live in allowed domain directories and legacy counts only shrink.</summary>
        [Fact]
        public void UnitTestsLiveInAllowedDomains()
        {
            var repoRoot = LocateRepoRoot();
            var tracked = ListTrackedFiles(repoRoot, SdkUnitRoot, BridgeUnitRoot)
                .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
                .ToArray();
            var violations = EvaluatePlacement(tracked, SdkLegacyCounts, BridgeLegacyCounts);
            Assert.True(violations.Count == 0, string.Join("\n", violations));
        }

        /// <summary>Verifies R2: unit test filenames do not introduce batch words and the legacy total only shrinks.</summary>
        [Fact]
        public void UnitTestFilenamesAvoidBatchWords()
        {
            var repoRoot = LocateRepoRoot();
            var tracked = ListTrackedFiles(repoRoot, SdkUnitRoot, BridgeUnitRoot)
                .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
                .ToArray();
            var violations = EvaluateBatchWordNames(tracked, LegacyBatchWordCount);
            Assert.True(violations.Count == 0, string.Join("\n", violations));
        }

        /// <summary>Verifies R3: test methods do not forward to another test class's test method.</summary>
        [Fact]
        public void TestMethodsDoNotForwardToOtherTestClasses()
        {
            var repoRoot = LocateRepoRoot();
            var tracked = ListTrackedFiles(repoRoot, SdkUnitRoot, BridgeUnitRoot)
                .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
                .ToArray();
            var documents = tracked
                .Select(path => new KeyValuePair<string, string>(path, File.ReadAllText(Path.Combine(repoRoot, path))))
                .ToArray();
            var violations = EvaluateForwarding(documents, AllowedForwardingMethods);
            Assert.True(violations.Count == 0, string.Join("\n", violations));
        }

        /// <summary>Verifies R4: every tracked csproj with an xUnit PackageReference runs under dotnet test in dotnet-tests.yml.</summary>
        [Fact]
        public void AllXunitProjectsRunInDotnetTestsWorkflow()
        {
            var repoRoot = LocateRepoRoot();
            var projects = ListTrackedFiles(repoRoot, "*.csproj")
                .Where(path => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                .Select(path => new KeyValuePair<string, string>(path, File.ReadAllText(Path.Combine(repoRoot, path))))
                .ToArray();
            var workflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/dotnet-tests.yml");
            var violations = EvaluateWorkflowCoverage(projects, workflow);
            Assert.True(violations.Count == 0, string.Join("\n", violations));
        }

        internal static IReadOnlyList<string> EvaluatePlacement(
            IEnumerable<string> trackedPaths,
            IReadOnlyDictionary<string, int> sdkLegacyCounts,
            IReadOnlyDictionary<string, int> bridgeLegacyCounts)
        {
            var violations = new List<string>();
            var sdkObserved = new Dictionary<string, int>(StringComparer.Ordinal);
            var bridgeObserved = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var rawPath in trackedPaths)
            {
                var path = rawPath.Replace('\\', '/');
                if (!path.EndsWith(".cs", StringComparison.Ordinal))
                    continue;

                if (path.StartsWith(SdkUnitRoot, StringComparison.Ordinal))
                {
                    InspectRootEntry(
                        path,
                        path.Substring(SdkUnitRoot.Length),
                        "SDK",
                        SdkAllowedDirectories,
                        sdkLegacyCounts,
                        sdkObserved,
                        violations);
                }
                else if (path.StartsWith(BridgeUnitRoot, StringComparison.Ordinal))
                {
                    InspectRootEntry(
                        path,
                        path.Substring(BridgeUnitRoot.Length),
                        "Bridge",
                        BridgeAllowedDirectories,
                        bridgeLegacyCounts,
                        bridgeObserved,
                        violations);
                }
            }

            CheckLegacyCounts("SDK", SdkUnitRoot, sdkLegacyCounts, sdkObserved, violations);
            CheckLegacyCounts("Bridge", BridgeUnitRoot, bridgeLegacyCounts, bridgeObserved, violations);
            return violations;
        }

        internal static IReadOnlyList<string> EvaluateBatchWordNames(
            IEnumerable<string> trackedPaths,
            int ceiling)
        {
            var violations = new List<string>();
            var matches = new List<string>();

            foreach (var rawPath in trackedPaths)
            {
                var path = rawPath.Replace('\\', '/');
                if (!path.EndsWith(".cs", StringComparison.Ordinal))
                    continue;

                var fileName = Path.GetFileName(path);
                var word = ForbiddenBatchWords.FirstOrDefault(
                    candidate => fileName.IndexOf(candidate, StringComparison.Ordinal) >= 0);
                if (word != null)
                    matches.Add($"{path} (matched '{word}')");
            }

            if (matches.Count > ceiling)
            {
                violations.Add(
                    $"R2 batch-word filename count increased: actual={matches.Count}, ceiling={ceiling}. "
                    + "Rename new test files after the subject under test (for example, McapReaderTests.cs) "
                    + $"instead of using [{string.Join(", ", ForbiddenBatchWords)}]. {GuideHint}\n  "
                    + string.Join("\n  ", matches.OrderBy(item => item, StringComparer.Ordinal)));
            }
            else if (matches.Count < ceiling)
            {
                violations.Add(
                    $"R2 batch-word filename count decreased: actual={matches.Count}, ceiling={ceiling}. "
                    + $"Lower LegacyBatchWordCount in TestPlacementContractTests.cs in the same PR. {GuideHint}");
            }

            return violations;
        }

        internal static IReadOnlyList<string> EvaluateForwarding(
            IReadOnlyCollection<KeyValuePair<string, string>> documents,
            ISet<string> allowlist)
        {
            var testMethodsByClass = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var parsedByProfile = new List<List<(string Path, string ClassName, string MethodName, MethodDeclarationSyntax Syntax)>>(CompileProfiles.Length);

            foreach (var profile in CompileProfiles)
            {
                var parsedMethods = new List<(string Path, string ClassName, string MethodName, MethodDeclarationSyntax Syntax)>();
                foreach (var document in documents)
                {
                    var tree = CSharpSyntaxTree.ParseText(document.Value, profile, path: document.Key);
                    var root = tree.GetRoot();
                    foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
                    {
                        if (!HasTestAttribute(method))
                            continue;

                        var owningClass = method.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault();
                        if (owningClass == null)
                            continue;

                        var className = owningClass.Identifier.ValueText;
                        var methodName = method.Identifier.ValueText;
                        if (!testMethodsByClass.TryGetValue(className, out var methods))
                        {
                            methods = new HashSet<string>(StringComparer.Ordinal);
                            testMethodsByClass[className] = methods;
                        }

                        methods.Add(methodName);
                        parsedMethods.Add((document.Key, className, methodName, method));
                    }
                }

                parsedByProfile.Add(parsedMethods);
            }

            var seenViolations = new HashSet<string>(StringComparer.Ordinal);
            var violations = new List<string>();
            var allowlistHits = new HashSet<string>(StringComparer.Ordinal);

            foreach (var parsedMethods in parsedByProfile)
            {
                foreach (var entry in parsedMethods)
                {
                    var targets = FindForwardedTestCalls(entry.ClassName, entry.Syntax, testMethodsByClass);
                    if (targets.Count == 0)
                        continue;

                    var callerKey = entry.ClassName + "." + entry.MethodName;
                    if (allowlist.Contains(callerKey))
                    {
                        allowlistHits.Add(callerKey);
                        continue;
                    }

                    var message =
                        $"R3 test forwarding violation in {entry.Path}: {callerKey} calls {string.Join(", ", targets)}. "
                        + "Keep assertions directly in the owning test or move shared setup to a non-test helper under TestHelpers/. "
                        + GuideHint;
                    if (seenViolations.Add(message))
                        violations.Add(message);
                }
            }

            foreach (var stale in allowlist.Except(allowlistHits, StringComparer.Ordinal).OrderBy(item => item, StringComparer.Ordinal))
            {
                violations.Add(
                    $"R3 stale forwarding allowlist entry: {stale} no longer forwards to another test class. "
                    + $"Remove it from AllowedForwardingMethods in TestPlacementContractTests.cs. {GuideHint}");
            }

            return violations;
        }

        internal static IReadOnlyList<string> EvaluateWorkflowCoverage(
            IReadOnlyCollection<KeyValuePair<string, string>> projects,
            GitHubWorkflowModel workflow)
        {
            var dotnetTestCommands = new List<string>();
            foreach (var job in workflow.Jobs.Values)
            {
                if (IsExplicitlyDisabled(job.IfCondition))
                    continue;

                foreach (var step in job.Steps)
                {
                    if (IsExplicitlyDisabled(step.IfCondition) || string.IsNullOrWhiteSpace(step.Run))
                        continue;

                    foreach (var rawLine in step.Run.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var trimmed = rawLine.Trim();
                        if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
                            continue;
                        if (StartsWithDotnetTestCommand(trimmed))
                            dotnetTestCommands.Add(trimmed.Replace('\\', '/'));
                    }
                }
            }

            var violations = new List<string>();
            foreach (var project in projects)
            {
                var normalizedPath = project.Key.Replace('\\', '/');
                if (!ReferencesXunitPackage(project.Value, normalizedPath))
                    continue;

                var covered = dotnetTestCommands.Any(command => CommandReferencesProject(command, normalizedPath));
                if (!covered)
                {
                    violations.Add(
                        $"R4 missing CI execution for xUnit project {normalizedPath}. "
                        + $"Add a 'dotnet test {normalizedPath}' step to .github/workflows/dotnet-tests.yml. {GuideHint}");
                }
            }

            return violations;
        }

        private static void InspectRootEntry(
            string fullPath,
            string relativePath,
            string label,
            HashSet<string> allowedDirectories,
            IReadOnlyDictionary<string, int> legacyCounts,
            Dictionary<string, int> observed,
            List<string> violations)
        {
            var slash = relativePath.IndexOf('/');
            var bucket = slash < 0 ? "(root)" : relativePath.Substring(0, slash);

            if (legacyCounts.ContainsKey(bucket))
            {
                observed[bucket] = observed.TryGetValue(bucket, out var count) ? count + 1 : 1;
                return;
            }

            if (slash >= 0 && allowedDirectories.Contains(bucket))
                return;

            var suggested = allowedDirectories
                .Where(dir => !string.Equals(label, "SDK", StringComparison.Ordinal) || !SdkNonTestDirectories.Contains(dir))
                .OrderBy(item => item, StringComparer.Ordinal);
            var allowed = string.Join(", ", suggested);
            violations.Add(
                $"R1 disallowed {label} unit test location: {fullPath} (bucket '{bucket}'). "
                + $"Place tests under one of: {allowed}. {GuideHint}");
        }

        private static void CheckLegacyCounts(
            string label,
            string rootPrefix,
            IReadOnlyDictionary<string, int> legacyCounts,
            IReadOnlyDictionary<string, int> observed,
            List<string> violations)
        {
            foreach (var entry in legacyCounts.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                var actual = observed.TryGetValue(entry.Key, out var count) ? count : 0;
                if (actual > entry.Value)
                {
                    if (string.Equals(label, "SDK", StringComparison.Ordinal) && string.Equals(entry.Key, "Harness", StringComparison.Ordinal))
                    {
                        violations.Add(
                            $"R1 SDK legacy bucket 'Harness' under {rootPrefix} increased: actual={actual}, ceiling={entry.Value}. "
                            + "Only script, sample-sync, and guard tests belong in Harness/; put product tests in a domain directory. "
                            + "If you intentionally added or split a script, sample-sync, or guard test file in Harness/, "
                            + "update the 'Harness' count in TestPlacementContractTests.cs in the same PR (this cap is removed in Plan 245 T3). "
                            + GuideHint);
                    }
                    else
                    {
                        violations.Add(
                            $"R1 {label} legacy bucket '{entry.Key}' under {rootPrefix} increased: actual={actual}, ceiling={entry.Value}. "
                            + $"Move new tests to a domain directory (for example, Mcap/, Sensors/, Core/). {GuideHint}");
                    }
                }
                else if (actual < entry.Value)
                {
                    violations.Add(
                        $"R1 {label} legacy bucket '{entry.Key}' under {rootPrefix} decreased: actual={actual}, ceiling={entry.Value}. "
                        + $"Lower its ceiling in TestPlacementContractTests.cs in the same PR. {GuideHint}");
                }
            }
        }

        private static bool HasTestAttribute(MethodDeclarationSyntax method)
        {
            foreach (var list in method.AttributeLists)
            {
                foreach (var attribute in list.Attributes)
                {
                    var name = ExtractSimpleName(attribute.Name);
                    if (name.EndsWith("Attribute", StringComparison.Ordinal))
                        name = name.Substring(0, name.Length - "Attribute".Length);
                    if (name.EndsWith("Fact", StringComparison.Ordinal)
                        || name.EndsWith("Theory", StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static List<string> FindForwardedTestCalls(
            string ownerClass,
            MethodDeclarationSyntax method,
            IReadOnlyDictionary<string, HashSet<string>> testMethodsByClass)
        {
            var body = (SyntaxNode)method.Body ?? method.ExpressionBody;
            if (body == null)
                return new List<string>();

            var localTypes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var declarator in body.DescendantNodes().OfType<VariableDeclaratorSyntax>())
            {
                if (declarator.Initializer?.Value is ObjectCreationExpressionSyntax creation)
                    localTypes[declarator.Identifier.ValueText] = ExtractSimpleName(creation.Type);
            }

            var hits = new HashSet<string>(StringComparer.Ordinal);
            foreach (var invocation in body.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (!(invocation.Expression is MemberAccessExpressionSyntax access))
                    continue;

                string targetClass = null;
                if (access.Expression is ObjectCreationExpressionSyntax inlineCreation)
                    targetClass = ExtractSimpleName(inlineCreation.Type);
                else if (access.Expression is IdentifierNameSyntax localRef
                         && localTypes.TryGetValue(localRef.Identifier.ValueText, out var localType))
                    targetClass = localType;

                if (string.IsNullOrEmpty(targetClass) || string.Equals(targetClass, ownerClass, StringComparison.Ordinal))
                    continue;

                var targetMethod = access.Name.Identifier.ValueText;
                if (testMethodsByClass.TryGetValue(targetClass, out var methods) && methods.Contains(targetMethod))
                    hits.Add(targetClass + "." + targetMethod);
            }

            return hits.OrderBy(item => item, StringComparer.Ordinal).ToList();
        }

        private static string ExtractSimpleName(NameSyntax name)
            => name switch
            {
                IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
                QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
                _ => name.ToString(),
            };

        private static string ExtractSimpleName(TypeSyntax type)
            => type is NameSyntax name ? ExtractSimpleName(name) : type.ToString();

        private static bool ReferencesXunitPackage(string xmlContent, string projectPath)
        {
            XDocument document;
            try
            {
                document = XDocument.Parse(xmlContent);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException($"Failed to parse project XML '{projectPath}': {ex.Message}", ex);
            }

            return document.Descendants()
                .Where(element => string.Equals(element.Name.LocalName, "PackageReference", StringComparison.Ordinal))
                .Any(element => string.Equals(
                    (string)element.Attribute("Include"),
                    "xunit",
                    StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsExplicitlyDisabled(string ifCondition)
        {
            if (string.IsNullOrWhiteSpace(ifCondition))
                return false;

            var trimmed = ifCondition.Trim();
            if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
                return true;

            if (trimmed.StartsWith("${{", StringComparison.Ordinal) && trimmed.EndsWith("}}", StringComparison.Ordinal))
            {
                var inner = trimmed.Substring(3, trimmed.Length - 5).Trim();
                return string.Equals(inner, "false", StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        private static bool StartsWithDotnetTestCommand(string line)
        {
            if (!line.StartsWith("dotnet", StringComparison.Ordinal))
                return false;

            var cursor = "dotnet".Length;
            if (cursor >= line.Length || !char.IsWhiteSpace(line[cursor]))
                return false;

            while (cursor < line.Length && char.IsWhiteSpace(line[cursor]))
                cursor++;

            if (line.Length - cursor < 4 || string.Compare(line, cursor, "test", 0, 4, StringComparison.Ordinal) != 0)
                return false;

            var after = cursor + 4;
            return after == line.Length || char.IsWhiteSpace(line[after]);
        }

        private static bool CommandReferencesProject(string command, string projectPath)
        {
            var index = command.IndexOf(projectPath, StringComparison.OrdinalIgnoreCase);
            while (index >= 0)
            {
                var beforeOk = index == 0 || char.IsWhiteSpace(command[index - 1]) || command[index - 1] == '"' || command[index - 1] == '\'';
                var after = index + projectPath.Length;
                var afterOk = after == command.Length || char.IsWhiteSpace(command[after]) || command[after] == '"' || command[after] == '\'' || command[after] == ';';
                if (beforeOk && afterOk)
                    return true;
                index = command.IndexOf(projectPath, index + 1, StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        private static string LocateRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, ".github", "workflows", "dotnet-tests.yml")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private static IReadOnlyList<string> ListTrackedFiles(string repoRoot, params string[] pathspecs)
        {
            var info = new ProcessStartInfo("git")
            {
                WorkingDirectory = repoRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            info.ArgumentList.Add("ls-files");
            info.ArgumentList.Add("--");
            foreach (var spec in pathspecs)
                info.ArgumentList.Add(spec);

            using var process = Process.Start(info)
                ?? throw new InvalidOperationException("Failed to start git ls-files.");
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"git ls-files failed ({process.ExitCode}): {stderr}");

            return stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Replace('\\', '/'))
                .ToArray();
        }
    }
}
