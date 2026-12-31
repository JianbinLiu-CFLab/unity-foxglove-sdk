// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Consolidated Architecture contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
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
    public sealed class BridgeSidecarBoundaryContractsTests
    {
        [Fact]
        public void Ros2BridgePublisherTcpSidecarAndHealthDrawerNegativeContractsHold()
        {
            var publisherTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgePublisher.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(publisherTrees, "Ros2BridgeFrame");
            Assert.True(
                publisherTrees.SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    .Any(inv => IsMethodName(inv, "CreateOwned")),
                "Ros2BridgePublisher must construct frames via Ros2BridgeFrame.CreateOwned.");

            var tcpTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTcpClient.cs");
            var frameWriterCalls = tcpTrees
                .SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => IsMethodName(inv, "Write")
                    && inv.Expression is MemberAccessExpressionSyntax access
                    && IsTypeReceiverName(access.Expression, "Ros2BridgeFrameWriter"))
                .ToArray();
            Assert.NotEmpty(frameWriterCalls);
            foreach (var call in frameWriterCalls)
            {
                Assert.True(call.ArgumentList.Arguments.Count >= 2,
                    "Ros2BridgeTcpClient must use streaming Ros2BridgeFrameWriter.Write(frame, stream).");
            }

            var socketSendCalls = tcpTrees
                .SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => IsMethodName(inv, "Send")
                    && inv.Expression is MemberAccessExpressionSyntax access
                    && string.Equals(access.Expression.ToString(), "socket", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(socketSendCalls);
            foreach (var call in socketSendCalls)
            {
                var firstArg = call.ArgumentList.Arguments.FirstOrDefault()?.Expression as IdentifierNameSyntax;
                Assert.False(
                    firstArg != null && string.Equals(firstArg.Identifier.ValueText, "bytes", StringComparison.Ordinal),
                    "Ros2BridgeTcpClient must not send a materialized byte[] buffer directly via socket.Send(bytes, ...).");
            }

            VerifySidecarCppStreamingContracts();

            var healthTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2Bridge/Ros2BridgeHealthDrawer.cs");
            var cancelMethods = healthTrees
                .SelectMany(t => RoslynNegativeContractAssert.FindMethodsByName(t, "CancelHealthCheck"))
                .ToArray();
            Assert.NotEmpty(cancelMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(cancelMethods, "Dispose");
        }

        [Fact]
        public void CppSidecarQosAndBridgeProviderContracts()
        {
            // Structured token-sequence verification over comment-stripped C++ sidecar QoS validation & publisher creation (96E-1..7).
            var modelsPath = Path.Combine(TestSources.RepoRoot, "Tools", "ros2_bridge", "unity2foxglove_ros2_bridge", "src", "unity2foxglove_ros2_bridge", "PublisherContract.inl");
            var publisherPath = Path.Combine(TestSources.RepoRoot, "Tools", "ros2_bridge", "unity2foxglove_ros2_bridge", "src", "unity2foxglove_ros2_bridge", "PublisherRuntime.inl");
            var validateQosTokens = ExtractCppContractFunctionTokens(modelsPath, "void", "validate_qos_contract", "(");
            Assert.True(FindCppContractTokenSequence(validateQosTokens, "frame", ".", "profile", "!=", "\"default\"") >= 0
                && FindCppContractTokenSequence(validateQosTokens, "frame", ".", "profile", "!=", "\"sensor_data\"") >= 0
                && FindCppContractTokenSequence(validateQosTokens, "frame", ".", "profile", "!=", "\"system_default\"") >= 0);
            Assert.True(FindCppContractTokenSequence(validateQosTokens, "frame", ".", "reliability", "!=", "\"system_default\"") >= 0
                && FindCppContractTokenSequence(validateQosTokens, "frame", ".", "reliability", "!=", "\"reliable\"") >= 0
                && FindCppContractTokenSequence(validateQosTokens, "frame", ".", "reliability", "!=", "\"best_effort\"") >= 0);
            Assert.True(FindCppContractTokenSequence(validateQosTokens, "frame", ".", "durability", "!=", "\"system_default\"") >= 0
                && FindCppContractTokenSequence(validateQosTokens, "frame", ".", "durability", "!=", "\"volatile\"") >= 0
                && FindCppContractTokenSequence(validateQosTokens, "frame", ".", "durability", "!=", "\"transient_local\"") >= 0);
            Assert.True(FindCppContractTokenSequence(validateQosTokens, "frame", ".", "history", "!=", "\"system_default\"") >= 0
                && FindCppContractTokenSequence(validateQosTokens, "frame", ".", "history", "!=", "\"keep_last\"") >= 0
                && FindCppContractTokenSequence(validateQosTokens, "frame", ".", "history", "!=", "\"keep_all\"") >= 0);
            Assert.True(FindCppContractTokenSequence(validateQosTokens, "frame", ".", "history", "==", "\"keep_last\"") >= 0
                && FindCppContractTokenSequence(validateQosTokens, "frame", ".", "depth", "<", "1U") >= 0
                && FindCppContractTokenSequence(validateQosTokens, "frame", ".", "depth", "!=", "0") >= 0);

            var makeQosTokens = ExtractCppContractFunctionTokens(modelsPath, "rclcpp", "::", "QoS", "make_qos", "(");
            var validateCallIdx = FindCppContractTokenSequence(makeQosTokens, "validate_qos_contract", "(", "frame", ")", ";");
            var baseProfileIdx = FindCppContractTokenSequence(makeQosTokens, "qos_profile_for", "(", "frame", ")");
            Assert.True(validateCallIdx >= 0 && baseProfileIdx > validateCallIdx,
                "make_qos must invoke validate_qos_contract(frame) before constructing rclcpp::QoS.");

            var prepareTokens = ExtractCppContractFunctionTokens(publisherPath, "PublisherContractDisposition", "prepare", "(");
            var makeQosIdx = FindCppContractTokenSequence(prepareTokens, "auto", "qos", "=", "make_qos", "(", "frame", ")", ";");
            var factoryIdx = FindCppContractTokenSequence(prepareTokens, "publisher_factory_", "(", "frame", ".", "topic", ",", "frame", ".", "schema_name", ",", "qos", ")");
            var logIdx = FindCppContractTokenSequence(prepareTokens, "\"profile=%s reliability=%s durability=%s history=%s depth=%u\"");
            Assert.True(makeQosIdx >= 0 && factoryIdx > makeQosIdx && logIdx > factoryIdx,
                "PublisherRuntime.inl prepare() must construct QoS, invoke publisher_factory_, and log full QoS details in order.");

            // Verify matching real C++ gtests remain registered in U2R2 C++ native gtest suite.
            var protoTestPath = Path.Combine(TestSources.RepoRoot, "Tools", "ros2_bridge", "unity2foxglove_ros2_bridge", "test", "test_bridge_smoke", "ProtocolContractTests.inl");
            var transportTestPath = Path.Combine(TestSources.RepoRoot, "Tools", "ros2_bridge", "unity2foxglove_ros2_bridge", "test", "test_bridge_smoke", "TransportIntegrationTests.inl");
            var pubTestPath = Path.Combine(TestSources.RepoRoot, "Tools", "ros2_bridge", "unity2foxglove_ros2_bridge", "test", "test_bridge_smoke", "PublisherContractTests.inl");
            var gtestTokens = TokenizeCppContractSource(File.ReadAllText(protoTestPath));
            gtestTokens.AddRange(TokenizeCppContractSource(File.ReadAllText(transportTestPath)));
            gtestTokens.AddRange(TokenizeCppContractSource(File.ReadAllText(pubTestPath)));
            foreach (var testName in new[]
            {
                "RejectsInvalidQosProfile",
                "RejectsInvalidQosReliability",
                "RejectsInvalidQosDurability",
                "RejectsInvalidQosHistory",
                "RejectsNonPositiveKeepLastDepth",
                "RejectsNonzeroDepthForNonKeepLastHistory",
                "PublisherReuseSignatureCapturesSchemaAndEveryQosField",
                "PublisherContractRegistryRejectsSchemaAndEveryQosConflictWithoutMutation",
                "PreparePublisherConflictReturnsErrorWithoutReplacingPreparedPublisher",
            })
            {
                Assert.True(FindCppContractTokenSequence(gtestTokens, "TEST", "(", "Unity2FoxgloveRos2BridgeProtocol", ",", testName, ")") >= 0,
                    "Expected C++ gtest case missing: " + testName);
            }

            // C# Bridge Provider QoS resolution and owned-frame enqueue (96D-1..4, 96F-1..6).
            var providerSessionRoot = ParseContractCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.Session.cs");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "ResolveQos");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "PreparePublisher");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "CreateOwned");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "TryEnqueue");

            var dataTransportEditor = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.DataTransport.cs");
            Assert.Contains(dataTransportEditor.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "DrawTerunTransportProviderExtensions");
        }

        /// <summary>
        /// Verifies ROS2 Bridge sidecar health ping/pong separation, Inspector drawer ownership,
        /// immutable progress callback options, EditorPrefs persistence, and CLI option wiring.
        /// </summary>
        [Fact]
        public void Ros2BridgeHealthSidecarInspectorAndCliContractsHold()
        {
            const string bridgeSrc = "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src";
            var protocolLines = File.ReadAllLines(ResolveRepoFile(bridgeSrc + "/u2r2_protocol.cpp"));
            var sessionLines = File.ReadAllLines(ResolveRepoFile(bridgeSrc + "/unity2foxglove_ros2_bridge/SessionWriter.inl"));
            var dispatchLines = File.ReadAllLines(ResolveRepoFile(bridgeSrc + "/unity2foxglove_ros2_bridge/ProtocolDispatch.inl"))
                .Concat(File.ReadAllLines(ResolveRepoFile(bridgeSrc + "/unity2foxglove_ros2_bridge/SessionWorkers.inl")))
                .ToArray();

            AssertLinesContain(protocolLines, "\"health_ping\"", "\"unsupported_protocol\"");
            AssertLinesContain(sessionLines, "read_raw_frame(", "parse_publish_frame(", "handle_health_ping(");
            AssertLinesContain(dispatchLines, "read_raw_frame(", "parse_publish_frame(", "handle_health_ping(", "\"health_pong\"");

            var parsePublishLines = ExtractCppFunctionLines(
                bridgeSrc + "/unity2foxglove_ros2_bridge/WireFraming.inl",
                "BridgeFrame parse_publish_frame(");
            AssertLinesContain(parsePublishLines, "if (raw.payload.empty())", "\"reject frame: invalid payload length\"");

            var pongOkLines = ExtractCppFunctionLines(
                bridgeSrc + "/unity2foxglove_ros2_bridge/PublisherRuntime.inl",
                "void write_health_pong_ok(");
            AssertLinesContain(pongOkLines, "\"health_pong\"");

            var handlePingLines = ExtractCppFunctionLines(
                bridgeSrc + "/unity2foxglove_ros2_bridge/PublisherRuntime.inl",
                "void handle_health_ping(");
            AssertLinesContain(handlePingLines, "\"unsupported_protocol\"", "write_health_pong_ok(fd, request_id)");
            Assert.False(
                handlePingLines.Any(line => line.IndexOf("create_generic_publisher", StringComparison.Ordinal) >= 0),
                "handle_health_ping must not call create_generic_publisher");

            var providerDrawer = ParseSyntax(
                "Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2BridgeProviderDrawer.cs",
                EditorSymbols);
            var healthField = FindFieldVar(providerDrawer, "_healthDrawer");
            var healthDecl = (FieldDeclarationSyntax)healthField.Parent.Parent;
            Assert.Contains(healthDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(healthDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(healthDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("Ros2BridgeHealthDrawer", healthDecl.Declaration.Type.ToString());
            var providerDraw = FindDeclaredMethod(providerDrawer, "Draw");
            Assert.Contains(providerDraw.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_healthDrawer.Draw"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "providerObject");

            var healthDrawer = ParseSyntax(
                "Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2Bridge/Ros2BridgeHealthDrawer.cs",
                EditorSymbols);
            var healthLiterals = CollectStringLiterals(healthDrawer);
            Assert.Contains("ROS2 Bridge Health", healthLiterals);
            Assert.Contains("Check ROS2 Bridge", healthLiterals);
            Assert.Contains("Choose ros2", healthLiterals);

            var startCheck = FindDeclaredMethod(healthDrawer, "StartHealthCheck");
            Assert.Contains(startCheck.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Task.Run");
            Assert.Contains(startCheck.DescendantNodes().OfType<ArgumentSyntax>(),
                arg => arg.NameColon != null
                    && arg.NameColon.Name.Identifier.ValueText == "progress"
                    && arg.Expression is SimpleLambdaExpressionSyntax lambda
                    && lambda.Parameter.Identifier.ValueText == "progress");

            var editorPrefs = ParseSyntax(
                "Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2Bridge/Ros2BridgeEditorPrefs.cs",
                EditorSymbols);
            Assert.Contains(editorPrefs.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "EditorPrefs");

            var healthOptions = ParseSyntax(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthOptions.cs",
                Array.Empty<string>());
            var progressProp = healthOptions.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .First(p => p.Identifier.ValueText == "Progress");
            Assert.Contains(progressProp.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.DoesNotContain(progressProp.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("Action<Ros2BridgeHealthProgress>", progressProp.Type.ToString());
            Assert.NotNull(progressProp.AccessorList);
            Assert.Single(progressProp.AccessorList.Accessors);
            Assert.True(progressProp.AccessorList.Accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration));
        }

        [Fact]
        public void BridgeSchedulerAndSidecarContracts()
        {
            var admissionRoot = ParseCSharp(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeOutboundScheduler.Admission.cs");
            var prepare = Assert.Single(admissionRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PrepareEnqueue");
            var measureAssign = Assert.Single(
                prepare.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "measurement"
                     && a.Right is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "Ros2BridgeFrameWriter.Measure"
                     && inv.ArgumentList.Arguments.Count == 1
                     && inv.ArgumentList.Arguments[0].ToString() == "frame");
            var sizeCreate = Assert.Single(
                prepare.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "U2R2FrameSize.Create"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "_limits"
                     && i.ArgumentList.Arguments[1].ToString() == "checked((ulong)measurement.HeaderBytes)"
                     && i.ArgumentList.Arguments[2].ToString() == "checked((ulong)measurement.PayloadBytes)");
            Assert.True(measureAssign.Span.End < sizeCreate.SpanStart);
            var oversizeReturns = prepare.DescendantNodes().OfType<CatchClauseSyntax>()
                .SelectMany(c => c.Block.DescendantNodes().OfType<ReturnStatementSyntax>())
                .Where(r => r.Expression?.ToString() == "Ros2BridgeOutboundEnqueueDisposition.Oversize")
                .ToArray();
            Assert.True(oversizeReturns.Length >= 2, "Expected Oversize return in both ArgumentException and capacity_exceeded catch blocks.");

            var modelsTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/BridgeModels.inl");
            var optionsTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/BridgeOptions.inl");
            Assert.True(FindTokenSequence(modelsTokens, "class", "ScopedFd") >= 0);
            Assert.True(FindTokenSequence(modelsTokens, "~", "ScopedFd", "(", ")") >= 0);
            var parseArgsTokens = ExtractCppFunctionTokens(optionsTokens, "parse_args");
            Assert.Contains(parseArgsTokens, t => t.IsStringLiteral && t.Text == "--port must be an integer in 1..65535");

            var mainFileTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp");
            var mainTokens = ExtractCppFunctionTokens(mainFileTokens, "main");
            Assert.True(FindTokenSequence(mainTokens, "ScopedFd", "listen_fd", "(") >= 0);
            Assert.True(FindTokenSequence(mainTokens, "ScopedFd", "candidate", "(", "accepted", ".", "fd", ")") >= 0);
            Assert.True(FindTokenSequence(mainTokens, "std", "::", "make_shared", "<", "ScopedFd", ">", "(", "candidate", ".", "release", "(", ")", ")") >= 0);
            var factoryIdx = FindTokenSequence(
                mainTokens, "const", "BridgeGenerationFactory", "generation_factory", "=", "make_generation_factory", "(", "ros_owner");
            var processCallIdx = FindTokenSequence(mainTokens, "process_owned_client", "(");
            Assert.True(factoryIdx >= 0 && processCallIdx > factoryIdx);

            var dispatchTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/SessionWorkers.inl");
            var generationFactoryTokens = ExtractCppFunctionTokens(dispatchTokens, "make_generation_factory");
            Assert.True(FindTokenSequence(
                generationFactoryTokens, "return", "std", "::", "make_unique", "<", "BridgeNode", ">", "(", "ros_owner", ".", "require_node") >= 0);

            var ownedClientTokens = ExtractCppFunctionTokens(dispatchTokens, "process_owned_client");
            var ownershipIdx = FindTokenSequence(
                ownedClientTokens,
                "bridge_runtime", "::", "GenerationOwnership", "generation", "(", "std", "::", "move", "(", "*", "data_lease", ")", ")");
            var adoptIdx = FindTokenSequence(
                ownedClientTokens,
                "generation", ".", "adopt_entities", "(", "generation_factory", "(", ")", ")");
            Assert.True(ownershipIdx >= 0 && adoptIdx > ownershipIdx);

            var processClientTokens = ExtractCppFunctionTokens(dispatchTokens, "process_client");
            Assert.Contains(processClientTokens, t => t.IsStringLiteral && t.Text == "reject frame: missing or invalid op");
            Assert.True(FindTokenSequence(processClientTokens, "read_raw_frame", "(", "client_fd", ",", "node", ")") >= 0);
            Assert.True(FindTokenSequence(processClientTokens, "rclcpp", "::", "spin_some", "(", "node", ")", ";") >= 0);

            var framingTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/WireFraming.inl");
            var readExactIntoTokens = ExtractCppFunctionTokens(framingTokens, "read_exact_into");
            Assert.True(FindTokenSequence(readExactIntoTokens, "const", "rclcpp", "::", "Node", "::", "SharedPtr", "&", "node") >= 0);
            Assert.True(FindTokenSequence(readExactIntoTokens, "if", "(", "node", ")", "{", "rclcpp", "::", "spin_some", "(", "node", ")", ";", "}") >= 0);
            var readRawTokens = ExtractCppFunctionTokens(framingTokens, "read_raw_frame");
            Assert.True(FindTokenSequence(readRawTokens, "read_exact", "(", "fd", ",") >= 0);
            Assert.True(FindTokenSequence(framingTokens, "bool", "read_exact", "(", "SocketHandle", "fd", ",") >= 0);
            Assert.Contains(framingTokens, t => t.IsStringLiteral && t.Text == "reject frame: topic must not contain newline");
            Assert.Contains(framingTokens, t => t.IsStringLiteral && t.Text == "reject frame: topic contains invalid ROS 2 characters");

            var sessionTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/SessionWriter.inl");
            Assert.Contains(sessionTokens, t => t.IsStringLiteral && t.Text == "reject frame: missing or invalid op");
            var deferredClientTokens = ExtractCppFunctionTokens(sessionTokens, "process_deferred_client");
            Assert.True(FindTokenSequence(deferredClientTokens, "read_raw_frame", "(", "client_fd", ",", "session", ".", "node", "(", ")", ")") >= 0);
            Assert.True(FindTokenSequence(deferredClientTokens, "session", ".", "spin_some", "(", ")", ";") >= 0);
        }

        private static readonly Regex SidecarInlIncludeRegex = new Regex(
            @"^\s*#include\s+""(?<rel>unity2foxglove_ros2_bridge/[^""\r\n]+\.inl)""\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static void VerifySidecarCppStreamingContracts()
        {
            const string mainRelPath = "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp";
            const string srcRootRel = "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/";
            var mainFullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(mainRelPath);
            var includedInlRelPaths = new List<string>();
            foreach (var rawLine in File.ReadAllLines(mainFullPath))
            {
                var match = SidecarInlIncludeRegex.Match(rawLine);
                if (match.Success)
                    includedInlRelPaths.Add(srcRootRel + match.Groups["rel"].Value);
            }

            Assert.NotEmpty(includedInlRelPaths);
            var inlDirFull = Path.Combine(Path.GetDirectoryName(mainFullPath) ?? string.Empty, "unity2foxglove_ros2_bridge");
            Assert.True(Directory.Exists(inlDirFull), "Sidecar .inl directory is missing: " + inlDirFull);
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var diskInlPaths = Directory.GetFiles(inlDirFull, "*.inl", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetRelativePath(repoRoot, p).Replace('\\', '/'))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var uniqueIncluded = includedInlRelPaths
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert.Equal(diskInlPaths, uniqueIncluded);

            var sidecarPaths = new List<string>(1 + includedInlRelPaths.Count) { mainRelPath };
            sidecarPaths.AddRange(includedInlRelPaths);

            var foundPayloadViewHelper = false;
            var forbiddenVectorSeq = new[] { "std", "::", "vector", "<", "uint8_t", ">", "payload_for_publish" };
            var forbiddenSubscriptSeq = new[] { "publishers_", "[" };
            var expectedViewSeq = new[] { "PayloadView", "payload_for_publish" };

            foreach (var relPath in sidecarPaths)
            {
                var tokens = TokenizeCppCode(RoslynNegativeContractAssert.ResolveRepositoryFile(relPath));
                Assert.False(HasTokenSequence(tokens, forbiddenVectorSeq),
                    "Sidecar file '" + relPath + "' must not allocate std::vector<uint8_t> payload_for_publish.");
                Assert.False(tokens.Any(t => string.Equals(t, "topic_signature_", StringComparison.Ordinal)),
                    "Sidecar file '" + relPath + "' must not reference legacy topic_signature_.");
                Assert.False(HasTokenSequence(tokens, forbiddenSubscriptSeq),
                    "Sidecar file '" + relPath + "' must use publishers_.find(...) instead of publishers_[...].");
                if (HasTokenSequence(tokens, expectedViewSeq))
                    foundPayloadViewHelper = true;
            }

            var digitSepProbe = TokenizeCppSource(
                "constexpr int review_limit = 1'000;\nconstexpr unsigned hex_val = 0x1'FFFF;\nint topic_signature_ = review_limit;");
            Assert.Contains("topic_signature_", digitSepProbe);

            var rawStringProbe = TokenizeCppSource(
                "const char* raw = R\"tag(fake \"quote\" and 'single')tag\";\nconst char* raw2 = u8R\"(a'b)\";\nint topic_signature_ = 1;");
            Assert.Contains("topic_signature_", rawStringProbe);

            Assert.True(foundPayloadViewHelper,
                "Expected streaming PayloadView payload_for_publish helper in sidecar PublisherRuntime.inl.");
        }

        private static IReadOnlyList<string> TokenizeCppCode(string fullPath)
        {
            var lines = File.ReadAllLines(fullPath);
            return TokenizeCppSource(string.Join("\n", lines));
        }

        private static IReadOnlyList<string> TokenizeCppSource(string text)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                var ch = text[i];
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    i += 2;
                    while (i < text.Length && text[i] != '\n') i++;
                    continue;
                }
                if (ch == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++;
                    i = Math.Min(text.Length, i + 2);
                    continue;
                }
                if (TryConsumeCppRawString(text, ref i))
                    continue;
                if (char.IsDigit(ch) || (ch == '.' && i + 1 < text.Length && char.IsDigit(text[i + 1])))
                {
                    i++;
                    while (i < text.Length)
                    {
                        var cur = text[i];
                        if (char.IsLetterOrDigit(cur) || cur == '_' || cur == '.')
                        {
                            if ((cur == 'e' || cur == 'E' || cur == 'p' || cur == 'P')
                                && i + 1 < text.Length
                                && (text[i + 1] == '+' || text[i + 1] == '-'))
                            {
                                i += 2;
                                continue;
                            }
                            i++;
                            continue;
                        }
                        if (cur == '\'' && i + 1 < text.Length && (char.IsLetterOrDigit(text[i + 1]) || text[i + 1] == '_'))
                        {
                            i += 2;
                            continue;
                        }
                        break;
                    }
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    i++;
                    while (i < text.Length)
                    {
                        if (text[i] == '\\' && i + 1 < text.Length) { i += 2; continue; }
                        if (text[i] == quote) { i++; break; }
                        i++;
                    }
                    continue;
                }
                if (char.IsLetter(ch) || ch == '_')
                {
                    var start = i;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                    var ident = text.Substring(start, i - start);
                    if (i < text.Length && (text[i] == '"' || text[i] == '\'')
                        && (string.Equals(ident, "u8", StringComparison.Ordinal)
                            || string.Equals(ident, "u", StringComparison.Ordinal)
                            || string.Equals(ident, "U", StringComparison.Ordinal)
                            || string.Equals(ident, "L", StringComparison.Ordinal)))
                    {
                        continue;
                    }
                    tokens.Add(ident);
                    continue;
                }
                if (ch == ':' && i + 1 < text.Length && text[i + 1] == ':')
                {
                    tokens.Add("::");
                    i += 2;
                    continue;
                }
                tokens.Add(ch.ToString());
                i++;
            }
            return tokens;
        }

        private static bool TryConsumeCppRawString(string text, ref int index)
        {
            var scan = index;
            if (scan + 1 < text.Length && text[scan] == 'u' && text[scan + 1] == '8')
                scan += 2;
            else if (scan < text.Length && (text[scan] == 'u' || text[scan] == 'U' || text[scan] == 'L'))
                scan++;

            if (scan + 1 >= text.Length || text[scan] != 'R' || text[scan + 1] != '"')
                return false;

            var delimStart = scan + 2;
            var openParen = text.IndexOf('(', delimStart);
            if (openParen < 0 || openParen - delimStart > 16)
                return false;
            for (var k = delimStart; k < openParen; k++)
            {
                var dc = text[k];
                if (char.IsWhiteSpace(dc) || dc == ')' || dc == '\\')
                    return false;
            }

            var delimiter = text.Substring(delimStart, openParen - delimStart);
            var terminator = ")" + delimiter + "\"";
            var closeIdx = text.IndexOf(terminator, openParen + 1, StringComparison.Ordinal);
            index = closeIdx < 0 ? text.Length : closeIdx + terminator.Length;
            return true;
        }

        private static bool HasTokenSequence(IReadOnlyList<string> tokens, string[] sequence)
        {
            if (sequence.Length == 0 || tokens.Count < sequence.Length)
                return false;
            var limit = tokens.Count - sequence.Length;
            for (var i = 0; i <= limit; i++)
            {
                var matched = true;
                for (var j = 0; j < sequence.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], sequence[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                    return true;
            }
            return false;
        }

        private static bool IsTypeReceiverName(ExpressionSyntax receiver, string expectedTypeName)
        {
            if (receiver is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            if (receiver is MemberAccessExpressionSyntax ma)
                return string.Equals(ma.Name.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            if (receiver is AliasQualifiedNameSyntax alias)
                return string.Equals(alias.Name.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            return false;
        }

        private static bool IsMethodName(InvocationExpressionSyntax invocation, string expectedName)
        {
            if (invocation.Expression is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            if (invocation.Expression is MemberAccessExpressionSyntax access)
                return string.Equals(access.Name.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            if (invocation.Expression is MemberBindingExpressionSyntax binding)
                return string.Equals(binding.Name.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            return false;
        }

        private static CompilationUnitSyntax ParseContractCSharp(string relativePath)
        {
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(ReadContractRepoFile(relativePath), options).GetCompilationUnitRoot();
        }

        private static string ReadContractRepoFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string ContractInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }

        private static List<string> TokenizeCppContractSource(string source)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < source.Length)
            {
                var c = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && next == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }
                if (c == '"')
                {
                    var start = i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\' && i + 1 < source.Length) { i += 2; continue; }
                        if (source[i++] == '"') break;
                    }
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_')) i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if ((c == '!' || c == '=' || c == '<' || c == '>') && next == '='
                    || c == '&' && next == '&'
                    || c == '|' && next == '|'
                    || c == ':' && next == ':'
                    || c == '-' && next == '>')
                {
                    tokens.Add(source.Substring(i, 2));
                    i += 2;
                    continue;
                }
                tokens.Add(c.ToString());
                i++;
            }
            return tokens;
        }

        private static List<string> ExtractCppContractFunctionTokens(string path, params string[] signaturePrefix)
        {
            var tokens = TokenizeCppContractSource(File.ReadAllText(path));
            var start = FindCppContractTokenSequence(tokens, signaturePrefix);
            Assert.True(start >= 0, "Missing C++ function: " + string.Join(" ", signaturePrefix));
            var open = -1;
            for (var i = start; i < tokens.Count; i++)
            {
                if (tokens[i] == "{") { open = i; break; }
            }
            Assert.True(open > start, "Missing C++ function body brace: " + string.Join(" ", signaturePrefix));
            var depth = 0;
            for (var i = open; i < tokens.Count; i++)
            {
                if (tokens[i] == "{") depth++;
                else if (tokens[i] == "}" && --depth == 0)
                    return tokens.GetRange(open, i - open + 1);
            }
            throw new InvalidOperationException("Unterminated C++ function body: " + string.Join(" ", signaturePrefix));
        }

        private static int FindCppContractTokenSequence(IReadOnlyList<string> tokens, params string[] sequence)
        {
            for (var i = 0; i <= tokens.Count - sequence.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < sequence.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], sequence[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched) return i;
            }
            return -1;
        }

        private static readonly string[] EditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
        };

        private static void AssertLinesContain(string[] lines, params string[] requiredFragments)
        {
            foreach (var fragment in requiredFragments)
            {
                Assert.True(
                    lines.Any(l => l.IndexOf(fragment, StringComparison.Ordinal) >= 0),
                    $"Missing required fragment: {fragment}");
            }
        }

        private static string[] ExtractCppFunctionLines(string relativePath, string headerPrefix)
        {
            var lines = File.ReadAllLines(ResolveRepoFile(relativePath));
            var start = Array.FindIndex(lines, l => l.IndexOf(headerPrefix, StringComparison.Ordinal) >= 0);
            Assert.True(start >= 0, $"Missing C++ function header: {headerPrefix}");
            var depth = 0;
            var opened = false;
            for (var i = start; i < lines.Length; i++)
            {
                foreach (var ch in lines[i])
                {
                    if (ch == '{')
                    {
                        depth++;
                        opened = true;
                    }
                    else if (ch == '}')
                    {
                        depth--;
                        if (opened && depth == 0)
                            return lines.Skip(start).Take(i - start + 1).ToArray();
                    }
                }
            }

            throw new InvalidOperationException($"Unclosed C++ function block: {headerPrefix}");
        }

        private static List<string> CollectStringLiterals(SyntaxNode root)
        {
            var result = root.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            result.AddRange(root.DescendantNodes()
                .OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText));
            return result;
        }

        private static MethodDeclarationSyntax FindDeclaredMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static VariableDeclaratorSyntax FindFieldVar(SyntaxNode root, string fieldName)
        {
            return root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
        }

        private static CompilationUnitSyntax ParseSyntax(string relativePath, string[] preprocessorSymbols)
        {
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveRepoFile(relativePath)).Replace("\r\n", "\n"), options).GetCompilationUnitRoot();
        }

        private static string ResolveRepoFile(string relativePath)
        {
            return Path.Combine(FindRepoRootDirectory(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string FindRepoRootDirectory()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return current.FullName;
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private readonly struct CppToken
        {
            public readonly string Text;
            public readonly bool IsStringLiteral;

            public CppToken(string text, bool isStringLiteral)
            {
                Text = text;
                IsStringLiteral = isStringLiteral;
            }
        }

        private static SyntaxNode ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(LocateRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetRoot();
        }

        private static CppToken[] TokenizeCpp(string relativePath)
        {
            var fullPath = Path.Combine(LocateRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            var src = File.ReadAllText(fullPath);
            var tokens = new List<CppToken>(src.Length / 4);
            var i = 0;
            while (i < src.Length)
            {
                var c = src[i];
                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
                {
                    i += 2;
                    while (i < src.Length && src[i] != '\n')
                        i++;
                    continue;
                }
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < src.Length && !(src[i] == '*' && src[i + 1] == '/'))
                        i++;
                    i += 2;
                    continue;
                }
                if (c == '"')
                {
                    var start = ++i;
                    while (i < src.Length && src[i] != '"')
                    {
                        if (src[i] == '\\' && i + 1 < src.Length)
                            i += 2;
                        else
                            i++;
                    }
                    tokens.Add(new CppToken(src.Substring(start, i - start), isStringLiteral: true));
                    if (i < src.Length)
                        i++;
                    continue;
                }
                if (c == '\'')
                {
                    var start = i++;
                    while (i < src.Length && src[i] != '\'')
                    {
                        if (src[i] == '\\' && i + 1 < src.Length)
                            i += 2;
                        else
                            i++;
                    }
                    if (i < src.Length)
                        i++;
                    tokens.Add(new CppToken(src.Substring(start, i - start), isStringLiteral: false));
                    continue;
                }
                if (char.IsLetter(c) || c == '_')
                {
                    var start = i++;
                    while (i < src.Length && (char.IsLetterOrDigit(src[i]) || src[i] == '_'))
                        i++;
                    tokens.Add(new CppToken(src.Substring(start, i - start), isStringLiteral: false));
                    continue;
                }
                if (char.IsDigit(c))
                {
                    var start = i++;
                    while (i < src.Length && (char.IsLetterOrDigit(src[i]) || src[i] == '.'))
                        i++;
                    tokens.Add(new CppToken(src.Substring(start, i - start), isStringLiteral: false));
                    continue;
                }
                if (i + 1 < src.Length)
                {
                    var pair = src.Substring(i, 2);
                    if (pair == "::" || pair == "->" || pair == "<<" || pair == ">>"
                        || pair == "==" || pair == "!=" || pair == "<=" || pair == ">="
                        || pair == "&&" || pair == "||" || pair == "++" || pair == "--")
                    {
                        tokens.Add(new CppToken(pair, isStringLiteral: false));
                        i += 2;
                        continue;
                    }
                }
                tokens.Add(new CppToken(c.ToString(), isStringLiteral: false));
                i++;
            }
            return tokens.ToArray();
        }

        private static CppToken[] ExtractCppFunctionTokens(CppToken[] tokens, string functionName)
        {
            for (var i = 0; i < tokens.Length; i++)
            {
                if (tokens[i].IsStringLiteral || tokens[i].Text != functionName)
                    continue;
                if (i + 1 >= tokens.Length || tokens[i + 1].Text != "(")
                    continue;
                var parenDepth = 0;
                var j = i + 1;
                while (j < tokens.Length)
                {
                    if (!tokens[j].IsStringLiteral)
                    {
                        if (tokens[j].Text == "(") parenDepth++;
                        else if (tokens[j].Text == ")")
                        {
                            parenDepth--;
                            if (parenDepth == 0)
                                break;
                        }
                    }
                    j++;
                }
                if (j + 1 >= tokens.Length || tokens[j + 1].Text != "{")
                    continue;
                var bodyStart = j + 1;
                var braceDepth = 0;
                for (var k = bodyStart; k < tokens.Length; k++)
                {
                    if (!tokens[k].IsStringLiteral)
                    {
                        if (tokens[k].Text == "{") braceDepth++;
                        else if (tokens[k].Text == "}")
                        {
                            braceDepth--;
                            if (braceDepth == 0)
                            {
                                var slice = new CppToken[k - i + 1];
                                Array.Copy(tokens, i, slice, 0, slice.Length);
                                return slice;
                            }
                        }
                    }
                }
            }
            throw new InvalidOperationException("Could not locate C++ function body: " + functionName);
        }

        private static int FindTokenSequence(CppToken[] tokens, params string[] seq)
        {
            for (var i = 0; i + seq.Length <= tokens.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < seq.Length; j++)
                {
                    if (tokens[i + j].IsStringLiteral || tokens[i + j].Text != seq[j])
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                    return i;
            }
            return -1;
        }

        private static string LocateRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Scripts", "architecture", "structure_guards.py"))
                    && Directory.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove")))
                {
                    return dir;
                }
                var parent = Directory.GetParent(dir);
                if (parent == null)
                    break;
                dir = parent.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
