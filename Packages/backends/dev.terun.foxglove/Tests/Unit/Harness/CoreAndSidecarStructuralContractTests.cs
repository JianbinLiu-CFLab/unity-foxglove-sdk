// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and multi-format structural contracts restoring non-host-executable Phase52, Phase51, Phase96, Phase75, and Phase140-5 guards.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class CoreAndSidecarStructuralContractTests
    {
        [Fact]
        public void Phase52BuiltInCertificateBackendAndDemoDefaultsContracts()
        {
            var certRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            var certStrings = ContractStringLiterals(certRoot);
            var certTypes = certRoot.DescendantNodes().OfType<TypeDeclarationSyntax>().Select(t => t.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
            var certIsTypes = certRoot.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Where(b => b.IsKind(SyntaxKind.IsExpression))
                .Select(b => b.Right.ToString())
                .Concat(certRoot.DescendantNodes().OfType<IsPatternExpressionSyntax>()
                    .Select(p => p.Pattern.ToString()))
                .ToHashSet(StringComparer.Ordinal);

            Assert.Contains("UserSettings/Unity2Foxglove/Certificates", certStrings);
            Assert.Contains("Mono.Security.X509.X509CertificateBuilder", certStrings);
            Assert.Contains("Mono.Security.X509.PKCS12", certStrings);
            Assert.Contains("BuiltInLocalDevCertificateBackend", certTypes);
            Assert.Contains("MonoSecurityLocalDevCertificateBackend", certTypes);
            Assert.Contains("OpenSslLocalDevCertificateBackend", certTypes);
            Assert.Contains("TypeLoadException", certIsTypes);
            Assert.Contains("MissingMethodException", certIsTypes);
            Assert.Contains(certRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "BuiltInUnavailable");
            Assert.Contains(certRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "KeyUsageOid");
            Assert.Contains(certRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "OpenSslResolver");

            // Bind default BuiltIn backend option, Generate switch, and GenerateWithBuiltIn return paths.
            var optionsType = Assert.Single(certRoot.DescendantNodes().OfType<StructDeclarationSyntax>(), s => s.Identifier.ValueText == "FoxgloveLocalDevCertificateOptions");
            var builtInProp = Assert.Single(optionsType.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "BuiltIn");
            Assert.Equal("new FoxgloveLocalDevCertificateOptions(FoxgloveLocalDevCertificateBackend.BuiltIn)", builtInProp.ExpressionBody?.Expression.ToString());
            var backendEnum = Assert.Single(certRoot.DescendantNodes().OfType<EnumDeclarationSyntax>(), e => e.Identifier.ValueText == "FoxgloveLocalDevCertificateBackend");
            var builtInMember = Assert.Single(backendEnum.Members, m => m.Identifier.ValueText == "BuiltIn");
            Assert.Equal("0", builtInMember.EqualsValue?.Value.ToString());
            var generateMethod = Assert.Single(
                certRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Generate" && m.ParameterList.Parameters.Count == 2);
            var generateSwitch = Assert.Single(generateMethod.DescendantNodes().OfType<SwitchStatementSyntax>());
            var builtInCase = Assert.Single(
                generateSwitch.Sections,
                s => s.Labels.OfType<CaseSwitchLabelSyntax>().Any(l => l.Value.ToString() == "FoxgloveLocalDevCertificateBackend.BuiltIn"));
            Assert.Contains(builtInCase.Statements.OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "GenerateWithBuiltIn(context)");
            var openSslCase = Assert.Single(
                generateSwitch.Sections,
                s => s.Labels.OfType<CaseSwitchLabelSyntax>().Any(l => l.Value.ToString() == "FoxgloveLocalDevCertificateBackend.OpenSsl"));
            Assert.Contains(openSslCase.Statements.OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "new OpenSslLocalDevCertificateBackend(options.OpenSslPath).Generate(context)");
            var generateWithBuiltIn = Assert.Single(
                certRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GenerateWithBuiltIn");
            Assert.Contains(generateWithBuiltIn.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "new BuiltInLocalDevCertificateBackend().Generate(context)");
            Assert.Contains(generateWithBuiltIn.DescendantNodes().OfType<CatchFilterClauseSyntax>(),
                f => f.FilterExpression.ToString() == "IsBuiltInUnavailableException(ex)");

            // KeyUsage OID, DER byte literal, and BuildRawExtension argument binding.
            var keyUsageOidField = Assert.Single(
                certRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "KeyUsageOid");
            Assert.Equal("\"2.5.29.15\"", keyUsageOidField.Initializer?.Value.ToString());
            var keyUsageDerField = Assert.Single(
                certRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "LocalDevKeyUsageDer");
            var keyUsageInit = Assert.IsType<InitializerExpressionSyntax>(keyUsageDerField.Initializer?.Value);
            Assert.Equal(new[] { "0x03", "0x02", "0x02", "0xA4" }, keyUsageInit.Expressions.Select(e => e.ToString()).ToArray());
            var buildKeyUsage = Assert.Single(
                certRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "BuildKeyUsageExtension");
            var buildRawCall = FindContractInvocation(buildKeyUsage, "BuildRawExtension");
            Assert.Equal(3, buildRawCall.ArgumentList.Arguments.Count);
            Assert.Equal("KeyUsageOid", buildRawCall.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Equal("true", buildRawCall.ArgumentList.Arguments[1].Expression.ToString());
            Assert.Equal("LocalDevKeyUsageDer", buildRawCall.ArgumentList.Arguments[2].Expression.ToString());

            // Unity Mono-compatible PKCS12 OpenSSL export flags (inside interpolated command strings)
            var certAllStrings = certStrings.Concat(
                certRoot.DescendantNodes().OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText)).ToArray();
            Assert.Contains(certAllStrings, s => s.Contains("-macalg sha1", StringComparison.Ordinal));
            Assert.Contains(certAllStrings, s => s.Contains("-keypbe PBE-SHA1-3DES", StringComparison.Ordinal));
            Assert.Contains(certAllStrings, s => s.Contains("-certpbe PBE-SHA1-3DES", StringComparison.Ordinal));

            // Manager editor draws SecureWebSocket fields before the certificate tools section.
            var editorRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var drawSecurity = Assert.Single(editorRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrawConnectionSecuritySection");
            var drawFields = FindContractInvocation(drawSecurity, "DrawSecureWebSocketFields");
            var drawSection = FindContractInvocation(drawSecurity, "DrawSecureWebSocketSection");
            Assert.True(drawFields.SpanStart < drawSection.SpanStart, "DrawSecureWebSocketFields must precede DrawSecureWebSocketSection.");

            // Demo setup Start delegates to TryInitializeDemo which guards null Session before wiring services.
            var demoRoot = ParseContractCSharp("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            var demoStart = Assert.Single(demoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Start");
            Assert.Contains(demoStart.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "TryInitializeDemo");
            var demoInit = Assert.Single(demoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryInitializeDemo");
            var sessionNullIf = Assert.Single(
                demoInit.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition is BinaryExpressionSyntax b
                       && b.IsKind(SyntaxKind.EqualsExpression)
                       && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("runtime?.Session"))
                       && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(
                sessionNullIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.IsKind(SyntaxKind.FalseLiteralExpression) == true);
            var runtimeCapture = Assert.Single(
                demoInit.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "rt");
            Assert.True(sessionNullIf.Span.End <= runtimeCapture.SpanStart,
                "FoxgloveDemoSetup.TryInitializeDemo must return false when runtime?.Session == null before capturing runtime.");

            // Scene YAML defaults allow Foxglove web origin (structured line match on YAML list items).
            foreach (var sceneRel in new[]
            {
                "Unity2Foxglove/Assets/Scenes/SampleScene.unity",
                "Packages/backends/dev.terun.foxglove/Samples~/BasicVisualization/Scenes/BasicVisualization.unity",
                "Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scenes/FullDemoVisualization.unity"
            })
            {
                var fullPath = Path.Combine(TestSources.RepoRoot, sceneRel.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(fullPath), "Missing expected scene file: " + sceneRel);
                var trimmedLines = File.ReadAllLines(fullPath).Select(l => l.Trim()).ToArray();
                Assert.Contains("- https://app.foxglove.dev", trimmedLines);
            }
        }

        [Fact]
        public void Phase51TickCoordinatorLockBoundaryAndManagerTeardownContracts()
        {
            // TickCoordinator: replay work stays inside lock (_playbackControlLock); live-time BroadcastTime stays outside.
            var tickRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/TickCoordinator.cs");
            var tickMethod = Assert.Single(tickRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Tick");
            var lockStmt = Assert.Single(tickMethod.DescendantNodes().OfType<LockStatementSyntax>(), l => l.Expression.ToString() == "_playbackControlLock");
            Assert.Contains(lockStmt.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "PublishSnapshot");
            Assert.Contains(lockStmt.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "Tick");

            var broadcastTimeCalls = tickMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => ContractInvokedName(i) == "BroadcastTime").ToArray();
            Assert.NotEmpty(broadcastTimeCalls);
            foreach (var call in broadcastTimeCalls)
            {
                Assert.True(call.SpanStart >= lockStmt.Span.End, "session.BroadcastTime() must execute outside lock (_playbackControlLock).");
                var liveTimeGuard = call.Ancestors().OfType<IfStatementSyntax>()
                    .FirstOrDefault(ifs => ifs.Condition.ToString() == "broadcastLiveTime");
                Assert.NotNull(liveTimeGuard);
                Assert.Contains(call, liveTimeGuard.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>());
            }

            // SessionGraphHandler: Interlocked.CompareExchange(ref _dirty, 0, 1) claims _dirty BEFORE serializing GetSnapshot().
            var graphRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionGraphHandler.cs");
            var broadcast = Assert.Single(graphRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BroadcastUpdate");
            var claimCall = FindContractInvocation(broadcast, "CompareExchange");
            Assert.Equal("Interlocked.CompareExchange", claimCall.Expression.ToString());
            Assert.Equal(3, claimCall.ArgumentList.Arguments.Count);
            Assert.Equal("ref _dirty", claimCall.ArgumentList.Arguments[0].ToString());
            Assert.Equal("0", claimCall.ArgumentList.Arguments[1].ToString());
            Assert.Equal("1", claimCall.ArgumentList.Arguments[2].ToString());
            var snapshotCall = FindContractInvocation(broadcast, "GetSnapshot");
            Assert.True(claimCall.SpanStart < snapshotCall.SpanStart, "SessionGraphHandler must claim _dirty before snapshotting the graph.");

            // FoxgloveRuntime.Lifecycle.RunStopCleanup detaches recorder strictly before disposing session, once per step.
            var runtimeLifecycleRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Lifecycle.cs");
            var runStopCleanup = Assert.Single(runtimeLifecycleRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "RunStopCleanup");
            var recordingStep = Assert.Single(
                runStopCleanup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ContractInvokedName(i) == "TryCleanup"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "RuntimeStopCleanupStep.Recording"
                     && i.ArgumentList.Arguments[1].ToString() == "_recording.DetachFromSession");
            var sessionStep = Assert.Single(
                runStopCleanup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ContractInvokedName(i) == "TryCleanup"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "RuntimeStopCleanupStep.Session"
                     && i.ArgumentList.Arguments[1].ToString().Contains("session?.Dispose()", StringComparison.Ordinal));
            Assert.True(recordingStep.SpanStart < sessionStep.SpanStart,
                "RunStopCleanup must invoke _recording.DetachFromSession strictly before session?.Dispose().");

            // FoxgloveManager.Server.StopServer: DetachTransportForwarders precedes _runtime.Stop.
            var serverRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var stopServer = Assert.Single(serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "StopServer" && m.ParameterList.Parameters.Count == 1);
            var detachCall = FindContractInvocation(stopServer, "DetachTransportForwarders");
            var runtimeStopRef = stopServer.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .FirstOrDefault(ma => ma.ToString() == "_runtime.Stop");
            Assert.NotNull(runtimeStopRef);
            Assert.True(detachCall.SpanStart < runtimeStopRef.SpanStart, "StopServer must detach transport forwarders before _runtime.Stop.");

            // Unity allocation & caching guards (51C-4..7).
            var cubeRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            Assert.Contains(ContractFieldNames(cubeRoot), f => f == "_renderer");
            var applyColor = Assert.Single(cubeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ApplyColorToRenderer");
            var ensureCacheCall = FindContractInvocation(applyColor, "EnsureRendererCache");
            var getPropBlockCall = Assert.Single(
                applyColor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_renderer.GetPropertyBlock"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "_propertyBlock");
            Assert.True(ensureCacheCall.Span.End <= getPropBlockCall.SpanStart,
                "ApplyColorToRenderer must call EnsureRendererCache before accessing _renderer.GetPropertyBlock.");
            Assert.DoesNotContain(applyColor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ContractInvokedName(i) == "GetComponent");

            var laserRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            Assert.Contains(ContractFieldNames(laserRoot), f => f == "_syntheticRanges");
            Assert.Contains(laserRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BuildSyntheticRanges");

            var demoRoot = ParseContractCSharp("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            Assert.Contains(ContractFieldNames(demoRoot), f => f == "_cachedCube");
            Assert.Contains(demoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "FindCube");

            var hubRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub.cs");
            var hubRegRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/LifecycleAndRegistration.cs");
            Assert.Contains(ContractFieldNames(hubRoot), f => f == "ScanIntervalSeconds");
            Assert.Contains(hubRegRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "RegisterSource");
        }

        [Fact]
        public void Phase96CppSidecarQosAndBridgeProviderContracts()
        {
            // Structured token-sequence verification over comment-stripped C++ sidecar QoS validation & publisher creation (96E-1..7).
            var modelsPath = Path.Combine(TestSources.RepoRoot, "Tools", "ros2_bridge", "unity2foxglove_ros2_bridge", "src", "unity2foxglove_ros2_bridge", "ModelsAndBinding.inl");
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
            var providerSessionRoot = ParseContractCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Decomposed/Ros2BridgeTransportProvider/Session.cs");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "ResolveQos");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "PreparePublisher");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "CreateOwned");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "TryEnqueue");

            var dataTransportEditor = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.DataTransport.cs");
            Assert.Contains(dataTransportEditor.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "DrawTerunTransportProviderExtensions");
        }

        [Fact]
        public void Phase75FfmpegIntegrationAndPhase140_5ReplayAdapterContracts()
        {
            var videoSessionRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs");
            var ffmpegSection = Assert.Single(
                videoSessionRoot.DescendantNodes().OfType<SwitchSectionSyntax>(),
                s => s.Labels.OfType<CasePatternSwitchLabelSyntax>().Any(l =>
                    l.Pattern.ToString() == "CameraVideoCodec.H264"
                    && l.WhenClause?.Condition.ToString() == "profile.Mode == CameraOutputMode.H264Ffmpeg"));
            var h264Decl = Assert.Single(
                ffmpegSection.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "h264"
                     && v.Initializer?.Value is ObjectCreationExpressionSyntax oc
                     && oc.Type.ToString() == "FfmpegH264EncoderSidecar");
            var sidecarAssign = Assert.Single(
                ffmpegSection.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_sidecar" && a.Right.ToString() == "h264");
            var startCall = Assert.Single(
                ffmpegSection.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "h264.Start"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax optCall
                     && optCall.Expression.ToString() == "CameraVideoSidecarOptionsFactory.CreateH264Options");
            Assert.True(h264Decl.Span.End <= sidecarAssign.SpanStart && sidecarAssign.Span.End <= startCall.SpanStart,
                "H264Ffmpeg branch must construct FfmpegH264EncoderSidecar, store it in _sidecar, and pass CreateH264Options to Start.");

            var ffmpegCheckRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/FfmpegExecutableCheck.cs");
            Assert.Contains(ffmpegCheckRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "ResolveExecutablePath");
            Assert.Contains(ffmpegCheckRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "EnvironmentVariableTarget.User");
            Assert.Contains(ffmpegCheckRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "EnvironmentVariableTarget.Machine");

            var adapterRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            Assert.Contains(ContractFieldNames(adapterRoot), f => f == "_activeReplaySessionId");
            Assert.Contains(ContractFieldNames(adapterRoot), f => f == "_missedFrames");
            Assert.Contains(ContractFieldNames(adapterRoot), f => f == "_missedEntities");
            Assert.Contains(adapterRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "IsSameReplaySession");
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

        private static string[] ContractStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();

        private static string[] ContractFieldNames(SyntaxNode root)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Select(v => v.Identifier.ValueText)
                .ToArray();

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

        private static InvocationExpressionSyntax FindContractInvocation(SyntaxNode scope, string methodName)
        {
            var match = scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => ContractInvokedName(i) == methodName);
            Assert.NotNull(match);
            return match;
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
    }
}
