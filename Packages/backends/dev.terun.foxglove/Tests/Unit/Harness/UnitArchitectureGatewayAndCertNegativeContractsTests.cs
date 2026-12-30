// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U1 structured contracts for core ROS isolation, Remote Gateway native/package boundaries, demo sample assets, and certificate staging.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces structured AST, JSON, Markdown, and Python AST negative boundaries replacing
    /// source-text assertions in Architecture and Certificates unit suites (Wave 233-U1).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class UnitArchitectureGatewayAndCertNegativeContractsTests
    {
        private const string GatewayRuntimeRoot = "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime";

        /// <summary>
        /// Verifies core SDK assemblies, MCAP decode registry, and core editors keep zero ROS2 references.
        /// </summary>
        [Fact]
        public void GeneratedProtoAndCoreRosIsolationContractsHold()
        {
            var assemblyInfoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/AssemblyInfo.cs");
            var internalsAttrs = assemblyInfoRoots
                .SelectMany(r => r.AttributeLists.SelectMany(l => l.Attributes))
                .ToArray();
            Assert.NotEmpty(internalsAttrs);
            U1AgcAssertNoAstPatternMatch(assemblyInfoRoots, "ros2", RegexOptions.IgnoreCase);

            var runtimeRefs = U1AgcLoadAsmdefReferences("Packages/backends/dev.terun.foxglove/Runtime/Unity.FoxgloveSDK.asmdef");
            Assert.DoesNotContain("Unity.FoxgloveSDK.Proto", runtimeRefs);
            Assert.DoesNotContain("Unity.FoxgloveSDK.Proto.Messages", runtimeRefs);

            var protoRefs = U1AgcLoadAsmdefReferences("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Unity.FoxgloveSDK.Proto.asmdef");
            Assert.DoesNotContain("Unity2Foxglove.Ros2Bridge.Generated", protoRefs);

            var registryRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs");
            Assert.NotEmpty(registryRoots);
            U1AgcAssertNoAstPatternMatch(registryRoots, "ros2", RegexOptions.IgnoreCase);

            var managerMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            Assert.NotEmpty(managerMainRoots);
            U1AgcAssertNoAstPatternMatch(managerMainRoots, "Ros2Bridge", RegexOptions.None);

            var cameraEditorFiles = new[]
            {
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Paths.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Windows.cs",
            };
            var cameraEditorRoots = U1AgcParseAllAcrossProfiles(cameraEditorFiles);
            Assert.NotEmpty(cameraEditorRoots);
            U1AgcAssertNoAstPatternMatch(cameraEditorRoots, "ros2", RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// Verifies Remote Gateway native ABI, SafeHandle ownership, callback isolation, event queue
        /// non-blocking rules, mirror contract boundaries, and controller token safety.
        /// </summary>
        [Fact]
        public void RemoteGatewayNativeAndControllerNegativeContractsHold()
        {
            var nativeMethodsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                GatewayRuntimeRoot + "/Native/RemoteGatewayNativeMethods.cs");
            foreach (var root in nativeMethodsRoots)
            {
                var fields = root.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
                Assert.DoesNotContain(fields, f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && string.Equals(f.Declaration.Type.ToString(), "FoxgloveString", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v =>
                        string.Equals(v.Identifier.ValueText, "Durability", StringComparison.Ordinal)
                        || string.Equals(v.Identifier.ValueText, "Profile", StringComparison.Ordinal)));

                var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
                Assert.DoesNotContain(methods, m =>
                    (string.Equals(m.Identifier.ValueText, "GatewayConnectionStatus", StringComparison.Ordinal)
                     || string.Equals(m.Identifier.ValueText, "GatewaySinkId", StringComparison.Ordinal))
                    && m.ParameterList.Parameters.Count == 1
                    && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "IntPtr", StringComparison.Ordinal));
            }

            var handleRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                GatewayRuntimeRoot + "/Native/RemoteGatewayHandle.cs");
            foreach (var root in handleRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p =>
                    string.Equals(p.Identifier.ValueText, "ConnectionStatus", StringComparison.Ordinal)
                    && string.Equals(p.Type.ToString(), "FoxgloveConnectionStatus", StringComparison.Ordinal));
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    string.Equals(f.Declaration.Type.ToString(), "FoxgloveConnectionStatus", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "ConnectionStatus", StringComparison.Ordinal)));
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), b =>
                    b.IsKind(SyntaxKind.EqualsExpression)
                    && ((b.Right is MemberAccessExpressionSyntax mr && string.Equals(mr.Expression.ToString(), "FoxgloveError", StringComparison.Ordinal))
                        || (b.Left is MemberAccessExpressionSyntax ml && string.Equals(ml.Expression.ToString(), "FoxgloveError", StringComparison.Ordinal))));
                Assert.Empty(root.DescendantNodes().OfType<DestructorDeclarationSyntax>());
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                handleRoots,
                "GatewayConnectionStatus",
                inv => inv.ArgumentList.Arguments.Count == 1
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "handle", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                handleRoots,
                "GatewaySinkId",
                inv => inv.ArgumentList.Arguments.Count == 1
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "handle", StringComparison.Ordinal));

            var callbacksRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                GatewayRuntimeRoot + "/Native/RemoteGatewayCallbacks.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(callbacksRoots, "UnityEngine");
            RoslynNegativeContractAssert.AssertNoTypeReference(callbacksRoots, "UnityEngine");

            var queueRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                GatewayRuntimeRoot + "/RemoteGatewayEventQueue.cs");
            foreach (var root in queueRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m =>
                    string.Equals(m.Identifier.ValueText, "ConnectionStatus", StringComparison.Ordinal)
                    && string.Equals(m.ReturnType.ToString(), "RemoteGatewayEvent", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(queueRoots, "Wait");
            RoslynNegativeContractAssert.AssertNoMemberAccess(queueRoots, "Result");

            var mirrorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                GatewayRuntimeRoot + "/RemoteGatewayMirrorSink.cs");
            RoslynNegativeContractAssert.AssertNoTypeReference(mirrorRoots, "IFoxgloveTransport");
            RoslynNegativeContractAssert.AssertNoInvocation(
                mirrorRoots,
                "Start",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "Process", StringComparison.Ordinal));

            var registryRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                GatewayRuntimeRoot + "/RemoteGatewayChannelRegistry.cs");
            RoslynNegativeContractAssert.AssertNoTypeReference(registryRoots, "IFoxgloveTransport");
            RoslynNegativeContractAssert.AssertNoInvocation(registryRoots, "WaitAllRequests");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(registryRoots, "WaitAllRequests");

            var controllerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                GatewayRuntimeRoot + "/FoxgloveRemoteGatewayController.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(controllerRoots, "_deviceToken");
            foreach (var root in controllerRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "_deviceToken", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                controllerRoots,
                "Start",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "Process", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoUsingDirective(controllerRoots, "System.Threading");
            RoslynNegativeContractAssert.AssertNoInvocation(controllerRoots, "QueueUserWorkItem");

            var capabilityRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                GatewayRuntimeRoot + "/RemoteGatewayCapabilityPolicy.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(capabilityRoots, "FOXGLOVE_GATEWAY_CAPABILITY_CLIENT_PUBLISH");
            U1AgcAssertNoAstPatternMatch(capabilityRoots, "FOXGLOVE_GATEWAY_CAPABILITY_CLIENT_PUBLISH", RegexOptions.None);
        }

        /// <summary>
        /// Verifies Remote Gateway package metadata, README documentation, core asmdef isolation,
        /// native build and cloud acceptance Python scripts, and zero-allocation channel publish.
        /// </summary>
        [Fact]
        public void RemoteGatewayPackageDocsAndScriptsContractsHold()
        {
            using (var pkgDoc = StructuredConfigContract.LoadJsonDocument("Packages/backends/dev.terun.foxglove.gateway.win64/package.json"))
            {
                var description = pkgDoc.RootElement.GetProperty("description").GetString() ?? string.Empty;
                Assert.True(Regex.IsMatch(description, "Windows x64", RegexOptions.CultureInvariant));
            }

            var readme = MarkdownContractDocument.LoadRepositoryFile("Packages/backends/dev.terun.foxglove.gateway.win64/README.md");
            Assert.True(readme.HasInlineCodeToken("FOXGLOVE_DEVICE_TOKEN"));
            Assert.Contains(readme.ProseLines, line => Regex.IsMatch(line, "default-off", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            Assert.Contains(readme.ProseLines, line => Regex.IsMatch(line, "Foxglove Cloud", RegexOptions.CultureInvariant));
            Assert.Contains(readme.ProseLines, line => Regex.IsMatch(line, "outbound-only", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

            foreach (var asmdefPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Unity.FoxgloveSDK.asmdef",
                         "Packages/backends/dev.terun.foxglove/Editor/Unity.FoxgloveSDK.Editor.asmdef",
                     })
            {
                using (var doc = StructuredConfigContract.LoadJsonDocument(asmdefPath))
                {
                    var allStrings = U1AgcCollectJsonStrings(doc.RootElement);
                    Assert.NotEmpty(allStrings);
                    Assert.DoesNotContain(allStrings, s => Regex.IsMatch(s, "RemoteGateway", RegexOptions.CultureInvariant));
                }
            }

            var buildAst = StructuredConfigContract.InspectPythonModule("Scripts/remotegateway/build_foxglove_c_win64.py");
            Assert.NotEmpty(buildAst.Functions);
            foreach (var fn in buildAst.Functions)
            {
                Assert.DoesNotContain(fn.StringLiterals, s => Regex.IsMatch(s, @"cargo\s+build\s+--target-dir\s+Packages", RegexOptions.CultureInvariant));
            }
            foreach (var call in buildAst.Calls)
            {
                for (var i = 0; i + 1 < call.StringArgs.Count; i++)
                {
                    Assert.False(
                        string.Equals(call.StringArgs[i], "--target-dir", StringComparison.Ordinal)
                        && call.StringArgs[i + 1].StartsWith("Packages", StringComparison.Ordinal),
                        "Cargo build must not pass --target-dir inside Packages/.");
                }
            }

            var acceptAst = StructuredConfigContract.InspectPythonModule("Scripts/remotegateway/run_cloud_acceptance.py");
            Assert.NotEmpty(acceptAst.Functions);
            Assert.NotEmpty(acceptAst.AllStringLiterals);
            Assert.DoesNotContain(acceptAst.AllStringLiterals, s =>
                Regex.IsMatch(s, "--device-token", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                || Regex.IsMatch(s, "DeviceToken", RegexOptions.CultureInvariant));
            foreach (var fn in acceptAst.Functions)
            {
                Assert.DoesNotContain(fn.Args, a => Regex.IsMatch(a, "device.?token", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
                Assert.DoesNotContain(fn.StringLiterals, s =>
                    Regex.IsMatch(s, "--device-token", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                    || Regex.IsMatch(s, "DeviceToken", RegexOptions.CultureInvariant));
            }
            var acceptSource = File.ReadAllText(
                RoslynNegativeContractAssert.ResolveRepositoryFile("Scripts/remotegateway/run_cloud_acceptance.py"));
            U1AgcAssertArgparseCallsLiteralAndTokenFree(acceptSource);
            foreach (var badArgparseSource in new[]
                     {
                         "TOKEN_CLI_FLAG = '--' + 'device-token'\nparser.add_argument('-t', TOKEN_CLI_FLAG)\n",
                         "DeviceToken = '--device-' + 'token'\nparser.add_argument('-d', DeviceToken)\n",
                         "parser.add_argument(*flags)\n",
                         "parser.add_argument('--device-token')\n",
                     })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    U1AgcAssertArgparseCallsLiteralAndTokenFree(badArgparseSource));
            }
            foreach (var call in acceptAst.Calls)
            {
                Assert.DoesNotContain(call.StringArgs, s =>
                    Regex.IsMatch(s, "--device-token", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                    || Regex.IsMatch(s, "DeviceToken", RegexOptions.CultureInvariant));
            }

            var registryRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                GatewayRuntimeRoot + "/RemoteGatewayChannelRegistry.cs");
            var publishMethods = registryRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Publish"))
                .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword))
                    && string.Equals(m.ReturnType.ToString(), "bool", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(publishMethods);
            foreach (var publish in publishMethods)
            {
                Assert.DoesNotContain(publish.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>(),
                    arr => arr.Initializer.Expressions.Count == 1
                        && string.Equals(arr.Initializer.Expressions[0].ToString(), "logTimeNs", StringComparison.Ordinal));
                Assert.DoesNotContain(publish.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    arr => arr.Initializer != null
                        && arr.Initializer.Expressions.Count == 1
                        && string.Equals(arr.Initializer.Expressions[0].ToString(), "logTimeNs", StringComparison.Ordinal));
            }
        }

        /// <summary>
        /// Verifies Terun link.xml emitter grouping, FullDemo InputActions exclusion across scripts
        /// and documentation, and certificate pair staged-write isolation.
        /// </summary>
        [Fact]
        public void DemoSampleAssetsAndCertificateStagingContractsHold()
        {
            var codegenRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            Assert.NotEmpty(codegenRoots);
            foreach (var root in codegenRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ForEachVariableStatementSyntax>(), fe =>
                    string.Equals(fe.Expression.ToString(), "types", StringComparison.Ordinal)
                    && fe.Variable.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>()
                        .Select(v => v.Identifier.ValueText)
                        .SequenceEqual(new[] { "asm", "ns", "cn" }, StringComparer.Ordinal));
            }

            var syncAst = StructuredConfigContract.InspectPythonModule("Scripts/samples/sync_full_demo.py");
            Assert.NotEmpty(syncAst.Functions);
            foreach (var fn in syncAst.Functions)
            {
                Assert.DoesNotContain(fn.StringLiterals, s => Regex.IsMatch(s, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant));
            }
            foreach (var kv in syncAst.TopLevelStringConstants)
                Assert.DoesNotMatch(@"InputSystem_Actions\.inputactions", kv.Value);
            foreach (var kv in syncAst.TopLevelStringLists)
                Assert.DoesNotContain(kv.Value, s => Regex.IsMatch(s, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant));

            var assetContractsSource = File.ReadAllText(
                RoslynNegativeContractAssert.ResolveRepositoryFile("Scripts/package/validate_unity_package/asset_contracts.py"));
            U1AgcAssertPythonRequiredFullExcludesInputActions(assetContractsSource);
            foreach (var badFullDemoSource in new[]
                     {
                         "def check_sample_boundaries():\n"
                         + "    required_full = [full / 'a']\n"
                         + "    extra_required = [full / 'InputSystem_Actions.inputactions']\n"
                         + "    required_full = required_full + extra_required\n"
                         + "    forbidden_full = [full / 'InputSystem_Actions.inputactions']\n",
                         "def check_sample_boundaries():\n"
                         + "    extra = full / 'InputSystem_Actions.inputactions'\n"
                         + "    required_full = [full / 'a', extra]\n"
                         + "    forbidden_full = [full / 'InputSystem_Actions.inputactions']\n",
                         "def check_sample_boundaries():\n"
                         + "    required_full = [full / 'a']\n"
                         + "    required_full.append(full / 'InputSystem_Actions.inputactions')\n"
                         + "    forbidden_full = [full / 'InputSystem_Actions.inputactions']\n",
                     })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    U1AgcAssertPythonRequiredFullExcludesInputActions(badFullDemoSource));
            }

            var sampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/README.md");
            Assert.NotEmpty(sampleReadme.Headings);
            Assert.DoesNotContain(sampleReadme.ProseLines, l => Regex.IsMatch(l, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant));
            Assert.DoesNotContain(sampleReadme.InlineCodeTokens, t => Regex.IsMatch(t, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant));
            Assert.DoesNotContain(sampleReadme.Links, l => Regex.IsMatch(l.Target, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant));
            Assert.False(sampleReadme.HasCodeBlockLine(null, l => Regex.IsMatch(l, @"InputSystem_Actions\.inputactions", RegexOptions.CultureInvariant)));

            var certGenRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            Assert.NotEmpty(certGenRoots);
            RoslynNegativeContractAssert.AssertNoInvocation(
                certGenRoots,
                "WritePkcs12",
                inv => inv.ArgumentList.Arguments.Any(a => string.Equals(a.Expression.ToString(), "context.PfxPath", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoInvocation(
                certGenRoots,
                "Quote",
                inv => inv.ArgumentList.Arguments.Count == 1
                    && (string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "context.PfxPath", StringComparison.Ordinal)
                        || string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "context.RootCaPath", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoInvocation(
                certGenRoots,
                "WriteAllText",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "File", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a => string.Equals(a.Expression.ToString(), "context.RootCaPath", StringComparison.Ordinal)));
        }

        private static IReadOnlyList<CompilationUnitSyntax> U1AgcParseAllAcrossProfiles(IEnumerable<string> relativePaths)
        {
            var result = new List<CompilationUnitSyntax>();
            foreach (var path in relativePaths)
                result.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path));
            return result;
        }

        private static string[] U1AgcLoadAsmdefReferences(string relativePath)
        {
            using (var doc = StructuredConfigContract.LoadJsonDocument(relativePath))
            {
                Assert.True(doc.RootElement.TryGetProperty("references", out var refsProp));
                return refsProp.EnumerateArray()
                    .Select(e => e.GetString() ?? string.Empty)
                    .ToArray();
            }
        }

        private static List<string> U1AgcCollectJsonStrings(JsonElement element)
        {
            var values = new List<string>();
            void Visit(JsonElement node)
            {
                if (node.ValueKind == JsonValueKind.String)
                {
                    values.Add(node.GetString() ?? string.Empty);
                }
                else if (node.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in node.EnumerateArray())
                        Visit(item);
                }
                else if (node.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in node.EnumerateObject())
                        Visit(prop.Value);
                }
            }
            Visit(element);
            return values;
        }

        private static void U1AgcAssertNoAstPatternMatch(
            IEnumerable<CompilationUnitSyntax> roots,
            string pattern,
            RegexOptions options)
        {
            var regex = new Regex(pattern, options | RegexOptions.CultureInvariant);
            foreach (var root in roots)
            {
                foreach (var directive in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
                {
                    var name = directive.Name?.ToString() ?? string.Empty;
                    Assert.False(regex.IsMatch(name), "Forbidden using directive matching '" + pattern + "': " + name);
                }
                foreach (var token in root.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            regex.IsMatch(token.ValueText),
                            "Forbidden AST token matching '" + pattern + "': " + token.ValueText);
                    }
                }
            }
        }

        private static void U1AgcAssertArgparseCallsLiteralAndTokenFree(string pythonSource)
        {
            const string pyScript =
                "import ast, re, sys\n"
                + "tree = ast.parse(sys.stdin.buffer.read().decode('utf-8'))\n"
                + "found = 0\n"
                + "for node in ast.walk(tree):\n"
                + "    if not isinstance(node, ast.Call):\n"
                + "        continue\n"
                + "    is_add_arg = (\n"
                + "        (isinstance(node.func, ast.Name) and node.func.id == 'add_argument')\n"
                + "        or (isinstance(node.func, ast.Attribute) and node.func.attr == 'add_argument')\n"
                + "    )\n"
                + "    if not is_add_arg:\n"
                + "        continue\n"
                + "    found += 1\n"
                + "    if not node.args:\n"
                + "        raise AssertionError(f'add_argument at line {node.lineno} has no positional arguments')\n"
                + "    for arg in node.args:\n"
                + "        if not (isinstance(arg, ast.Constant) and isinstance(arg.value, str)):\n"
                + "            raise AssertionError(f'add_argument at line {node.lineno} uses non-literal positional arg: {type(arg).__name__}')\n"
                + "        if re.search(r'device.?token', arg.value, re.IGNORECASE) or 'DeviceToken' in arg.value:\n"
                + "            raise AssertionError(f'add_argument at line {node.lineno} exposes forbidden token flag: {arg.value}')\n"
                + "    for kw in node.keywords:\n"
                + "        if kw.arg is None:\n"
                + "            raise AssertionError(f'add_argument at line {node.lineno} uses **kwargs unpacking')\n"
                + "        if re.search(r'device.?token', kw.arg, re.IGNORECASE) or 'DeviceToken' in kw.arg:\n"
                + "            raise AssertionError(f'add_argument at line {node.lineno} has forbidden keyword: {kw.arg}')\n"
                + "        for sub in ast.walk(kw.value):\n"
                + "            if isinstance(sub, ast.Constant) and isinstance(sub.value, str):\n"
                + "                if re.search(r'device.?token', sub.value, re.IGNORECASE) or 'DeviceToken' in sub.value:\n"
                + "                    raise AssertionError(f'add_argument at line {node.lineno} has forbidden keyword value: {sub.value}')\n"
                + "assert found > 0, 'no add_argument() calls found'\n"
                + "print('OK')\n";

            U1AgcRunPythonAstProbe(pyScript, pythonSource, "Python argparse AST check failed");
        }

        private static void U1AgcAssertPythonRequiredFullExcludesInputActions(string pythonSource)
        {
            const string pyScript =
                "import ast, sys\n"
                + "MUTATING = {'append', 'extend', 'insert', '__iadd__'}\n"
                + "def is_static_full_path(expr):\n"
                + "    if isinstance(expr, ast.Constant) and isinstance(expr.value, str):\n"
                + "        return True\n"
                + "    if isinstance(expr, ast.Name) and expr.id == 'full':\n"
                + "        return True\n"
                + "    if isinstance(expr, ast.BinOp) and isinstance(expr.op, ast.Div):\n"
                + "        return is_static_full_path(expr.left) and is_static_full_path(expr.right)\n"
                + "    return False\n"
                + "tree = ast.parse(sys.stdin.buffer.read().decode('utf-8'))\n"
                + "fn = next((n for n in tree.body if isinstance(n, ast.FunctionDef) and n.name == 'check_sample_boundaries'), None)\n"
                + "assert fn is not None, 'check_sample_boundaries not found'\n"
                + "aliases = {'required_full'}\n"
                + "changed = True\n"
                + "while changed:\n"
                + "    changed = False\n"
                + "    for node in ast.walk(fn):\n"
                + "        if isinstance(node, ast.Assign) and isinstance(node.value, ast.Name) and node.value.id in aliases:\n"
                + "            for t in node.targets:\n"
                + "                if isinstance(t, ast.Name) and t.id not in aliases:\n"
                + "                    aliases.add(t.id); changed = True\n"
                + "        elif isinstance(node, ast.AnnAssign) and isinstance(node.value, ast.Name) and node.value.id in aliases and isinstance(node.target, ast.Name) and node.target.id not in aliases:\n"
                + "            aliases.add(node.target.id); changed = True\n"
                + "req_assign_count, found_forbid = 0, False\n"
                + "for node in ast.walk(fn):\n"
                + "    if isinstance(node, (ast.Assign, ast.AnnAssign)):\n"
                + "        targets = node.targets if isinstance(node, ast.Assign) else [node.target]\n"
                + "        if any(isinstance(t, ast.Name) and t.id == 'required_full' for t in targets):\n"
                + "            req_assign_count += 1\n"
                + "            if not isinstance(node.value, (ast.List, ast.Tuple)):\n"
                + "                raise AssertionError('required_full must be initialized directly from a list or tuple literal')\n"
                + "            for elt in node.value.elts:\n"
                + "                if not is_static_full_path(elt):\n"
                + "                    raise AssertionError(f'required_full contains non-static path element: {ast.dump(elt)}')\n"
                + "                for sub in ast.walk(elt):\n"
                + "                    if isinstance(sub, ast.Constant) and isinstance(sub.value, str) and 'InputSystem_Actions.inputactions' in sub.value:\n"
                + "                        raise AssertionError('required_full must not reference InputSystem_Actions.inputactions')\n"
                + "        if any(isinstance(t, ast.Subscript) and isinstance(t.value, ast.Name) and t.value.id in aliases for t in targets):\n"
                + "            raise AssertionError('required_full must not be mutated via subscript assignment')\n"
                + "        if any(isinstance(t, ast.Name) and t.id == 'forbidden_full' for t in targets) and node.value is not None:\n"
                + "            if any(isinstance(sub, ast.Constant) and isinstance(sub.value, str) and 'InputSystem_Actions.inputactions' in sub.value for sub in ast.walk(node.value)):\n"
                + "                found_forbid = True\n"
                + "    elif isinstance(node, ast.AugAssign) and isinstance(node.target, ast.Name) and node.target.id in aliases:\n"
                + "        raise AssertionError('required_full must not be mutated via augmented assignment')\n"
                + "    elif isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and isinstance(node.func.value, ast.Name) and node.func.value.id in aliases and node.func.attr in MUTATING:\n"
                + "        raise AssertionError(f'required_full must not be mutated via .{node.func.attr}()')\n"
                + "assert req_assign_count == 1, f'expected exactly one required_full assignment, found {req_assign_count}'\n"
                + "assert found_forbid, 'forbidden_full InputSystem_Actions guard not found'\n"
                + "print('OK')\n";

            U1AgcRunPythonAstProbe(pyScript, pythonSource, "Python required_full AST check failed");
        }

        private static void U1AgcRunPythonAstProbe(string pyScript, string pythonSource, string failurePrefix)
        {
            var python = U1AgcLocatePythonExecutable();
            var psi = new ProcessStartInfo(python)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(pyScript);
            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                var utf8Bytes = System.Text.Encoding.UTF8.GetBytes(pythonSource);
                proc.StandardInput.BaseStream.Write(utf8Bytes, 0, utf8Bytes.Length);
                proc.StandardInput.BaseStream.Flush();
                proc.StandardInput.Close();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python AST probe timed out after 30000 ms.");
                }
                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0 && string.Equals(stdout.Trim(), "OK", StringComparison.Ordinal),
                    failurePrefix + ": " + stderr);
            }
        }

        private static string U1AgcLocatePythonExecutable()
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo(candidate)
                    {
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
