// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Plan230Remediation
// Purpose: Roslyn AST and multi-format structural contracts restoring non-host-executable Phase52, Phase51, Phase96, Phase75, and Phase140-5 guards.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Plan230Remediation
{
    public sealed class Plan230P2CoreAndSidecarStructuralContractTests
    {
        [Fact]
        public void Phase52BuiltInCertificateBackendAndDemoDefaultsContracts()
        {
            var certRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            var certStrings = Plan230P2StringLiterals(certRoot);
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

            // KeyUsage byte array literal: 0x03, 0x02, 0x02, 0xA4
            var keyUsageInit = certRoot.DescendantNodes().OfType<InitializerExpressionSyntax>()
                .FirstOrDefault(init => init.Expressions.Select(e => e.ToString()).SequenceEqual(new[] { "0x03", "0x02", "0x02", "0xA4" }));
            Assert.NotNull(keyUsageInit);

            // Unity Mono-compatible PKCS12 OpenSSL export flags (inside interpolated command strings)
            var certAllStrings = certStrings.Concat(
                certRoot.DescendantNodes().OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText)).ToArray();
            Assert.Contains(certAllStrings, s => s.Contains("-macalg sha1", StringComparison.Ordinal));
            Assert.Contains(certAllStrings, s => s.Contains("-keypbe PBE-SHA1-3DES", StringComparison.Ordinal));
            Assert.Contains(certAllStrings, s => s.Contains("-certpbe PBE-SHA1-3DES", StringComparison.Ordinal));

            // Manager editor draws SecureWebSocket fields before the certificate tools section.
            var editorRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var drawSecurity = Assert.Single(editorRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrawConnectionSecuritySection");
            var drawFields = Plan230P2FindInvocation(drawSecurity, "DrawSecureWebSocketFields");
            var drawSection = Plan230P2FindInvocation(drawSecurity, "DrawSecureWebSocketSection");
            Assert.True(drawFields.SpanStart < drawSection.SpanStart, "DrawSecureWebSocketFields must precede DrawSecureWebSocketSection.");

            // Demo setup Start delegates to TryInitializeDemo which guards null Session before wiring services.
            var demoRoot = Plan230P2ParseCSharp("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            var demoStart = Assert.Single(demoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Start");
            Assert.Contains(demoStart.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2InvokedName(i) == "TryInitializeDemo");
            var demoInit = Assert.Single(demoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryInitializeDemo");
            var sessionNullCheck = demoInit.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .FirstOrDefault(b => b.IsKind(SyntaxKind.EqualsExpression)
                    && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("runtime?.Session"))
                    && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            var runtimeCapture = demoInit.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "rt");
            Assert.NotNull(sessionNullCheck);
            Assert.NotNull(runtimeCapture);
            Assert.True(sessionNullCheck.SpanStart < runtimeCapture.SpanStart, "FoxgloveDemoSetup.TryInitializeDemo must guard runtime?.Session == null before capturing runtime.");

            // Scene YAML defaults allow Foxglove web origin (structured line match on YAML list items).
            foreach (var sceneRel in new[]
            {
                "Unity2Foxglove/Assets/Scenes/SampleScene.unity",
                "Packages/dev.unity2foxglove.sdk/Samples~/BasicVisualization/Scenes/BasicVisualization.unity",
                "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scenes/FullDemoVisualization.unity"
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
            var tickRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/TickCoordinator.cs");
            var tickMethod = Assert.Single(tickRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Tick");
            var lockStmt = Assert.Single(tickMethod.DescendantNodes().OfType<LockStatementSyntax>(), l => l.Expression.ToString() == "_playbackControlLock");
            Assert.Contains(lockStmt.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2InvokedName(i) == "PublishSnapshot");
            Assert.Contains(lockStmt.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2InvokedName(i) == "Tick");

            var broadcastTimeCalls = tickMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => Plan230P2InvokedName(i) == "BroadcastTime").ToArray();
            Assert.NotEmpty(broadcastTimeCalls);
            foreach (var call in broadcastTimeCalls)
            {
                Assert.True(call.SpanStart >= lockStmt.Span.End, "session.BroadcastTime() must execute outside lock (_playbackControlLock).");
            }

            // SessionGraphHandler: Interlocked.CompareExchange claims _dirty BEFORE serializing GetSnapshot().
            var graphRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionGraphHandler.cs");
            var broadcast = Assert.Single(graphRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BroadcastUpdate");
            var claimCall = Plan230P2FindInvocation(broadcast, "CompareExchange");
            var snapshotCall = Plan230P2FindInvocation(broadcast, "GetSnapshot");
            Assert.True(claimCall.SpanStart < snapshotCall.SpanStart, "SessionGraphHandler must claim _dirty before snapshotting the graph.");

            // FoxgloveManager.Server.StopServer: DetachTransportForwarders precedes _runtime.Stop.
            var serverRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var stopServer = Assert.Single(serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "StopServer" && m.ParameterList.Parameters.Count == 1);
            var detachCall = Plan230P2FindInvocation(stopServer, "DetachTransportForwarders");
            var runtimeStopRef = stopServer.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .FirstOrDefault(ma => ma.ToString() == "_runtime.Stop");
            Assert.NotNull(runtimeStopRef);
            Assert.True(detachCall.SpanStart < runtimeStopRef.SpanStart, "StopServer must detach transport forwarders before _runtime.Stop.");

            // Unity allocation & caching guards (51C-4..7).
            var cubeRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            Assert.Contains(Plan230P2FieldNames(cubeRoot), f => f == "_renderer");
            var applyColor = Assert.Single(cubeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ApplyColorToRenderer");
            Assert.Contains(applyColor.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "_propertyBlock");

            var laserRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            Assert.Contains(Plan230P2FieldNames(laserRoot), f => f == "_syntheticRanges");
            Assert.Contains(laserRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BuildSyntheticRanges");

            var demoRoot = Plan230P2ParseCSharp("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            Assert.Contains(Plan230P2FieldNames(demoRoot), f => f == "_cachedCube");
            Assert.Contains(demoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "FindCube");

            var hubRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
            var hubRegRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/Decomposed/FoxgloveLogHub/LifecycleAndRegistration.cs");
            Assert.Contains(Plan230P2FieldNames(hubRoot), f => f == "ScanIntervalSeconds");
            Assert.Contains(hubRegRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "RegisterSource");
        }

        [Fact]
        public void Phase96CppSidecarQosAndBridgeProviderContracts()
        {
            // C++ sidecar QoS validation, publisher factory wiring, conflict rejection, and QoS logging (96E-1..7).
            var sidecarSrcDir = Path.Combine(TestSources.RepoRoot, "Tools", "ros2_bridge", "unity2foxglove_ros2_bridge", "src");
            var sidecar = string.Join("\n",
                Directory.GetFiles(sidecarSrcDir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".cpp", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".inl", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.Ordinal)
                    .Select(path => File.ReadAllText(path)));
            Assert.Contains("qos.reliability must be system_default, reliable, or best_effort", sidecar, StringComparison.Ordinal);
            Assert.Contains("qos.durability must be system_default, volatile, or transient_local", sidecar, StringComparison.Ordinal);
            Assert.Contains("qos.history must be system_default, keep_last, or keep_all", sidecar, StringComparison.Ordinal);
            Assert.Contains("qos.depth must be 0 unless qos.history is keep_last", sidecar, StringComparison.Ordinal);
            Assert.Contains("auto qos = make_qos(frame);", sidecar, StringComparison.Ordinal);
            Assert.Contains("publisher_factory_(frame.topic, frame.schema_name, qos)", sidecar, StringComparison.Ordinal);
            Assert.Contains("reused with different schemaName or QoS: was [", sidecar, StringComparison.Ordinal);
            Assert.Contains("profile=%s reliability=%s durability=%s history=%s depth=%u", sidecar, StringComparison.Ordinal);

            // C# Bridge Provider QoS resolution and owned-frame enqueue (96D-1..4, 96F-1..6).
            var providerSessionRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Decomposed/Ros2BridgeTransportProvider/Session.cs");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2InvokedName(i) == "ResolveQos");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2InvokedName(i) == "PreparePublisher");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2InvokedName(i) == "CreateOwned");
            Assert.Contains(providerSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2InvokedName(i) == "TryEnqueue");

            var dataTransportEditor = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.DataTransport.cs");
            Assert.Contains(dataTransportEditor.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2InvokedName(i) == "DrawFoxRunTransportProviderExtensions");
        }

        [Fact]
        public void Phase75FfmpegIntegrationAndPhase140_5ReplayAdapterContracts()
        {
            var videoSessionRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs");
            Assert.Contains(videoSessionRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "FfmpegH264EncoderSidecar");
            Assert.Contains(videoSessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2InvokedName(i) == "CreateH264Options");

            var ffmpegCheckRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/FfmpegExecutableCheck.cs");
            Assert.Contains(ffmpegCheckRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2InvokedName(i) == "ResolveExecutablePath");
            Assert.Contains(ffmpegCheckRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "EnvironmentVariableTarget.User");
            Assert.Contains(ffmpegCheckRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "EnvironmentVariableTarget.Machine");

            var adapterRoot = Plan230P2ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            Assert.Contains(Plan230P2FieldNames(adapterRoot), f => f == "_activeReplaySessionId");
            Assert.Contains(Plan230P2FieldNames(adapterRoot), f => f == "_missedFrames");
            Assert.Contains(Plan230P2FieldNames(adapterRoot), f => f == "_missedEntities");
            Assert.Contains(adapterRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "IsSameReplaySession");
        }

        private static CompilationUnitSyntax Plan230P2ParseCSharp(string relativePath)
        {
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(Plan230P2ReadRepoFile(relativePath), options).GetCompilationUnitRoot();
        }

        private static string Plan230P2ReadRepoFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string[] Plan230P2StringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();

        private static string[] Plan230P2FieldNames(SyntaxNode root)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Select(v => v.Identifier.ValueText)
                .ToArray();

        private static string Plan230P2InvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }

        private static InvocationExpressionSyntax Plan230P2FindInvocation(SyntaxNode scope, string methodName)
        {
            var match = scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => Plan230P2InvokedName(i) == methodName);
            Assert.NotNull(match);
            return match;
        }
    }
}
