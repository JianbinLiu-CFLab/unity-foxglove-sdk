// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1c Roslyn AST, Python AST, and registry contracts covering Phase 164-21..30 and Phase 164-2.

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
    /// Verifies Plan 233-B1c Roslyn AST, Python AST, and reflection registry contracts
    /// migrated from Phase 164-21, 164-22, 164-23, 164-24, 164-25, 164-28, 164-2, and 164-30 runtime validations.
    /// </summary>
    public sealed class RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests
    {
        private const string LogHubPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs";
        private const string TopicMetadataEmitterPath = "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/TopicMetadataEmitter.cs";
        private const string CodeGeneratorPath = "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs";
        private const string PublishDispatchEmitterPath = "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs";
        private const string PlayModeHookPath = "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestPlayModeHook.cs";
        private const string BuildPreprocessPath = "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunBuildPreprocess.cs";
        private const string SchemaInfoWriterPath = "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs";
        private const string ManagerEditorPath = "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs";
        private const string ManagerEditorDiagnosticsPath = "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs";
        private const string R2fuSetupDrawerPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityManagerSetupDrawer.cs";
        private const string PointCloudEditorPath = "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs";
        private const string LifecycleGatePath = "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs";

        /// <summary>
        /// Verifies Phase 164-21 FoxRun hub and Phase 164-22/23 emitter, codegen, and analyzer freshness contracts.
        /// </summary>
        [Fact]
        public void Phase16421To16423HubCodegenAndEmitterContractsHold()
        {
            var hubRoots = B1cCgParseAcrossProfiles(LogHubPath);
            var registerMethods = B1cCgFindMethods(hubRoots, "RegisterSource");
            Assert.NotEmpty(registerMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(registerMethods, "Contains",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Pending", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "source", StringComparison.Ordinal));

            var tryPublishMethods = B1cCgFindMethods(hubRoots, "TryPublishScheduled");
            Assert.NotEmpty(tryPublishMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(tryPublishMethods, "FoxgloveLog_GetTopic",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "source", StringComparison.Ordinal));

            var metaRoots = B1cCgParseAcrossProfiles(TopicMetadataEmitterPath);
            var shaMethods = metaRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Sha256Hex", StringComparison.Ordinal)
                            && m.ParameterList.Parameters.Count == 1
                            && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "string", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(shaMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(shaMethods, "Create",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "SHA256", StringComparison.Ordinal));

            var canonMethods = B1cCgFindMethods(metaRoots, "CanonicalTopicShape");
            Assert.NotEmpty(canonMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(canonMethods, "NormalizeTypeName",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "field.TypeName", StringComparison.Ordinal));

            var genRoots = B1cCgParseAcrossProfiles(CodeGeneratorPath);
            var writeSrcMethods = B1cCgFindMethods(genRoots, "WriteSourceFileIfChanged");
            Assert.NotEmpty(writeSrcMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(writeSrcMethods, "ReadAllBytes",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "File", StringComparison.Ordinal));

            var generateMethods = genRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "GenerateSourceFiles", StringComparison.Ordinal)
                            && m.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                                .Any(v => string.Equals(v.Identifier.ValueText, "byClass", StringComparison.Ordinal)))
                .ToArray();
            Assert.NotEmpty(generateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(generateMethods, "ScanFoxRunMembers");
            RoslynNegativeContractAssert.AssertNoInvocation(generateMethods, "ScanFoxServiceMethods");

            var dispatchRoots = B1cCgParseAcrossProfiles(PublishDispatchEmitterPath);
            var payloadExprMethods = B1cCgFindMethods(dispatchRoots, "PayloadExpr");
            Assert.NotEmpty(payloadExprMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(payloadExprMethods, "Select",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "fields", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(payloadExprMethods, "ToList");
            B1cCgAssertNoIdentifier(payloadExprMethods, "jsonNames");

            var sgReport = B1cCgRunPythonAstReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "files = [root / 'Scripts/package/validate_source_generator_dll.py'] + sorted((root / 'Scripts/package/validate_source_generator_dll').glob('*.py'))\n"
                + "bad = []\n"
                + "def is_read_bytes(node):\n"
                + "    return isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and node.func.attr == 'read_bytes'\n"
                + "for f in files:\n"
                + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Compare) and any(isinstance(op, ast.NotEq) for op in n.ops):\n"
                + "            if is_read_bytes(n.left) or any(is_read_bytes(c) for c in n.comparators):\n"
                + "                bad.append(f'{f.name}:{n.lineno}')\n"
                + "print(json.dumps({'bad_read_bytes_neq': bad}))\n");
            Assert.Contains("\"bad_read_bytes_neq\": []", sgReport, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase 164-24 preprocess/schema-info writers, Phase 164-25 editor caches, and Phase 164-2 gate contracts.
        /// </summary>
        [Fact]
        public void Phase16424And16425And1642PreprocessEditorAndGateContractsHold()
        {
            var hookRoots = B1cCgParseAcrossProfiles(PlayModeHookPath);
            B1cCgAssertNoIdentifier(hookRoots, "ReadExistingText");
            RoslynNegativeContractAssert.AssertNoInvocation(hookRoots, "ReadAllText",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "File", StringComparison.Ordinal));

            var buildRoots = B1cCgParseAcrossProfiles(BuildPreprocessPath);
            var onPreprocessMethods = B1cCgFindMethods(buildRoots, "OnPreprocessBuild");
            Assert.NotEmpty(onPreprocessMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(onPreprocessMethods, "CollectFoxRunTypes");

            foreach (var root in buildRoots)
            {
                var singleParamLinkXml = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "EnsureFoxRunLinkXml", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count == 1)
                    .ToArray();
                Assert.Empty(singleParamLinkXml);
            }

            var writeTextMethods = B1cCgFindMethods(buildRoots, "WriteTextIfChanged");
            Assert.NotEmpty(writeTextMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(writeTextMethods, "ReadAllBytes");

            var schemaInfoRoots = B1cCgParseAcrossProfiles(SchemaInfoWriterPath);
            var writeIfChangedMethods = B1cCgFindMethods(schemaInfoRoots, "WriteIfChanged");
            Assert.NotEmpty(writeIfChangedMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(writeIfChangedMethods, "ReadAllBytes");

            var appendLitMethods = B1cCgFindMethods(schemaInfoRoots, "AppendStringLiteral");
            Assert.NotEmpty(appendLitMethods);
            foreach (var method in appendLitMethods)
            {
                var newStringBuilders = method.DescendantNodes()
                    .OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => string.Equals(o.Type.ToString(), "StringBuilder", StringComparison.Ordinal)
                                || string.Equals(o.Type.ToString(), "System.Text.StringBuilder", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(newStringBuilders);
            }

            var mgrEdRoots = B1cCgParseAcrossProfiles(ManagerEditorPath);
            var compactStatusMethods = B1cCgFindMethods(mgrEdRoots, "DrawCompactStatus");
            Assert.NotEmpty(compactStatusMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(compactStatusMethods, "BuildWebSocketEndpoint");
            RoslynNegativeContractAssert.AssertNoInvocation(compactStatusMethods, "BuildHostedWebSocketUrl");
            RoslynNegativeContractAssert.AssertNoInvocation(compactStatusMethods, "GetTransportStatsSnapshot");

            var mgrDiagRoots = B1cCgParseAcrossProfiles(ManagerEditorDiagnosticsPath);
            var drawHealthMethods = B1cCgFindMethods(mgrDiagRoots, "DrawTransportHealth");
            Assert.NotEmpty(drawHealthMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(drawHealthMethods, "GetTransportStatsSnapshot");

            var setupDrawerRoots = B1cCgParseAcrossProfiles(R2fuSetupDrawerPath);
            RoslynNegativeContractAssert.AssertNoInvocation(setupDrawerRoots, "GetType",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && (string.Equals(ma.Expression.ToString(), "Type", StringComparison.Ordinal)
                            || string.Equals(ma.Expression.ToString(), "System.Type", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoInvocation(setupDrawerRoots, "GetMethod");

            var pcEdRoots = B1cCgParseAcrossProfiles(PointCloudEditorPath);
            B1cCgAssertNoIdentifierOrString(pcEdRoots, "_ros2BridgeOutput");

            var gateRoots = B1cCgParseAcrossProfiles(LifecycleGatePath);
            B1cCgAssertNoIdentifier(gateRoots, "EditorPlayModeStableDelaySeconds");
            B1cCgAssertNoIdentifier(gateRoots, "_editorEnteredPlayModeAt");
        }

        /// <summary>
        /// Verifies Phase 164-30 Humble packaging and validation Python fast-path contracts via Python AST.
        /// </summary>
        [Fact]
        public void Phase16430HumblePackagingPythonFastPathContractsHold()
        {
            var report = B1cCgRunPythonAstReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "def qname(n):\n"
                + "    if isinstance(n, ast.Name): return n.id\n"
                + "    if isinstance(n, ast.Attribute):\n"
                + "        p = qname(n.value)\n"
                + "        return (p + '.' + n.attr) if p else n.attr\n"
                + "    return ''\n"
                + "def find_func(paths, name):\n"
                + "    for p in paths:\n"
                + "        tree = ast.parse(p.read_text(encoding='utf-8'), filename=str(p))\n"
                + "        for n in ast.walk(tree):\n"
                + "            if isinstance(n, ast.FunctionDef) and n.name == name:\n"
                + "                return n\n"
                + "    return None\n"
                + "fn_bounds = find_func([root / 'Scripts/ros2forunity/windows/humble/validate_r2fu_runtime_package_sections/checks_runtime.py'], 'check_package_boundaries')\n"
                + "no_nl_join = fn_bounds is not None and not any(\n"
                + "    isinstance(n, ast.Call) and isinstance(n.func, ast.Attribute) and n.func.attr == 'join'\n"
                + "    and isinstance(n.func.value, ast.Constant) and n.func.value.value == '\\n'\n"
                + "    for n in ast.walk(fn_bounds))\n"
                + "builder_files = [root / 'Scripts/ros2forunity/windows/humble/build_r2fu_runtime_package.py'] + sorted((root / 'Scripts/ros2forunity/windows/humble/Decomposed/build_r2fu_runtime_package').glob('*.py'))\n"
                + "fn_meta = find_func(builder_files, 'ensure_generated_meta')\n"
                + "no_path_exists_meta = fn_meta is not None and not any(\n"
                + "    isinstance(n, ast.Call) and qname(n.func) == 'path_exists' and len(n.args) == 1 and qname(n.args[0]) == 'meta'\n"
                + "    for n in ast.walk(fn_meta))\n"
                + "fn_cache = find_func([root / 'Scripts/ros2forunity/windows/humble/inspect_r2fu_runtime_artifact.py'], 'read_cached_inventory')\n"
                + "no_broad_except = fn_cache is not None and not any(\n"
                + "    isinstance(n, ast.ExceptHandler) and (n.type is None or qname(n.type) == 'Exception')\n"
                + "    for n in ast.walk(fn_cache))\n"
                + "adapter_files = [root / 'Scripts/ros2forunity/windows/humble/validate_ros2forunity_package.py'] + sorted((root / 'Scripts/ros2forunity/windows/humble/validate_ros2forunity_package').glob('*.py'))\n"
                + "fn_text = find_func(adapter_files, 'check_text_boundaries')\n"
                + "no_rt_inv_read = fn_text is not None and not any(\n"
                + "    isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'runtime_inventory' for t in n.targets)\n"
                + "    and isinstance(n.value, ast.Call) and qname(n.value.func) == 'RUNTIME_INVENTORY.read_text'\n"
                + "    for n in ast.walk(fn_text))\n"
                + "no_rt_inv_concat = fn_text is not None and not any(\n"
                + "    isinstance(n, ast.BinOp) and isinstance(n.op, ast.Add) and isinstance(n.right, ast.Name) and n.right.id == 'runtime_inventory'\n"
                + "    for n in ast.walk(fn_text))\n"
                + "print(json.dumps({\n"
                + "    'no_nl_join': no_nl_join,\n"
                + "    'no_path_exists_meta': no_path_exists_meta,\n"
                + "    'no_broad_except': no_broad_except,\n"
                + "    'no_rt_inv_read': no_rt_inv_read,\n"
                + "    'no_rt_inv_concat': no_rt_inv_concat,\n"
                + "}))\n");
            Assert.Contains("\"no_nl_join\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"no_path_exists_meta\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"no_broad_except\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"no_rt_inv_read\": true", report, StringComparison.Ordinal);
            Assert.Contains("\"no_rt_inv_concat\": true", report, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies PhaseValidationRegistry wiring for Phase 164-21..30 and Phase 164-2.
        /// </summary>
        [Fact]
        public void Phase16421To16430And1642RegistryWiringContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var expected = new[]
            {
                ("--phase164-21", "Phase164_21Validation.Validate", true, (string)null),
                ("--phase164-22", "Phase164_22Validation.Validate", true, (string)null),
                ("--phase164-23", "Phase164_23Validation.Validate", true, (string)null),
                ("--phase164-24", "Phase164_24Validation.Validate", true, (string)null),
                ("--phase164-25", "Phase164_25Validation.Validate", false, (string)null),
                ("--phase164-28", "Phase164_28Validation.Validate", false, (string)null),
                ("--phase164-2", "Phase164_2Validation.Validate", false,
                    "Phase 164-2: phase164-2 optimization regression coverage for runtime lifecycle hot paths"),
                ("--phase164-30", "Phase164_30Validation.Validate", false, (string)null),
            };

            foreach (var item in expected)
            {
                var entry = PhaseRegistryReflectionContract.RequireFlagEntry(entries, item.Item1);
                Assert.Equal("Ci", entry.Kind);
                Assert.Equal(item.Item2, entry.TargetMethodExpression);
                if (item.Item3)
                    Assert.True(entry.IncludeInDefault, item.Item1 + " must remain in the default validation lane.");
                if (item.Item4 != null)
                    Assert.Equal(item.Item4, entry.Description);
            }
        }

        private static void B1cCgAssertNoIdentifier(IEnumerable<SyntaxNode> scopes, string identifier)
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

        private static void B1cCgAssertNoIdentifierOrString(IEnumerable<SyntaxNode> scopes, string symbol)
        {
            foreach (var scope in scopes)
            {
                var idMatches = scope.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, symbol, StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(idMatches);

                var strMatches = scope.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains(symbol, StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(strMatches);
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1cCgParseAcrossProfiles(string relativePath)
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

        private static MethodDeclarationSyntax[] B1cCgFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private static string B1cCgRunPythonAstReport(string script)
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
