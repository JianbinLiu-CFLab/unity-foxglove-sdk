// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST structural contracts covering OpenH264 manifest/checker/sidecar, manager publish topic validation, and parameter component teardown.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class OpenH264AndTopicLifecycleContractTests
    {
        [Fact]
        public void OpenH264ManifestExecutableCheckAndSidecarContracts()
        {
            // Pinned Cisco OpenH264 v2.6.0 manifest metadata and attribution.
            var manifestRoot = ParseOpenH264ContractCSharp(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryManifest.cs");
            var manifestConsts = manifestRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .ToDictionary(v => v.Identifier.ValueText, v => v.Initializer?.Value.ToString() ?? "", StringComparer.Ordinal);
            Assert.Equal("\"v2.6.0\"", manifestConsts["Version"]);
            Assert.Equal("\"openh264-2.6.0-win64.dll.bz2\"", manifestConsts["AssetName"]);
            Assert.Equal("\"openh264-2.6.0-win64.dll\"", manifestConsts["DllFileName"]);
            Assert.Equal("\"https://ciscobinary.openh264.org/openh264-2.6.0-win64.dll.bz2\"", manifestConsts["DownloadUrl"]);
            Assert.Equal("\"https://www.openh264.org/BINARY_LICENSE.txt\"", manifestConsts["BinaryLicenseUrl"]);
            Assert.Equal("\"OpenH264 Video Codec provided by Cisco Systems, Inc.\"", manifestConsts["Attribution"]);
            Assert.Equal("\"DAB5F2A872777F9A58B69BFA9FBCF20D9F82F2D6EC91383FD70BFF49BD34AC9F\"", manifestConsts["CompressedAssetSha256"]);
            Assert.Equal("\"2076CB5675EC6C1A4C70E7A2A322552F547B6EEED649D6DFCD9E02A543B24691\"", manifestConsts["DllSha256"]);
            Assert.Matches("^[0-9A-Fa-f]{64}$", manifestConsts["CompressedAssetSha256"].Trim('"'));
            Assert.Matches("^[0-9A-Fa-f]{64}$", manifestConsts["DllSha256"].Trim('"'));
            Assert.DoesNotContain(
                manifestRoot.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains("releases/latest", StringComparison.OrdinalIgnoreCase));

            // Downloader bounds body copy with safe file handle, timeout CTS, and MaxCompressedAssetBytes.
            var downloadRoot = ParseOpenH264ContractCSharp(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/Decomposed/OpenH264OfficialBinaryInstaller/Download.cs");
            var downloadFile = Assert.Single(
                downloadRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "DownloadFile");
            Assert.Contains(downloadFile.ParameterList.Parameters,
                p => p.Type?.ToString() == "OpenH264WindowsSafeFile" && p.Identifier.ValueText == "destination");
            Assert.Contains(downloadFile.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "CancellationTokenSource"
                     && o.ArgumentList?.Arguments.Count == 1
                     && o.ArgumentList.Arguments[0].ToString() == "DownloadBodyTimeoutMs");
            var writeCall = Assert.Single(
                downloadFile.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "destination.WriteFromStream");
            Assert.Equal("MaxCompressedAssetBytes", writeCall.ArgumentList.Arguments[1].ToString());
            Assert.Equal("cts.Token", writeCall.ArgumentList.Arguments[2].ToString());
            Assert.DoesNotContain(
                downloadRoot.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains("releases/latest", StringComparison.OrdinalIgnoreCase));

            // OpenH264ExecutableCheck requires validated length-prefixed decodable H.264 access unit before reporting Found.
            var checkRoot = ParseOpenH264ContractCSharp(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264ExecutableCheck.cs");
            var checkMethod = Assert.Single(
                checkRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Check");
            Assert.Contains(checkMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "hasAccessUnit"
                     && v.Initializer?.Value is InvocationExpressionSyntax inv
                     && OpenH264ContractInvokedName(inv) == "TryValidateLengthPrefixedAccessUnit");
            var foundIf = Assert.Single(
                checkMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition.ToString() == "process.ExitCode == 0 && hasAccessUnit");
            Assert.Contains(foundIf.Statement.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "OpenH264ExecutableStatus.Found");

            var validateAu = Assert.Single(
                checkRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryValidateLengthPrefixedAccessUnit");
            Assert.Contains(validateAu.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "headerBytes" && v.Initializer?.Value.ToString() == "protocolV2 ? 12 : 4");
            Assert.Contains(validateAu.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "lengthOffset" && v.Initializer?.Value.ToString() == "protocolV2 ? 8 : 0");
            var lengthDecl = Assert.Single(
                validateAu.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "length");
            Assert.Equal(
                "stdout[lengthOffset] | (stdout[lengthOffset + 1] << 8) | (stdout[lengthOffset + 2] << 16) | (stdout[lengthOffset + 3] << 24)",
                System.Text.RegularExpressions.Regex.Replace(lengthDecl.Initializer?.Value.ToString() ?? "", @"\s+", " ").Trim());
            foreach (var guardCond in new[]
            {
                "length <= 0",
                "length > MaxProbeAccessUnitBytes",
                "stdout.Length < headerBytes + length",
                "!H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(payload)",
            })
            {
                var guardIf = Assert.Single(
                    validateAu.DescendantNodes().OfType<IfStatementSyntax>(),
                    ifs => ifs.Condition.ToString() == guardCond);
                Assert.Contains(
                    guardIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                    r => r.Expression?.IsKind(SyntaxKind.FalseLiteralExpression) == true);
            }
            var copyCall = Assert.Single(
                validateAu.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Buffer.BlockCopy");
            Assert.Equal("stdout", copyCall.ArgumentList.Arguments[0].ToString());
            Assert.Equal("headerBytes", copyCall.ArgumentList.Arguments[1].ToString());
            Assert.Equal("payload", copyCall.ArgumentList.Arguments[2].ToString());
            Assert.Equal("0", copyCall.ArgumentList.Arguments[3].ToString());
            Assert.Equal("length", copyCall.ArgumentList.Arguments[4].ToString());

            // OpenH264EncoderSidecar stdout reader handles skip sentinel and bounds check inside BOTH v2 and legacy branches.
            var workerRoot = ParseOpenH264ContractCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/Decomposed/OpenH264EncoderSidecar/WorkerLifecycle.cs");
            var protoBranchIf = Assert.Single(
                workerRoot.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition.ToString() == "Volatile.Read(ref _helperProtocolVersion) >= 2");
            Assert.NotNull(protoBranchIf.Else);
            foreach (var branch in new[] { protoBranchIf.Statement, protoBranchIf.Else.Statement })
            {
                var skipIf = Assert.Single(
                    branch.DescendantNodes().OfType<IfStatementSyntax>(),
                    ifs => ifs.Condition.ToString() == "length == 0");
                Assert.Contains(skipIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => OpenH264ContractInvokedName(i) == "AcceptHelperSkippedAccessUnit");
                Assert.Contains(skipIf.Statement.DescendantNodes().OfType<ContinueStatementSyntax>(), _ => true);
                var boundIf = Assert.Single(
                    branch.DescendantNodes().OfType<IfStatementSyntax>(),
                    ifs => ifs.Condition.ToString() == "length < 0 || length > MaxAccessUnitBytes");
                Assert.Contains(boundIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => OpenH264ContractInvokedName(i) == "RetireFailedProcess");
                Assert.Contains(boundIf.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(), _ => true);
                var alloc = Assert.Single(
                    branch.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    a => a.Type.ElementType.ToString() == "byte" && a.Type.RankSpecifiers.ToString() == "[length]");
                Assert.True(boundIf.Span.End <= alloc.SpanStart, "Bounds check must precede byte[length] allocation in both reader branches.");
            }
        }

        [Fact]
        public void TopicValidationAndParameterLifecycleContracts()
        {
            // All 6 manager publish/prepare entry points gate on !TryValidatePublishTopic(...) and return early.
            var pubRoot = ParseOpenH264ContractCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            var expectedOperations = new[]
            {
                "\"prepare schema publish\"",
                "\"prepare MsgPack publish\"",
                "\"publish JSON\"",
                "\"publish Terun JSON\"",
                "\"publish Protobuf\"",
                "\"publish MsgPack\"",
            };
            var guardIfs = pubRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Where(ifs => ifs.Condition is PrefixUnaryExpressionSyntax notExpr
                              && notExpr.IsKind(SyntaxKind.LogicalNotExpression)
                              && notExpr.Operand is InvocationExpressionSyntax inv
                              && OpenH264ContractInvokedName(inv) == "TryValidatePublishTopic")
                .ToArray();
            foreach (var opLiteral in expectedOperations)
            {
                var matchingIf = Assert.Single(
                    guardIfs,
                    ifs => ((InvocationExpressionSyntax)((PrefixUnaryExpressionSyntax)ifs.Condition).Operand)
                           .ArgumentList.Arguments[1].ToString() == opLiteral);
                var validateCall = (InvocationExpressionSyntax)((PrefixUnaryExpressionSyntax)matchingIf.Condition).Operand;
                Assert.Equal("topic", validateCall.ArgumentList.Arguments[0].ToString());
                Assert.Contains(matchingIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), _ => true);
            }

            var isValidTopic = Assert.Single(
                pubRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "IsValidPublishTopic");
            Assert.Contains(isValidTopic.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TopicNameNormalizer.IsValidPublishTopic");

            var tryValidate = Assert.Single(
                pubRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryValidatePublishTopic");
            Assert.Contains(tryValidate.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "_warningDebounceState.LastInvalidPublishTopicWarningKey");

            // FoxgloveParameterComponent unregisters owned parameters on both OnDisable and OnDestroy.
            var paramCompRoot = ParseOpenH264ContractCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Parameters/FoxgloveParameterComponent.cs");
            foreach (var hook in new[] { "OnDisable", "OnDestroy" })
            {
                var hookMethod = Assert.Single(
                    paramCompRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Identifier.ValueText == hook);
                Assert.Contains(hookMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => OpenH264ContractInvokedName(i) == "UnregisterRegisteredParameters");
            }
            var unregisterMethod = Assert.Single(
                paramCompRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "UnregisterRegisteredParameters");
            Assert.Contains(unregisterMethod.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.ToString() == "registration?.Dispose()");

            // Publisher gates both PublishMsgPack and Publish on !TryPreparePublishPayload(out var resolution) and reuses resolution.
            var pubClassRoot = ParseOpenH264ContractCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisher.cs");
            var updateMethod = Assert.Single(
                pubClassRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Update");
            var prepIf = Assert.Single(
                updateMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition.ToString() == "!TryPreparePublishPayload(out var resolution)");
            Assert.Contains(prepIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), _ => true);
            var publishMsgPackCall = Assert.Single(
                updateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => OpenH264ContractInvokedName(i) == "PublishMsgPack"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[2].ToString() == "resolution");
            var publishCall = Assert.Single(
                updateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => OpenH264ContractInvokedName(i) == "Publish"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[2].ToString() == "resolution");
            Assert.True(prepIf.Span.End <= publishMsgPackCall.SpanStart && prepIf.Span.End <= publishCall.SpanStart,
                "FoxglovePublisher.Update must gate both PublishMsgPack and Publish on TryPreparePublishPayload(out var resolution).");
        }

        private static CompilationUnitSyntax ParseOpenH264ContractCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string OpenH264ContractInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }
    }
}
