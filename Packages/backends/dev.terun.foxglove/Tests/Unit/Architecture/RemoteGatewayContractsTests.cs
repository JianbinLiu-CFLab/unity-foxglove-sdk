// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Consolidated Architecture contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Domain", "Architecture")]
    public sealed class RemoteGatewayContractsTests
    {
        /// <summary>
        /// Verifies Phase171 Remote Access Gateway package metadata, docs/notices, core dependency isolation,
        /// mirror/controller/capability/callback AST boundaries, and registry wiring.
        /// </summary>
        [Fact]
        public void RemoteGatewayPackageBoundaryAndSecurityContractsHold()
        {
            using (var gwPkg = StructuredConfigContract.LoadJsonDocument(
                "Packages/backends/dev.terun.foxglove.gateway.win64/package.json"))
            {
                var root = gwPkg.RootElement;
                Assert.Equal("dev.terun.foxglove.gateway.win64", root.GetProperty("name").GetString());
                Assert.True(root.GetProperty("dependencies").TryGetProperty("dev.terun.foxglove", out _));
                Assert.Contains("Windows x64", root.GetProperty("description").GetString() ?? string.Empty, StringComparison.Ordinal);
            }

            var gwReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove.gateway.win64/README.md");
            var gwReadmeLines = B4B2AllDocLines(gwReadme);
            B4B2AssertContainsLine(gwReadmeLines, "disabled by default", StringComparison.OrdinalIgnoreCase);
            B4B2AssertContainsLine(gwReadmeLines, "Foxglove Cloud", StringComparison.Ordinal);
            B4B2AssertContainsLine(gwReadmeLines, "Windows x64", StringComparison.Ordinal);

            var gwNotices = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove.gateway.win64/THIRD_PARTY_NOTICES.md");
            var gwNoticeLines = B4B2AllDocLines(gwNotices);
            B4B2AssertContainsLine(gwNoticeLines, "foxglove-sdk", StringComparison.OrdinalIgnoreCase);
            B4B2AssertContainsLine(gwNoticeLines, "LiveKit", StringComparison.OrdinalIgnoreCase);

            using (var coreAsmdef = StructuredConfigContract.LoadJsonDocument(
                "Packages/backends/dev.terun.foxglove/Runtime/Unity.FoxgloveSDK.asmdef"))
            {
                Assert.DoesNotContain("RemoteGateway", coreAsmdef.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            foreach (var corePath in new[]
            {
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs",
            })
            {
                var coreRoots = B4B2ParseWithPartials(corePath);
                B4B2AssertNoSymbolOrLiteralContaining(coreRoots, "RemoteGateway", StringComparison.Ordinal);
            }

            var mirrorRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/RemoteGatewayMirrorSink.cs");
            B4B2AssertNoSymbolOrLiteralContaining(mirrorRoots, "IFoxgloveTransport", StringComparison.Ordinal);

            var handleRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/Native/RemoteGatewayHandle.cs");
            foreach (var root in handleRoots)
            {
                var legacyUnqualifiedProp = root.DescendantNodes()
                    .OfType<PropertyDeclarationSyntax>()
                    .Where(p => string.Equals(p.Identifier.ValueText, "ConnectionStatus", StringComparison.Ordinal)
                                && string.Equals(p.Type.ToString(), "FoxgloveConnectionStatus", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(legacyUnqualifiedProp);
            }

            var eventQueueRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/RemoteGatewayEventQueue.cs");
            foreach (var root in eventQueueRoots)
            {
                var legacyFactory = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "ConnectionStatus", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(legacyFactory);
            }

            var controllerRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/FoxgloveRemoteGatewayController.cs");
            B4B2AssertNoSymbolOrLiteralContaining(controllerRoots, "_deviceToken", StringComparison.Ordinal);
            B4B2AssertNoThreadPoolQueueUserWorkItem(controllerRoots);

            var policyRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/RemoteGatewayCapabilityPolicy.cs");
            B4B2AssertNoSymbolOrLiteralContaining(policyRoots, "FOXGLOVE_GATEWAY_CAPABILITY_CLIENT_PUBLISH", StringComparison.Ordinal);

            var callbackRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/Native/RemoteGatewayCallbacks.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(callbackRoots, "UnityEngine");
            B4B2AssertNoSymbolOrLiteralContaining(callbackRoots, "UnityEngine", StringComparison.Ordinal);
        }

        [Fact]
        public void RemoteGatewayPackageAndBoundaryContracts()
        {
            const string pkgRoot = "Packages/backends/dev.terun.foxglove.gateway.win64";
            using (var asmdef = JsonDocument.Parse(File.ReadAllBytes(RepoPath(pkgRoot + "/Runtime/Unity.FoxgloveSDK.RemoteGateway.asmdef"))))
            {
                Assert.Equal("Unity.FoxgloveSDK.RemoteGateway", asmdef.RootElement.GetProperty("name").GetString());
                var references = asmdef.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Unity.FoxgloveSDK", references);
                var platforms = asmdef.RootElement.GetProperty("includePlatforms").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Editor", platforms);
                Assert.Contains("WindowsStandalone64", platforms);
            }

            using (var manifest = JsonDocument.Parse(File.ReadAllBytes(RepoPath(pkgRoot + "/Runtime/Plugins/Windows/x86_64/foxglove-gateway-native-artifact.json"))))
            {
                Assert.Equal("remote-access", manifest.RootElement.GetProperty("features").GetString());
                Assert.False(string.IsNullOrWhiteSpace(manifest.RootElement.GetProperty("sha256").GetString()));
                Assert.Equal(JsonValueKind.Array, manifest.RootElement.GetProperty("sideDependencies").ValueKind);
                Assert.True(manifest.RootElement.GetProperty("sideDependencies").GetArrayLength() > 0);
                Assert.Contains("intentionally not committed", manifest.RootElement.GetProperty("notes").GetString() ?? string.Empty, StringComparison.Ordinal);
            }

            AssertPythonRegressionPinned(ScriptContractTestPath, ScriptContractTestSha256);

            var mirrorContract = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Routing/FoxgloveMirrorSink.cs");
            Assert.Contains(mirrorContract.DescendantNodes().OfType<InterfaceDeclarationSyntax>(),
                i => i.Identifier.ValueText == "IFoxgloveMirrorSink" && i.Modifiers.Any(SyntaxKind.PublicKeyword));

            var native = ParseCSharp(pkgRoot + "/Runtime/Native/RemoteGatewayNativeMethods.cs");
            AssertDllImportEntryPoint(native, "GatewayStart", "foxglove_gateway_start");
            AssertDllImportEntryPoint(native, "GatewayStop", "foxglove_gateway_stop");
            AssertDllImportEntryPoint(native, "ChannelLog", "foxglove_channel_log");

            var handle = ParseCSharp(pkgRoot + "/Runtime/Native/RemoteGatewayHandle.cs");
            var defaultCtor = handle.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.ParameterList.Parameters.Count == 0);
            Assert.NotNull(defaultCtor);
            Assert.Contains(defaultCtor!.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_stop" && a.Right.ToString() == "RemoteGatewayNativeMethods.GatewayStop");
            var ptrCtor = handle.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.ParameterList.Parameters.Count == 1
                    && c.ParameterList.Parameters[0].Type?.ToString() == "IntPtr");
            Assert.NotNull(ptrCtor);
            Assert.NotNull(ptrCtor!.Initializer);
            Assert.Contains(ptrCtor.Initializer!.ArgumentList.Arguments,
                arg => arg.Expression.ToString() == "RemoteGatewayNativeMethods.GatewayStop");
            var releaseHandle = GetMethod(handle, "ReleaseHandle");
            Assert.Contains(releaseHandle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_stop"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "handle");

            var callbacks = ParseCSharp(pkgRoot + "/Runtime/Native/RemoteGatewayCallbacks.cs");
            Assert.Contains(callbacks.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "RemoteGatewayEventQueue"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_queue"));
            var onStatus = GetMethod(callbacks, "OnConnectionStatusChanged");
            Assert.Contains(onStatus.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "callbacks.Enqueue"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax evt
                    && evt.Expression.ToString() == "RemoteGatewayEvent.ConnectionStatusChanged");
            var onMessage = GetMethod(callbacks, "OnMessageData");
            Assert.Contains(onMessage.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "MonoPInvokeCallback"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Count == 1
                    && a.ArgumentList.Arguments[0].Expression.ToString() == "typeof(RemoteGatewayNativeMethods.MessageDataCallback)");

            var dispose = GetMethod(callbacks, "Dispose");
            var exchangeIf = dispose.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => s.Condition is BinaryExpressionSyntax b
                    && b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "Interlocked.Exchange"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "_disposed"
                    && inv.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "1"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any());
            var freeIf = dispose.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => s.Condition.ToString() == "_selfHandle.IsAllocated"
                    && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.Expression.ToString() == "_selfHandle.Free"
                            && inv.ArgumentList.Arguments.Count == 0));
            Assert.NotNull(exchangeIf);
            Assert.NotNull(freeIf);
            Assert.True(exchangeIf!.Span.End < freeIf!.SpanStart,
                "RemoteGatewayCallbacks.Dispose must atomically latch _disposed before freeing _selfHandle.");

            foreach (var guardedName in new[] { "Enqueue", "ThrowIfDisposed" })
            {
                var guarded = GetMethod(callbacks, guardedName);
                Assert.Contains(guarded.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "Volatile.Read"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "_disposed");
            }

            var getParams = GetMethod(callbacks, "OnGetParameters");
            Assert.Contains(getParams.DescendantNodes().OfType<ReturnStatementSyntax>(), r => r.Expression?.ToString() == "IntPtr.Zero");

            var setParams = GetMethod(callbacks, "OnSetParameters");
            Assert.Contains(setParams.DescendantNodes().OfType<ReturnStatementSyntax>(), r => r.Expression?.ToString() == "IntPtr.Zero");

            var controller = ParseCSharp(pkgRoot + "/Runtime/FoxgloveRemoteGatewayController.cs");
            var stopGateway = GetMethod(controller, "StopGateway");
            var handleTry = stopGateway.DescendantNodes().OfType<TryStatementSyntax>()
                .FirstOrDefault(t => t.Block.Statements.Any(st => st.ToString() == "handle?.Dispose();")
                    && t.Finally != null
                    && t.Finally.DescendantNodes().OfType<ExpressionStatementSyntax>().Any(st => st.ToString() == "callbacks?.Dispose();")
                    && t.Finally.DescendantNodes().OfType<ExpressionStatementSyntax>().Any(st => st.ToString() == "_events = null;"));
            Assert.NotNull(handleTry);
            var callbacksStmt = handleTry!.Finally!.DescendantNodes().OfType<ExpressionStatementSyntax>()
                .First(st => st.ToString() == "callbacks?.Dispose();");
            var eventsStmt = handleTry.Finally.DescendantNodes().OfType<ExpressionStatementSyntax>()
                .First(st => st.ToString() == "_events = null;");
            Assert.True(callbacksStmt.Span.End < eventsStmt.SpanStart,
                "StopGateway must dispose callbacks before clearing _events.");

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

        private static void B4B2AssertNoThreadPoolQueueUserWorkItem(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "QueueUserWorkItem",
                node => node is MemberAccessExpressionSyntax ma
                        && B4B2IsTypeReceiver(ma.Expression, "ThreadPool"));
        }

        private static bool B4B2IsTypeReceiver(ExpressionSyntax expr, string simpleTypeName)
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

        private static IReadOnlyList<CompilationUnitSyntax> B4B2ParseWithPartials(string primaryRelativePath)
        {
            var rootDir = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var parentDir = string.Equals(Path.GetFileName(dir), stem, StringComparison.Ordinal)
                    ? Path.GetDirectoryName(dir)
                    : null;
                if (!string.IsNullOrEmpty(parentDir))
                {
                    foreach (var sibling in Directory.GetFiles(parentDir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                        .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                        .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(rootDir, part).Replace('\\', '/');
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

        private static void B4B2AssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private static IReadOnlyList<string> B4B2AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B4B2AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }

        private const string ScriptContractTestPath = "Scripts/smoke/ros2/regression_checks/test_gateway_and_governance_script_contracts.py";

        private const string ScriptContractTestSha256 = "0cfbaaa1faf4e5a9f0b8cd112b668b25a63336480f0f833011b87aad754ab4c9";

        private static void AssertDllImportEntryPoint(SyntaxNode root, string methodName, string entryPoint)
        {
            var method = GetMethod(root, methodName);
            Assert.Contains(method.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "DllImport"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Any(arg =>
                        arg.NameEquals?.Name.Identifier.ValueText == "EntryPoint"
                        && IsStringLiteral(arg.Expression, entryPoint)));
        }

        private static void AssertPythonRegressionPinned(string relativePath, string expectedLfSha256)
        {
            var fullPath = RepoPath(relativePath);
            Assert.True(File.Exists(fullPath), "Missing pinned Python regression test: " + relativePath);
            var raw = File.ReadAllBytes(fullPath);
            var normalized = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n')
                    continue;
                normalized.Add(raw[i]);
            }
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
        }

        private static bool IsStringLiteral(ExpressionSyntax expression, string expected)
            => expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode ParseCSharp(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = RepoPath(relativePath);
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }

        private const string GatewayRuntimeRoot = "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime";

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
