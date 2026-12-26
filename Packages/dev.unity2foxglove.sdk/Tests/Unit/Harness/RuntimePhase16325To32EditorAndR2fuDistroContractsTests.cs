// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1b Roslyn AST, YAML, JSON, Python AST, and registry contracts covering Phase 163-25 through Phase 163-32.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B1b Roslyn AST, workflow YAML, JSON settings, Python AST, and reflection registry contracts
    /// migrated from Phase 163-25 through Phase 163-32 and Phase 163-2 runtime validations.
    /// </summary>
    public sealed class RuntimePhase16325To32EditorAndR2fuDistroContractsTests
    {
        private const string ManagerEditorPath = "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs";
        private const string ManagerEditorMcapPath = "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs";
        private const string ManagerEditorDiagnosticsPath = "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs";
        private const string McapPreflightDrawerPath = "Packages/dev.unity2foxglove.sdk/Editor/Manager/McapReplayPreflightDrawer.cs";
        private const string CameraEditorPath = "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs";
        private const string ZenohPlaySetupPath = "Unity2Foxglove/Assets/Editor/Phase162LocalZenohPlaySetup.cs";
        private const string R2fuSettingsJsonPath = "Unity2Foxglove/ProjectSettings/Unity2FoxgloveRos2ForUnitySettings.json";
        private const string R2fuSelectionPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs";
        private const string R2fuCapabilitiesPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeCapabilityModel.cs";
        private const string R2fuInspectorPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelectorInspector.cs";
        private const string R2fuSetupDrawerPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityManagerSetupDrawer.cs";
        private const string CustomPublisherBindingPath = "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs";
        private const string HumbleRos2ForUnityPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs";
        private const string JazzyRos2ForUnityPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs";
        private const string LyricalRos2ForUnityPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs";
        private const string LyricalValidationPath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/R2fuLyricalRuntimePackageValidation.cs";

        /// <summary>
        /// Verifies Phase 163-25 Manager and Camera Inspector UI isolation and undo contracts.
        /// </summary>
        [Fact]
        public void Phase16325InspectorUiAndUndoContractsHold()
        {
            var managerEditorRoots = B1bEdParseAcrossProfiles(ManagerEditorPath);
            B1bEdAssertNoIdentifier(managerEditorRoots, "_ros2BridgeHealthDrawer");

            var drawerRoots = B1bEdParseAcrossProfiles(McapPreflightDrawerPath);
            RoslynNegativeContractAssert.AssertNoInvocation(drawerRoots, "CompareTo",
                call => call.Expression is MemberAccessExpressionSyntax outer
                        && outer.Expression is MemberAccessExpressionSyntax inner
                        && string.Equals(inner.Name.Identifier.ValueText, "LastWriteTimeUtc", StringComparison.Ordinal));

            var mcapEditorRoots = B1bEdParseAcrossProfiles(ManagerEditorMcapPath);
            var replayAutoPlayMethods = B1bEdFindMethods(mcapEditorRoots, "DrawReplayAutoPlayControl");
            Assert.NotEmpty(replayAutoPlayMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(replayAutoPlayMethods, "RecordObject",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Undo", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(replayAutoPlayMethods, "SetDirty",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "EditorUtility", StringComparison.Ordinal));

            var cameraEditorRoots = B1bEdParseAcrossProfiles(CameraEditorPath);
            foreach (var root in cameraEditorRoots)
            {
                var staticFoldoutFields = root.DescendantNodes()
                    .OfType<FieldDeclarationSyntax>()
                    .Where(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
                    .SelectMany(f => f.Declaration.Variables)
                    .Where(v => string.Equals(v.Identifier.ValueText, "_showAdvancedJpeg", StringComparison.Ordinal)
                                || string.Equals(v.Identifier.ValueText, "_showDiagnostics", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(staticFoldoutFields);
            }
            B1bEdAssertNoIdentifier(cameraEditorRoots, "_showRos2Outputs");
        }

        /// <summary>
        /// Verifies Phase 163-26 Zenoh setup, R2FU settings JSON, CI workflow validators, and diagnostics contracts.
        /// </summary>
        [Fact]
        public void Phase16326EditorSettingsWorkflowAndDiagnosticsContractsHold()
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

            var runCiReport = B1bEdRunPythonAstReport(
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

        /// <summary>
        /// Verifies Phase 163-27 and 163-28 R2FU selector, setup drawer, and custom publisher binding contracts.
        /// </summary>
        [Fact]
        public void Phase16327And16328R2fuSelectionAndBindingContractsHold()
        {
            var selectionRoots = B1bEdParseAcrossProfiles(R2fuSelectionPath);
            RoslynNegativeContractAssert.AssertNoInvocation(selectionRoots, "Join",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && (string.Equals(ma.Expression.ToString(), "string", StringComparison.Ordinal)
                            || string.Equals(ma.Expression.ToString(), "String", StringComparison.Ordinal))
                        && call.ArgumentList.Arguments.Count == 2
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "Environment.NewLine", StringComparison.Ordinal)
                        && string.Equals(call.ArgumentList.Arguments[1].Expression.ToString(), "lines", StringComparison.Ordinal));

            var inspectorRoots = B1bEdParseAcrossProfiles(R2fuInspectorPath);
            var drawRestartMethods = B1bEdFindMethods(inspectorRoots, "DrawRestartStatus");
            Assert.NotEmpty(drawRestartMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(drawRestartMethods, "GetStatus",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "projectDirectory", StringComparison.Ordinal));

            var switchMethods = B1bEdFindMethods(inspectorRoots, "SwitchAndResolve");
            Assert.NotEmpty(switchMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(switchMethods, "HelpBox",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "EditorGUILayout", StringComparison.Ordinal));

            var setupDrawerRoots = B1bEdParseAcrossProfiles(R2fuSetupDrawerPath);
            RoslynNegativeContractAssert.AssertNoInvocation(setupDrawerRoots, "GetType",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && (string.Equals(ma.Expression.ToString(), "Type", StringComparison.Ordinal)
                            || string.Equals(ma.Expression.ToString(), "System.Type", StringComparison.Ordinal)));

            var bindingRoots = B1bEdParseAcrossProfiles(CustomPublisherBindingPath);
            foreach (var root in bindingRoots)
            {
                var nullCoalesce = root.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.CoalesceExpression)
                                && b.Left is IdentifierNameSyntax id
                                && string.Equals(id.Identifier.ValueText, "payload", StringComparison.Ordinal)
                                && b.Right is InvocationExpressionSyntax inv
                                && inv.Expression is MemberAccessExpressionSyntax ma
                                && string.Equals(ma.Expression.ToString(), "Array", StringComparison.Ordinal)
                                && ma.Name is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "Empty", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(nullCoalesce);
            }
        }

        /// <summary>
        /// Verifies Phase 163-30, 163-31, and 163-32 Humble/Jazzy/Lyrical runtime and selector contracts.
        /// </summary>
        [Fact]
        public void Phase16330To32R2fuDistroAndSelectorContractsHold()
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

            var capRoots = B1bEdParseAcrossProfiles(R2fuCapabilitiesPath);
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

            var lyricalValRoots = B1bEdParseAcrossProfiles(LyricalValidationPath);
            foreach (var root in lyricalValRoots)
            {
                var hardcodedParentTraversal = root.DescendantNodes()
                    .OfType<ArgumentListSyntax>()
                    .Where(al => al.Arguments.Count >= 5
                                 && string.Equals(al.Arguments[0].Expression.ToString(), "AppContext.BaseDirectory", StringComparison.Ordinal)
                                 && B1bEdIsDotDotLiteral(al.Arguments[1].Expression)
                                 && B1bEdIsDotDotLiteral(al.Arguments[2].Expression)
                                 && B1bEdIsDotDotLiteral(al.Arguments[3].Expression)
                                 && B1bEdIsDotDotLiteral(al.Arguments[4].Expression))
                    .ToArray();
                Assert.Empty(hardcodedParentTraversal);
            }
        }

        /// <summary>
        /// Verifies PhaseValidationRegistry wiring for Phase 163-25 through Phase 163-32 and Phase 163-2.
        /// </summary>
        [Fact]
        public void Phase16325To32And1632RegistryWiringContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var expected = new[]
            {
                ("--phase163-25", "Phase163_25Validation.Validate", (string)null),
                ("--phase163-26", "Phase163_26Validation.Validate", (string)null),
                ("--phase163-27", "Phase163_27Validation.Validate", (string)null),
                ("--phase163-28", "Phase163_28Validation.Validate", (string)null),
                ("--phase163-2", "Phase163_2Validation.Validate",
                    "Phase 163-2: phase163-2 review regression checks for FoxgloveManager lifecycle contracts"),
                ("--phase163-30", "Phase163_30Validation.Validate", (string)null),
                ("--phase163-31", "Phase163_31Validation.Validate", (string)null),
                ("--phase163-32", "Phase163_32Validation.Validate", (string)null),
            };

            foreach (var item in expected)
            {
                var entry = PhaseRegistryReflectionContract.RequireFlagEntry(entries, item.Item1);
                Assert.Equal("Ci", entry.Kind);
                Assert.Equal(item.Item2, entry.TargetMethodExpression);
                if (item.Item3 != null)
                    Assert.Equal(item.Item3, entry.Description);
            }
        }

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

        private static bool B1bEdIsDotDotLiteral(ExpressionSyntax expr)
        {
            return expr is LiteralExpressionSyntax lit
                   && lit.IsKind(SyntaxKind.StringLiteralExpression)
                   && string.Equals(lit.Token.ValueText, "..", StringComparison.Ordinal);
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

        private static string B1bEdRunPythonAstReport(string script)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(script);
                    psi.ArgumentList.Add(repoRoot);
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                            continue;
                        var stdout = proc.StandardOutput.ReadToEnd();
                        var stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit(30000);
                        if (proc.ExitCode == 0)
                            return stdout.Trim();
                        if (proc.ExitCode == 9009)
                            continue;
                        throw new InvalidOperationException("Python AST probe failed: " + stderr);
                    }
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
            }

            throw new InvalidOperationException("Unable to locate Python interpreter for AST probe.");
        }
    }
}
