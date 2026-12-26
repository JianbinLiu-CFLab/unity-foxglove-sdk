// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1d Roslyn AST, JSON, C++ lexical, MSBuild XML, and registry contracts for Phase 93, 97, 161, 145, and 164-59.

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
    /// Verifies Plan 233-B1d Roslyn AST, JSON, C++ lexical, MSBuild XML, and reflection registry contracts
    /// migrated from Phase93, Phase97, R2fuJazzyRuntimeRefresh, SystemInfoPublisher, and ValidationNamingGuards validations.
    /// </summary>
    public sealed class RuntimePhase93To97AndJazzySystemInfoNamingContractsTests
    {
        private const string ManagerPublishingPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs";
        private const string ManagerServerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs";
        private const string BridgePackageJsonPath = "Packages/dev.unity2foxglove.ros2bridge/package.json";
        private const string BridgeHealthOptionsPath = "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthOptions.cs";
        private const string JazzyPackageJsonPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/package.json";
        private const string JazzyAsmdefPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.JazzyWin64.asmdef";
        private const string JazzyInventoryPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/RuntimeSupport/r2fu-jazzy-win64-runtime-inventory.json";
        private const string AdoptionManifestPath = "Packages/dev.unity2foxglove.ros2forunity/Compliance/ros2-for-unity-adoption-manifest.json";
        private const string SystemInfoPublisherPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs";
        private const string RegistryPath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs";
        private const string RuntimeTestsCsprojPath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        /// <summary>
        /// Verifies Phase 93 Manager/Bridge separation and Phase 97 C++ health-ping / options immutability contracts.
        /// </summary>
        [Fact]
        public void Phase93And97BridgeBoundaryAndHealthContractsHold()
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

            var cppReport = B1dJsRunPythonReport(
                "import json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "src = (root / 'Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/PublisherRuntime.inl').read_text(encoding='utf-8').replace('\\r\\n', '\\n')\n"
                + "sig = 'void handle_health_ping('\n"
                + "idx = src.find(sig)\n"
                + "assert idx >= 0, 'missing handle_health_ping'\n"
                + "brace = src.find('{', idx)\n"
                + "assert brace >= 0\n"
                + "depth, i = 0, brace\n"
                + "while i < len(src):\n"
                + "    c = src[i]\n"
                + "    nxt = src[i+1] if i+1 < len(src) else ''\n"
                + "    if c == '/' and nxt == '/':\n"
                + "        while i < len(src) and src[i] != '\\n': i += 1\n"
                + "        continue\n"
                + "    if c == '/' and nxt == '*':\n"
                + "        i += 2\n"
                + "        while i+1 < len(src) and not (src[i] == '*' and src[i+1] == '/'): i += 1\n"
                + "        i += 2; continue\n"
                + "    if c in ('\"', \"'\"):\n"
                + "        q = c; i += 1\n"
                + "        while i < len(src) and src[i] != q:\n"
                + "            i += 2 if src[i] == '\\\\' else 1\n"
                + "        i += 1; continue\n"
                + "    if c == '{': depth += 1\n"
                + "    elif c == '}':\n"
                + "        depth -= 1\n"
                + "        if depth == 0: body = src[brace:i+1]; break\n"
                + "    i += 1\n"
                + "print(json.dumps({'found': True, 'no_publisher_create': 'create_generic_publisher' not in body}))\n");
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

        /// <summary>
        /// Verifies Phase 161 Jazzy package metadata, asmdef, inventory, adoption manifest, and Phase 145 SystemInfo contracts.
        /// </summary>
        [Fact]
        public void Phase161JazzyPackageAndPhase145SystemInfoContractsHold()
        {
            using (var pkgDoc = StructuredConfigContract.LoadJsonDocument(JazzyPackageJsonPath))
            {
                var root = pkgDoc.RootElement;
                Assert.Equal("dev.unity2foxglove.ros2forunity.runtime.jazzy.win64", root.GetProperty("name").GetString());
                Assert.Contains("Jazzy Win64", root.GetProperty("displayName").GetString() ?? string.Empty, StringComparison.Ordinal);
                Assert.Equal("r2fu-jazzy-win64", root.GetProperty("unity2foxgloveRuntimeId").GetString());
            }

            using (var asmdefDoc = StructuredConfigContract.LoadJsonDocument(JazzyAsmdefPath))
            {
                B1dJsAssertJsonDoesNotContain(asmdefDoc.RootElement, "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            }

            using (var invDoc = StructuredConfigContract.LoadJsonDocument(JazzyInventoryPath))
            {
                foreach (var stalePath in new[]
                {
                    "test_msgs_complex_nested_key__rosidl_typesupport_c_native.dll",
                    "test_msgs_keyed_long__rosidl_typesupport_c_native.dll",
                    "test_msgs_keyed_string__rosidl_typesupport_c_native.dll",
                    "test_msgs_non_keyed_with_nested_key__rosidl_typesupport_c_native.dll",
                })
                {
                    B1dJsAssertJsonDoesNotContain(invDoc.RootElement, stalePath);
                }
            }

            using (var adoptionDoc = StructuredConfigContract.LoadJsonDocument(AdoptionManifestPath))
            {
                B1dJsAssertJsonDoesNotContain(
                    adoptionDoc.RootElement,
                    "709c7c5ecb693402ab0d3dbb3ec0268e1b7a6db0e18cb694e922278e10cbcb7a");
            }

            var sysInfoRoots = B1dJsParseAcrossProfiles(SystemInfoPublisherPath);
            foreach (var root in sysInfoRoots)
            {
                Assert.Empty(root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains("SupportsRos2Encoding", StringComparison.Ordinal)
                                || t.ValueText.Contains("Ros2", StringComparison.Ordinal)
                                || t.ValueText.Contains("ROS2", StringComparison.Ordinal)
                                || t.ValueText.Contains("foxglove.Log", StringComparison.Ordinal)));
            }
        }

        /// <summary>
        /// Verifies Phase 164-59 validation naming guardrails in PhaseValidationRegistry and FoxgloveSdk.Tests.csproj.
        /// </summary>
        [Fact]
        public void Phase16459ValidationNamingGuardrailsAndRegistryContractsHold()
        {
            var regRoots = B1dJsParseAcrossProfiles(RegistryPath);
            var patternFields = regRoots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Where(f => string.Equals(f.Declaration.Type.ToString(), "Regex", StringComparison.Ordinal)
                            && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "PhaseOnlyNamePattern", StringComparison.Ordinal)))
                .ToArray();
            Assert.NotEmpty(patternFields);
            Assert.Contains(patternFields.SelectMany(f => f.DescendantTokens()),
                t => t.IsKind(SyntaxKind.StringLiteralToken) && string.Equals(t.ValueText, @"^Phase \d+[A-Za-z]*(?:-\d+)?$", StringComparison.Ordinal));

            var legacyFields = regRoots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Where(f => string.Equals(f.Declaration.Type.ToString(), "HashSet<string>", StringComparison.Ordinal)
                            && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "LegacyPhaseOnlyNames", StringComparison.Ordinal)))
                .ToArray();
            Assert.NotEmpty(legacyFields);
            var legacyLiterals = legacyFields
                .SelectMany(f => f.DescendantTokens())
                .Where(t => t.IsKind(SyntaxKind.StringLiteralToken))
                .Select(t => t.ValueText)
                .ToArray();
            Assert.Contains("Phase 164-54", legacyLiterals);
            Assert.DoesNotContain("Phase 164-59", legacyLiterals);

            var staticCtors = regRoots
                .SelectMany(r => r.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
                .Where(c => c.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
                .ToArray();
            Assert.NotEmpty(staticCtors);
            Assert.Contains(staticCtors.SelectMany(c => c.DescendantTokens()),
                t => t.IsKind(SyntaxKind.StringLiteralToken)
                     && t.ValueText.Contains("Validation name must be descriptive, not just a phase number", StringComparison.Ordinal));
            Assert.Contains(staticCtors.SelectMany(c => c.DescendantNodes().OfType<BinaryExpressionSyntax>()),
                b => b.IsKind(SyntaxKind.LogicalAndExpression)
                     && SyntaxFactory.AreEquivalent(b.Right, SyntaxFactory.ParseExpression("!LegacyPhaseOnlyNames.Contains(item.Name)")));

            var csproj = StructuredConfigContract.LoadXmlDocument(RuntimeTestsCsprojPath);
            var compileItems = StructuredConfigContract.ExtractMsBuildCompileItems(csproj);
            Assert.DoesNotContain(compileItems,
                item => item.Include.Contains("Phase164_59Validation.cs", StringComparison.Ordinal));

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var p97 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase97");
            Assert.Equal("Ci", p97.Kind);
            Assert.Equal("Phase97Validation.Validate", p97.TargetMethodExpression);

            var p161 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase161");
            Assert.Equal("Ci", p161.Kind);
            Assert.Equal("R2fuJazzyRuntimeRefreshValidation.Validate", p161.TargetMethodExpression);
            Assert.Equal("Phase 161: validation for the R2FU Jazzy Win64 runtime refresh", p161.Description);

            var p145 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase145");
            Assert.Equal("Ci", p145.Kind);
            Assert.Equal("SystemInfoPublisherValidation.Validate", p145.TargetMethodExpression);
            Assert.Equal("Phase 145: validation for the structured System Info publisher", p145.Description);
        }

        private static void B1dJsAssertJsonDoesNotContain(JsonElement element, string forbidden)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.DoesNotContain(forbidden, prop.Name, StringComparison.Ordinal);
                        B1dJsAssertJsonDoesNotContain(prop.Value, forbidden);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        B1dJsAssertJsonDoesNotContain(item, forbidden);
                    break;
                case JsonValueKind.String:
                    Assert.DoesNotContain(forbidden, element.GetString() ?? string.Empty, StringComparison.Ordinal);
                    break;
            }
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

        private static string B1dJsRunPythonReport(string script)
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
                        throw new InvalidOperationException("Python probe failed: " + stderr);
                    }
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }
            }

            throw new InvalidOperationException("Unable to locate Python interpreter for probe.");
        }
    }
}
