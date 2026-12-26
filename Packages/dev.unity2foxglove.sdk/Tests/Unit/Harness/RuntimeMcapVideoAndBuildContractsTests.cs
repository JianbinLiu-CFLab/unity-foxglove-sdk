// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1b Roslyn AST, Python AST, and registry contracts covering Phase 163-10 through Phase 163-24.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B1b Roslyn AST, Python AST, and reflection registry contracts
    /// migrated from Phase 163-10 through Phase 163-24 runtime validations.
    /// </summary>
    public sealed class RuntimeMcapVideoAndBuildContractsTests
    {
        private const string McapReplayEnginePath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";
        private const string McapReplayChunkReaderPath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayChunkRecordReader.cs";
        private const string McapReaderPath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapReader.cs";
        private const string McapIndexedReaderPath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapIndexedReader.cs";
        private const string PublisherBasePath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs";
        private const string OpenH264SidecarPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.cs";
        private const string OpenH264ProbeSidecarPath = "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs";
        private const string VirtualImuPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs";
        private const string R2fuSelectionPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs";
        private const string R2fuInspectorPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelectorInspector.cs";
        private const string R2fuPlayModeGuardPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimePlayModeGuard.cs";
        private const string FoxrunPlayModeHookPath = "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestPlayModeHook.cs";

        /// <summary>
        /// Verifies Phase 163-10 MCAP reader/replay negative boundaries and Phase 163-14 publisher lookup contract.
        /// </summary>
        [Fact]
        public void Phase16310And16314McapAndPublisherContractsHold()
        {
            var replayRoots = B1bMcapParseAcrossProfiles(McapReplayEnginePath);
            foreach (var root in replayRoots)
            {
                var duplicatedOpcodeMsg = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken)
                                && t.ValueText.Contains("MCAP opcode 0x00 is invalid inside chunk.", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(duplicatedOpcodeMsg);
            }

            var chunkReaderRoot = RoslynNegativeContractAssert.ParseRepositoryFile(McapReplayChunkReaderPath);
            var opcodeMsgCount = chunkReaderRoot.DescendantTokens()
                .Count(t => t.IsKind(SyntaxKind.StringLiteralToken)
                            && string.Equals(t.ValueText, "MCAP opcode 0x00 is invalid inside chunk.", StringComparison.Ordinal));
            Assert.Equal(1, opcodeMsgCount);

            var readerRoots = B1bMcapParseAcrossProfiles(McapReaderPath);
            foreach (var root in readerRoots)
            {
                var redundantSeekChecks = root.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.LogicalAndExpression)
                                && b.Left is MemberAccessExpressionSyntax left
                                && string.Equals(left.ToString(), "_stream.CanSeek", StringComparison.Ordinal)
                                && b.Right is BinaryExpressionSyntax cmp
                                && cmp.IsKind(SyntaxKind.LessThanExpression)
                                && string.Equals(cmp.Left.ToString(), "_stream.Length", StringComparison.Ordinal)
                                && string.Equals(cmp.Right.ToString(), "minFileBytes", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(redundantSeekChecks);
            }

            var indexedRoots = B1bMcapParseAcrossProfiles(McapIndexedReaderPath);
            var readLatestMethods = B1bMcapFindMethods(indexedRoots, "ReadLatestBeforeSequential");
            Assert.NotEmpty(readLatestMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(readLatestMethods, "Seek",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_stream", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 2
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax zeroLit
                        && zeroLit.Token.Value is int z && z == 0
                        && string.Equals(call.ArgumentList.Arguments[1].Expression.ToString(), "SeekOrigin.Begin", StringComparison.Ordinal));

            var publisherBaseRoots = B1bMcapParseAcrossProfiles(PublisherBasePath);
            foreach (var root in publisherBaseRoots)
            {
                var editModeFindCalls = root.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.Left is IdentifierNameSyntax id
                                && string.Equals(id.Identifier.ValueText, "manager", StringComparison.Ordinal)
                                && a.Right is InvocationExpressionSyntax inv
                                && inv.Expression is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "FindFirstObjectByType", StringComparison.Ordinal)
                                && gn.TypeArgumentList.Arguments.Any(arg => string.Equals(arg.ToString(), "FoxgloveManager", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(editModeFindCalls);
            }
        }

        /// <summary>
        /// Verifies Phase 163-16 OpenH264 sidecar skip-sentinel, queue pressure, and synchronous stop contracts.
        /// </summary>
        [Fact]
        public void Phase16316OpenH264SidecarContractsHold()
        {
            var sidecarRoots = B1bMcapParseAcrossProfiles(OpenH264SidecarPath);
            var stdoutReaders = B1bMcapFindMethods(sidecarRoots, "RunStdoutReaderForSession");
            Assert.NotEmpty(stdoutReaders);
            foreach (var method in stdoutReaders)
            {
                var zeroRejectedChecks = method.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.LogicalOrExpression)
                                && b.Left is BinaryExpressionSyntax leq
                                && leq.IsKind(SyntaxKind.LessThanOrEqualExpression)
                                && string.Equals(leq.Left.ToString(), "length", StringComparison.Ordinal)
                                && leq.Right is LiteralExpressionSyntax zeroLit
                                && zeroLit.Token.Value is int z && z == 0
                                && b.Right is BinaryExpressionSyntax gt
                                && gt.IsKind(SyntaxKind.GreaterThanExpression)
                                && string.Equals(gt.Left.ToString(), "length", StringComparison.Ordinal)
                                && string.Equals(gt.Right.ToString(), "MaxAccessUnitBytes", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(zeroRejectedChecks);
            }

            var enqueueMethods = sidecarRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "EnqueueAccessUnit", StringComparison.Ordinal)
                            && m.ParameterList.Parameters.Count == 1)
                .ToArray();
            Assert.NotEmpty(enqueueMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(enqueueMethods, "Read",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Volatile", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && call.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "_outputCount", StringComparison.Ordinal));

            var probeRoots = B1bMcapParseAcrossProfiles(OpenH264ProbeSidecarPath);
            foreach (var root in probeRoots)
            {
                var asyncCleanupTokens = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, "ScheduleWorkerCleanup", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(asyncCleanupTokens);
            }
        }

        /// <summary>
        /// Verifies Phase 163-18 VirtualImu local rate ownership and Phase 163-20 R2FU editor boundary contracts.
        /// </summary>
        [Fact]
        public void Phase16318And16320ImuAndR2fuBoundaryContractsHold()
        {
            var imuRoots = B1bMcapParseAcrossProfiles(VirtualImuPath);
            foreach (var root in imuRoots)
            {
                var targetHzRefs = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, "_fixedDeltaOverrideTargetHz", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(targetHzRefs);

                var fixedDeltaWrites = root.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.Left is MemberAccessExpressionSyntax ma
                                && string.Equals(ma.Expression.ToString(), "Time", StringComparison.Ordinal)
                                && string.Equals(ma.Name.Identifier.ValueText, "fixedDeltaTime", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(fixedDeltaWrites);
            }

            var selectionRoots = B1bMcapParseAcrossProfiles(R2fuSelectionPath);
            foreach (var root in selectionRoots)
            {
                var hardcodedRelPaths = root.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.AddExpression)
                                && b.Left is LiteralExpressionSyntax lit
                                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                                && string.Equals(lit.Token.ValueText, "file:../../Packages/", StringComparison.Ordinal)
                                && b.Right is IdentifierNameSyntax id
                                && string.Equals(id.Identifier.ValueText, "packageName", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(hardcodedRelPaths);
            }

            var inspectorRoots = B1bMcapParseAcrossProfiles(R2fuInspectorPath);
            var switchMethods = B1bMcapFindMethods(inspectorRoots, "SwitchAndResolve");
            Assert.NotEmpty(switchMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(switchMethods, "HelpBox",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "EditorGUILayout", StringComparison.Ordinal));

            var guardRoots = B1bMcapParseAcrossProfiles(R2fuPlayModeGuardPath);
            foreach (var root in guardRoots)
            {
                var hardcodedComponentLiterals = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken)
                                && string.Equals(t.ValueText, "ROS2.ROS2UnityComponent", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(hardcodedComponentLiterals);
            }

            var lockMethods = B1bMcapFindMethods(guardRoots, "LockReloadAssembliesForNativePlayMode");
            var shutdownMethods = B1bMcapFindMethods(guardRoots, "RequestNativeRuntimeShutdownBeforeReload");
            Assert.NotEmpty(lockMethods);
            Assert.NotEmpty(shutdownMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(lockMethods, "LogWarning",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && (string.Equals(ma.Expression.ToString(), "Debug", StringComparison.Ordinal)
                            || string.Equals(ma.Expression.ToString(), "UnityEngine.Debug", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoInvocation(shutdownMethods, "LogWarning",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && (string.Equals(ma.Expression.ToString(), "Debug", StringComparison.Ordinal)
                            || string.Equals(ma.Expression.ToString(), "UnityEngine.Debug", StringComparison.Ordinal)));
        }

        /// <summary>
        /// Verifies Phase 163-24 schema freshness wiring, analyzer DLL hash comparison, and play-mode refresh contracts.
        /// </summary>
        [Fact]
        public void Phase16324SchemaToolingAndPlayModeRefreshContractsHold()
        {
            var runCiReport = B1bRunPythonAstReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "files = [root / 'Scripts/release/run_ci.py'] + sorted((root / 'Scripts/release/run_ci').glob('*.py'))\n"
                + "lits = set()\n"
                + "for f in files:\n"
                + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Constant) and isinstance(n.value, str):\n"
                + "            lits.add(n.value)\n"
                + "print(json.dumps({'has_script': 'Scripts/schema/validate_schema_generated_outputs.py' in lits, 'has_result_key': 'validate-schema-generated' in lits}))\n");
            Assert.Contains("\"has_script\": true", runCiReport, StringComparison.Ordinal);
            Assert.Contains("\"has_result_key\": true", runCiReport, StringComparison.Ordinal);

            var sgReport = B1bRunPythonAstReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "files = [root / 'Scripts/package/validate_source_generator_dll.py'] + sorted((root / 'Scripts/package/validate_source_generator_dll').glob('*.py'))\n"
                + "bad_raw_cmp = []\n"
                + "has_sha256 = False\n"
                + "def is_read_bytes(node):\n"
                + "    return isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and node.func.attr == 'read_bytes'\n"
                + "for f in files:\n"
                + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Compare):\n"
                + "            if is_read_bytes(n.left) and any(is_read_bytes(c) for c in n.comparators):\n"
                + "                bad_raw_cmp.append(f'{f.name}:{n.lineno}')\n"
                + "        if isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == 'sha256':\n"
                + "            has_sha256 = True\n"
                + "print(json.dumps({'bad_raw_cmp': bad_raw_cmp, 'has_sha256': has_sha256}))\n");
            Assert.Contains("\"bad_raw_cmp\": []", sgReport, StringComparison.Ordinal);
            Assert.Contains("\"has_sha256\": true", sgReport, StringComparison.Ordinal);

            var hookRoots = B1bMcapParseAcrossProfiles(FoxrunPlayModeHookPath);
            var onPlayModeMethods = B1bMcapFindMethods(hookRoots, "OnPlayModeStateChanged");
            Assert.NotEmpty(onPlayModeMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(onPlayModeMethods, "Refresh",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "AssetDatabase", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies PhaseValidationRegistry wiring for Phase 163-10 through Phase 163-24.
        /// </summary>
        [Fact]
        public void Phase16310To24RegistryWiringContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var expected = new[]
            {
                ("--phase163-10", "Phase163_10Validation.Validate"),
                ("--phase163-11", "Phase163_11Validation.Validate"),
                ("--phase163-12", "Phase163_12Validation.Validate"),
                ("--phase163-13", "Phase163_13Validation.Validate"),
                ("--phase163-14", "Phase163_14Validation.Validate"),
                ("--phase163-15", "Phase163_15Validation.Validate"),
                ("--phase163-16", "Phase163_16Validation.Validate"),
                ("--phase163-18", "Phase163_18Validation.Validate"),
                ("--phase163-20", "Phase163_20Validation.Validate"),
                ("--phase163-22", "Phase163_22Validation.Validate"),
                ("--phase163-24", "Phase163_24Validation.Validate"),
            };

            foreach (var item in expected)
            {
                var entry = PhaseRegistryReflectionContract.RequireFlagEntry(entries, item.Item1);
                Assert.Equal("Ci", entry.Kind);
                Assert.Equal(item.Item2, entry.TargetMethodExpression);
            }

            var p22 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase163-22");
            Assert.True(p22.IncludeInDefault, "--phase163-22 must remain registered in the default validation lane.");

            var compiledDefaultFlags = B1bMcapLoadCompiledDefaultValidationFlags(includeLocalEvidence: false);
            Assert.Contains("--phase163-22", compiledDefaultFlags);
        }

        private static HashSet<string> B1bMcapLoadCompiledDefaultValidationFlags(bool includeLocalEvidence)
        {
            var astEntries = PhaseRegistryReflectionContract.LoadEntriesFromSourceAst();
            var parseOptions = CSharpParseOptions.Default
                .WithLanguageVersion(LanguageVersion.CSharp9);

            var registryPath = RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var defaultsPath = RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/PhaseValidationRegistry/DefaultValidations.cs");
            var casePath = RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationCase.cs");
            var categoryPath = RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/ValidationCategory.cs");
            var evidencePath = RoslynNegativeContractAssert.ResolveRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/ValidationEvidence.cs");

            var stubs = new StringBuilder();
            stubs.AppendLine("namespace Unity.FoxgloveSDK.Tests {");
            var methodsByType = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var entry in astEntries)
            {
                var parts = entry.TargetMethodExpression.Split('.');
                if (parts.Length != 2)
                    continue;
                if (!methodsByType.TryGetValue(parts[0], out var methods))
                {
                    methods = new HashSet<string>(StringComparer.Ordinal);
                    methodsByType[parts[0]] = methods;
                }
                methods.Add(parts[1]);
            }

            foreach (var pair in methodsByType.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                stubs.Append("    internal static class ").Append(pair.Key).AppendLine(" {");
                foreach (var method in pair.Value.OrderBy(m => m, StringComparer.Ordinal))
                    stubs.Append("        public static void ").Append(method).AppendLine("() {}");
                stubs.AppendLine("    }");
            }
            stubs.AppendLine("}");

            var trees = new[]
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(registryPath), parseOptions, registryPath),
                CSharpSyntaxTree.ParseText(File.ReadAllText(defaultsPath), parseOptions, defaultsPath),
                CSharpSyntaxTree.ParseText(File.ReadAllText(casePath), parseOptions, casePath),
                CSharpSyntaxTree.ParseText(File.ReadAllText(categoryPath), parseOptions, categoryPath),
                CSharpSyntaxTree.ParseText(File.ReadAllText(evidencePath), parseOptions, evidencePath),
                CSharpSyntaxTree.ParseText(stubs.ToString(), parseOptions, "<registry-stubs>"),
            };

            var tpa = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path))
                .ToArray();
            var compilation = CSharpCompilation.Create(
                "B1bRegistryDefaultCheck_" + Guid.NewGuid().ToString("N"),
                trees,
                tpa,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            using (var peStream = new MemoryStream())
            {
                var emit = compilation.Emit(peStream);
                Assert.True(
                    emit.Success,
                    "Failed to compile PhaseValidationRegistry for DefaultValidations check: "
                    + string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
                var loaded = Assembly.Load(peStream.ToArray());
                var registryType = loaded.GetType("Unity.FoxgloveSDK.Tests.PhaseValidationRegistry", throwOnError: true);
                var defaultMethod = registryType.GetMethod(
                    "DefaultValidations",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                Assert.NotNull(defaultMethod);

                var cases = (System.Collections.IEnumerable)defaultMethod.Invoke(null, new object[] { includeLocalEvidence });
                Assert.NotNull(cases);
                var flags = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in cases)
                {
                    var flag = item.GetType().GetProperty("Flag")?.GetValue(item) as string;
                    if (!string.IsNullOrEmpty(flag))
                        flags.Add(flag);
                }
                return flags;
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1bMcapParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in B1bMcapCollectSourceSet(relativePath))
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static IReadOnlyList<string> B1bMcapCollectSourceSet(string relativePath)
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

        private static MethodDeclarationSyntax[] B1bMcapFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        internal static string B1bRunPythonAstReport(string script)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B1bLocatePythonExecutable();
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
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("Failed to start Python interpreter for AST probe.");
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST probe timed out after 30000 ms.");
                }

                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException("Python AST probe failed (exit " + proc.ExitCode + "): " + stderr);
                return stdout.Trim();
            }
        }

        private static string B1bLocatePythonExecutable()
        {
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
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                            continue;
                        var outTask = proc.StandardOutput.ReadToEndAsync();
                        var errTask = proc.StandardError.ReadToEndAsync();
                        if (!proc.WaitForExit(5000))
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                            continue;
                        }
                        _ = outTask.GetAwaiter().GetResult();
                        _ = errTask.GetAwaiter().GetResult();
                        if (proc.ExitCode == 0)
                            return candidate;
                    }
                }
                catch
                {
                }
            }

            throw new InvalidOperationException("Unable to locate Python interpreter for AST probe.");
        }
    }
}
