// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and YAML contracts for FoxgloveManager server partial decomposition and runtime state ownership boundaries.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for FoxgloveManager server partials and decomposed
    /// recording, replay, and statistics runtime state containers.
    /// </summary>
    [Trait("Domain", "Manager")]
    public sealed class ManagerStateDecompositionContractsTests
    {
        /// <summary>
        /// Verifies server lifecycle, remote MCAP, replay cursor, and secrets partials keep
        /// their method and field ownership separated.
        /// </summary>
        [Fact]
        public void ServerResourcePartialsKeepSeparateOwnership()
        {
            var server = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            VerifyMethod(server, "StartServer", SyntaxKind.PublicKeyword, "void", 0);
            VerifyMethod(server, "StopServer", SyntaxKind.PrivateKeyword, "void", 1, "bool", "restoreLivePublishers");
            VerifyMethod(server, "CreateTransport", SyntaxKind.PrivateKeyword, "IFoxgloveTransport");
            VerifyMethod(server, "ValidateTransportConfiguration", SyntaxKind.PrivateKeyword, "bool", 0);

            var remoteMcap = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.RemoteMcap.cs");
            VerifyInstanceField(remoteMcap, "_remoteMcapFileServer", "RemoteMcapHttpServer", SyntaxKind.PrivateKeyword);
            VerifyMethod(remoteMcap, "RefreshRemoteMcapFileServerIfNeeded", SyntaxKind.PrivateKeyword, "void", 0);
            VerifyMethod(remoteMcap, "BuildRemoteMcapFileServerOptions", SyntaxKind.PrivateKeyword, "RemoteMcapHttpOptions");
            VerifyMethod(remoteMcap, "StopRemoteMcapFileServer", SyntaxKind.PrivateKeyword, "void", 0);

            var replayCursor = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.ReplayCursor.cs");
            var startCursor = VerifyMethod(replayCursor, "StartReplayCursorEndpointIfNeeded", SyntaxKind.PrivateKeyword, "void", 0);
            VerifyMethod(replayCursor, "ShouldRunReplayCursorEndpoint", SyntaxKind.PrivateKeyword, "bool", 0);
            VerifyMethod(replayCursor, "QueueExternalReplayCursor", SyntaxKind.PrivateKeyword, "UnityReplayCursorEndpointQueueResult");
            VerifyMethod(replayCursor, "StopReplayCursorEndpoint", SyntaxKind.PrivateKeyword, "void", 0);
            Assert.True(HasCall(startCursor, "ClearReplayCursorEndpointConfig"));

            var secrets = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.Secrets.cs");
            VerifyMethod(secrets, "ResolveSharedToken", SyntaxKind.PrivateKeyword, "string", 0);
            VerifyMethod(secrets, "ResolveCertificatePassword", SyntaxKind.PrivateKeyword, "string", 0);
            VerifyMethod(secrets, "ResolveRemoteMcapFileServerToken", SyntaxKind.PrivateKeyword, "string", 0);
            VerifyMethod(secrets, "ResolveReplayCursorBridgeToken", SyntaxKind.PrivateKeyword, "string", 0);
            var resolveSecret = VerifyMethod(secrets, "ResolveSecretValue", SyntaxKind.PrivateKeyword, "string");
            Assert.Contains(resolveSecret.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
        }

        /// <summary>
        /// Verifies capture selection and endpoint retry policies route through their dedicated
        /// behavioral state boundaries.
        /// </summary>
        [Fact]
        public void ManagerWiresCaptureAndRetryStateBoundaries()
        {
            var capture = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ComponentPublishContracts.cs");
            Assert.Contains(capture.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ComponentPublisherSessionCaptureState.SelectOwned");

            var remoteMcap = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.RemoteMcap.cs");
            Assert.Contains(remoteMcap.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_remoteMcapFileServerRetry.TryExecute");

            var replayCursor = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.ReplayCursor.cs");
            Assert.Contains(replayCursor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_replayCursorEndpointRetry.TryExecute");
        }

        /// <summary>
        /// Verifies RecordingRuntimeState owns pending sidecar state while serialized recording
        /// fields remain on FoxgloveManager and its Unity script meta stays a MonoImporter asset.
        /// </summary>
        [Fact]
        public void RecordingRuntimeStatePreservesSerializedFieldLayout()
        {
            var manager = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            VerifySerializedInstanceField(manager, "_enableRecording", "bool");
            VerifySerializedInstanceField(manager, "_recordingPrefix", "string");
            VerifySerializedInstanceField(manager, "_recordingDirectory", "string");
            VerifySerializedInstanceField(manager, "_recordingChunkSizeKB", "int");
            VerifySerializedInstanceField(manager, "_recordingCompression", "McapCompressionMode");
            var recField = VerifyInstanceField(manager, "_recordingState", "RecordingRuntimeState", SyntaxKind.PrivateKeyword, SyntaxKind.ReadOnlyKeyword);
            Assert.NotNull(recField.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                recField.Initializer.Value,
                SyntaxFactory.ParseExpression("new RecordingRuntimeState()")));

            var setup = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            Assert.Contains(setup.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_recordingState.PendingSidecar"
                    && a.Right.ToString() == "pendingSidecar");
            Assert.True(HasCall(setup, "_recordingState.TakePendingSidecar"));
            Assert.True(HasCall(setup, "_recordingState.Clear"));

            var state = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/RecordingRuntimeState.cs");
            VerifyInternalSealedClass(state, "RecordingRuntimeState");
            Assert.Contains(state.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                    && !p.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && p.Type.ToString() == "SchemaEvidenceSidecarResult"
                    && p.Identifier.ValueText == "PendingSidecar");
            Assert.Contains(state.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                    && !p.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && p.Type.ToString() == "bool"
                    && p.Identifier.ValueText == "HasPendingSidecar"
                    && p.ExpressionBody != null
                    && SyntaxFactory.AreEquivalent(p.ExpressionBody.Expression, SyntaxFactory.ParseExpression("PendingSidecar != null")));
            VerifyMethod(state, "TakePendingSidecar", SyntaxKind.InternalKeyword, "SchemaEvidenceSidecarResult", 0);
            AssertMonoImporterMeta("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/RecordingRuntimeState.cs.meta");
        }

        /// <summary>
        /// Verifies ReplayRuntimeState owns replay caches while serialized replay fields remain
        /// on FoxgloveManager and its Unity script meta stays a MonoImporter asset.
        /// </summary>
        [Fact]
        public void ReplayRuntimeStatePreservesSerializedFieldLayout()
        {
            var manager = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            VerifySerializedInstanceField(manager, "_enableReplay", "bool");
            VerifySerializedInstanceField(manager, "_replayFilePath", "string");
            VerifySerializedInstanceField(manager, "_replayAutoPlay", "bool");
            VerifySerializedInstanceField(manager, "_disableLivePublishers", "bool");
            var disabledField = VerifyInstanceField(manager, "_disabledPublishers", "System.Collections.Generic.List<MonoBehaviour>", SyntaxKind.PrivateKeyword, SyntaxKind.ReadOnlyKeyword);
            Assert.NotNull(disabledField.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                disabledField.Initializer.Value,
                SyntaxFactory.ParseExpression("new()")));
            var replayField = VerifyInstanceField(manager, "_replayState", "ReplayRuntimeState", SyntaxKind.PrivateKeyword, SyntaxKind.ReadOnlyKeyword);
            Assert.NotNull(replayField.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                replayField.Initializer.Value,
                SyntaxFactory.ParseExpression("new ReplayRuntimeState()")));

            var setup = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            Assert.Contains(setup.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "_replayState.LivePublishersDisabled");
            Assert.Contains(setup.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "_disabledPublishers");

            var remoteMcap = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.RemoteMcap.cs");
            Assert.Contains(remoteMcap.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "_replayState.CachedReplayFilePathInput");
            Assert.Contains(remoteMcap.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "_replayState.CachedResolvedReplayFilePath");

            var state = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/ReplayRuntimeState.cs");
            VerifyInternalSealedClass(state, "ReplayRuntimeState");
            var cachedInput = VerifyInstanceField(state, "CachedReplayFilePathInput", "string", SyntaxKind.InternalKeyword);
            Assert.True(cachedInput.Initializer == null || cachedInput.Initializer.Value.IsKind(SyntaxKind.NullLiteralExpression));
            var cachedResolved = VerifyInstanceField(state, "CachedResolvedReplayFilePath", "string", SyntaxKind.InternalKeyword);
            Assert.True(cachedResolved.Initializer == null || cachedResolved.Initializer.Value.IsKind(SyntaxKind.NullLiteralExpression));
            VerifyInstanceField(state, "LivePublishersDisabled", "bool", SyntaxKind.InternalKeyword);
            VerifyMethod(state, "InvalidateResolvedReplayFilePathCache", SyntaxKind.InternalKeyword, "void", 0);
            AssertMonoImporterMeta("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/ReplayRuntimeState.cs.meta");
        }

        /// <summary>
        /// Verifies StatisticsRuntimeState owns diagnostics state while serialized diagnostics
        /// fields remain on FoxgloveManager.Diagnostics and its meta stays a MonoImporter asset.
        /// </summary>
        [Fact]
        public void StatisticsRuntimeStatePreservesSerializedFieldLayout()
        {
            var manager = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            var statsField = VerifyInstanceField(manager, "_statisticsState", "StatisticsRuntimeState", SyntaxKind.PrivateKeyword, SyntaxKind.ReadOnlyKeyword);
            Assert.NotNull(statsField.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                statsField.Initializer.Value,
                SyntaxFactory.ParseExpression("new StatisticsRuntimeState()")));

            var diagnostics = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            VerifySerializedInstanceField(diagnostics, "_publishCadenceDiagnosticsEnabled", "bool");
            VerifySerializedInstanceField(diagnostics, "_publishCadenceDiagnosticsSummaryIntervalSeconds", "float", "Min(0.5f)");
            VerifySerializedInstanceField(diagnostics, "_frameStallDiagnosticsEnabled", "bool");
            VerifySerializedInstanceField(diagnostics, "_frameStallDiagnosticsThresholdMs", "float", "Min(10f)");
            VerifySerializedInstanceField(diagnostics, "_frameStallStageTimingDiagnosticsEnabled", "bool");
            foreach (var member in new[]
            {
                "_statisticsState.PublishCadenceDiagnostics",
                "_statisticsState.NextPublishCadenceDiagnosticsSummaryTime",
                "_statisticsState.LastFrameStallDiagnosticsTime",
                "_statisticsState.FrameStallStageRuntimeTickMs",
            })
            {
                Assert.Contains(diagnostics.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                    m => m.ToString() == member);
            }

            var state = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/StatisticsRuntimeState.cs");
            VerifyInternalSealedClass(state, "StatisticsRuntimeState");
            VerifyInternalSealedClass(state, "PublishCadenceDiagnostics");
            var cadenceField = VerifyInstanceField(state, "PublishCadenceDiagnostics", "PublishCadenceDiagnostics", SyntaxKind.InternalKeyword, SyntaxKind.ReadOnlyKeyword);
            Assert.NotNull(cadenceField.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                cadenceField.Initializer.Value,
                SyntaxFactory.ParseExpression("new()")));
            AssertDefaultZero(VerifyInstanceField(state, "NextPublishCadenceDiagnosticsSummaryTime", "double", SyntaxKind.InternalKeyword));
            AssertDefaultZero(VerifyInstanceField(state, "LastFrameStallDiagnosticsTime", "double", SyntaxKind.InternalKeyword));
            VerifyInstanceField(state, "PublishCadenceDiagnosticsWasEnabled", "bool", SyntaxKind.InternalKeyword);
            VerifyInstanceField(state, "FrameStallDiagnosticsWasEnabled", "bool", SyntaxKind.InternalKeyword);
            VerifyMethod(state, "ResetFrameStallDiagnostics", SyntaxKind.InternalKeyword, "void", 0);
            VerifyMethod(state, "ResetFrameStallStageTimingValues", SyntaxKind.InternalKeyword, "void", 0);
            AssertMonoImporterMeta("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/StatisticsRuntimeState.cs.meta");
        }

        private static void AssertMonoImporterMeta(string relativePath)
        {
            var lines = File.ReadAllLines(ResolveFile(relativePath));
            Assert.Contains(lines, line => line == "MonoImporter:");
        }

        private static void VerifyInternalSealedClass(SyntaxNode root, string className)
        {
            Assert.Contains(root.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == className
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.SealedKeyword)));
        }

        private static VariableDeclaratorSyntax VerifyInstanceField(
            SyntaxNode root,
            string fieldName,
            string expectedType,
            params SyntaxKind[] requiredModifiers)
        {
            var declarator = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.Equal(expectedType, decl.Declaration.Type.ToString());
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            foreach (var modifier in requiredModifiers)
                Assert.Contains(decl.Modifiers, m => m.IsKind(modifier));
            if (expectedType == "bool")
            {
                Assert.True(declarator.Initializer == null
                    || declarator.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression));
            }
            return declarator;
        }

        private static void AssertDefaultZero(VariableDeclaratorSyntax declarator)
        {
            Assert.True(declarator.Initializer == null
                || (declarator.Initializer.Value is LiteralExpressionSyntax literal
                    && literal.IsKind(SyntaxKind.NumericLiteralExpression)
                    && literal.Token.Value is IConvertible value
                    && value.ToDouble(System.Globalization.CultureInfo.InvariantCulture) == 0d));
        }

        private static void VerifySerializedInstanceField(
            SyntaxNode root,
            string fieldName,
            string expectedType,
            string requiredExtraAttribute = null)
        {
            var declarator = VerifyInstanceField(root, fieldName, expectedType, SyntaxKind.PrivateKeyword);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword) || m.IsKind(SyntaxKind.ConstKeyword));
            var attrs = decl.AttributeLists.SelectMany(a => a.Attributes).ToList();
            Assert.Contains(attrs, a => a.Name.ToString() == "SerializeField");
            if (requiredExtraAttribute != null)
            {
                Assert.Contains(attrs, a => a.ToString().Replace(" ", string.Empty) == requiredExtraAttribute.Replace(" ", string.Empty));
            }
        }

        private static MethodDeclarationSyntax VerifyMethod(
            SyntaxNode root,
            string methodName,
            SyntaxKind accessModifier,
            string returnType,
            int? expectedParamCount = null,
            string firstParamType = null,
            string firstParamName = null)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName
                    && m.Modifiers.Any(mod => mod.IsKind(accessModifier))
                    && m.ReturnType.ToString() == returnType
                    && (!expectedParamCount.HasValue || m.ParameterList.Parameters.Count == expectedParamCount.Value)
                    && (firstParamType == null || (m.ParameterList.Parameters.Count > 0 && m.ParameterList.Parameters[0].Type?.ToString() == firstParamType))
                    && (firstParamName == null || (m.ParameterList.Parameters.Count > 0 && m.ParameterList.Parameters[0].Identifier.ValueText == firstParamName)));
            return method;
        }

        private static bool HasCall(SyntaxNode root, string expressionText)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText && i.ArgumentList.Arguments.Count == 0);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath)
        {
            var fullPath = ResolveFile(relativePath);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}
