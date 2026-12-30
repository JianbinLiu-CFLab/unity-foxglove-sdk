// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: Hot-path single-bounds-check AST contracts and malformed-frame decoder coverage for BinaryEncoding.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    /// <summary>
    /// Verifies BinaryEncoding reusable-buffer hot-path contracts (single unconditional full-frame
    /// bounds check followed by unchecked little-endian writes), wire-format header constants,
    /// full-frame write atomicity, and malformed decoder inputs.
    /// </summary>
    [Trait("Phase", "164-13")]
    [Trait("Domain", "Protocol")]
    public sealed class BinaryEncodingHotPathContractTests
    {
        [Fact]
        public void FixedBinaryFrameHeaderLengthConstantsMatchWireFormat()
        {
            Assert.Equal(13, BinaryEncoding.ServerMessageDataHeaderLength);
            Assert.Equal(9, BinaryEncoding.TimeFrameLength);

            var emptyMessageFrame = BinaryEncoding.EncodeServerMessageData(1u, 2UL, Array.Empty<byte>());
            var timeFrame = BinaryEncoding.EncodeTime(2UL);

            Assert.Equal(BinaryEncoding.ServerMessageDataHeaderLength, emptyMessageFrame.Length);
            Assert.Equal(BinaryEncoding.TimeFrameLength, timeFrame.Length);
        }

        [Fact]
        public void MessageDataReusableEncoderValidatesFullFrameBoundsOnceBeforeUncheckedWrites()
        {
            var root = ParseBinaryEncodingSyntaxRoot();
            var method = FindBinaryEncodingMethod(
                root,
                "EncodeServerMessageData",
                isPublic: true,
                expectedParameterCount: 5,
                firstParameterType: "byte[]");

            Assert.NotNull(method.Body);
            var invocations = method.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .ToArray();

            var validateCalls = invocations
                .Where(inv => string.Equals(ExtractInvokedMethodName(inv), "ValidateBufferRange", StringComparison.Ordinal))
                .ToArray();
            var uncheckedU32Calls = invocations
                .Where(inv => string.Equals(ExtractInvokedMethodName(inv), "WriteU32LEUnchecked", StringComparison.Ordinal))
                .ToArray();
            var uncheckedU64Calls = invocations
                .Where(inv => string.Equals(ExtractInvokedMethodName(inv), "WriteU64LEUnchecked", StringComparison.Ordinal))
                .ToArray();
            var blockCopyCalls = invocations
                .Where(inv => string.Equals(ExtractInvokedMethodName(inv), "BlockCopy", StringComparison.Ordinal))
                .ToArray();
            var checkedWriteCalls = invocations
                .Where(inv =>
                {
                    var name = ExtractInvokedMethodName(inv);
                    return string.Equals(name, "WriteU32LE", StringComparison.Ordinal)
                        || string.Equals(name, "WriteU64LE", StringComparison.Ordinal);
                })
                .ToArray();

            var validateCall = Assert.Single(validateCalls);
            Assert.Equal(3, validateCall.ArgumentList.Arguments.Count);
            Assert.True(SyntaxFactory.AreEquivalent(
                validateCall.ArgumentList.Arguments[0].Expression,
                SyntaxFactory.ParseExpression("destination")));
            Assert.True(SyntaxFactory.AreEquivalent(
                validateCall.ArgumentList.Arguments[1].Expression,
                SyntaxFactory.ParseExpression("offset")));
            Assert.True(SyntaxFactory.AreEquivalent(
                validateCall.ArgumentList.Arguments[2].Expression,
                SyntaxFactory.ParseExpression("GetServerMessageDataFrameLength(payload.Length)")));

            // ValidateBufferRange must execute unconditionally once as a top-level statement before any buffer write.
            var topLevelStatements = method.Body.Statements;
            var validateStatementIndex = FindTopLevelExpressionStatementIndex(topLevelStatements, validateCall);
            Assert.True(validateStatementIndex >= 0, "ValidateBufferRange must be a top-level unconditional statement.");

            var firstDestinationWrite = method.DescendantNodes()
                .OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left is ElementAccessExpressionSyntax elem
                            && SyntaxFactory.AreEquivalent(elem.Expression, SyntaxFactory.ParseExpression("destination")));
            var uncheckedU32Call = Assert.Single(uncheckedU32Calls);
            var uncheckedU64Call = Assert.Single(uncheckedU64Calls);
            var blockCopyCall = Assert.Single(blockCopyCalls);

            Assert.True(validateCall.Span.End < firstDestinationWrite.SpanStart);
            Assert.True(validateCall.Span.End < uncheckedU32Call.SpanStart);
            Assert.True(validateCall.Span.End < uncheckedU64Call.SpanStart);
            Assert.True(validateCall.Span.End < blockCopyCall.SpanStart);
            Assert.Empty(checkedWriteCalls);
            Assert.Empty(method.DescendantNodes().OfType<IfStatementSyntax>());
            Assert.Empty(method.DescendantNodes().OfType<ForStatementSyntax>());
            Assert.Empty(method.DescendantNodes().OfType<WhileStatementSyntax>());

            Assert.True(method.DescendantNodes()
                .OfType<IdentifierNameSyntax>()
                .Any(id => string.Equals(id.Identifier.ValueText, "ServerMessageDataHeaderLength", StringComparison.Ordinal)));
        }

        [Fact]
        public void TimeReusableEncoderValidatesBoundsOnceBeforeUncheckedWrite()
        {
            var root = ParseBinaryEncodingSyntaxRoot();
            var method = FindBinaryEncodingMethod(
                root,
                "EncodeTime",
                isPublic: true,
                expectedParameterCount: 3,
                firstParameterType: "byte[]");

            Assert.NotNull(method.Body);
            var invocations = method.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .ToArray();

            var validateCalls = invocations
                .Where(inv => string.Equals(ExtractInvokedMethodName(inv), "ValidateBufferRange", StringComparison.Ordinal))
                .ToArray();
            var uncheckedU64Calls = invocations
                .Where(inv => string.Equals(ExtractInvokedMethodName(inv), "WriteU64LEUnchecked", StringComparison.Ordinal))
                .ToArray();
            var checkedWriteCalls = invocations
                .Where(inv =>
                {
                    var name = ExtractInvokedMethodName(inv);
                    return string.Equals(name, "WriteU32LE", StringComparison.Ordinal)
                        || string.Equals(name, "WriteU64LE", StringComparison.Ordinal);
                })
                .ToArray();

            var validateCall = Assert.Single(validateCalls);
            Assert.Equal(3, validateCall.ArgumentList.Arguments.Count);
            Assert.True(SyntaxFactory.AreEquivalent(
                validateCall.ArgumentList.Arguments[0].Expression,
                SyntaxFactory.ParseExpression("destination")));
            Assert.True(SyntaxFactory.AreEquivalent(
                validateCall.ArgumentList.Arguments[1].Expression,
                SyntaxFactory.ParseExpression("offset")));
            Assert.True(SyntaxFactory.AreEquivalent(
                validateCall.ArgumentList.Arguments[2].Expression,
                SyntaxFactory.ParseExpression("TimeFrameLength")));

            var topLevelStatements = method.Body.Statements;
            Assert.Equal(0, FindTopLevelExpressionStatementIndex(topLevelStatements, validateCall));

            var firstDestinationWrite = method.DescendantNodes()
                .OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left is ElementAccessExpressionSyntax elem
                            && SyntaxFactory.AreEquivalent(elem.Expression, SyntaxFactory.ParseExpression("destination")));
            var uncheckedU64Call = Assert.Single(uncheckedU64Calls);

            Assert.True(validateCall.Span.End < firstDestinationWrite.SpanStart);
            Assert.True(validateCall.Span.End < uncheckedU64Call.SpanStart);
            Assert.Empty(checkedWriteCalls);
            Assert.Empty(method.DescendantNodes().OfType<IfStatementSyntax>());
        }

        [Fact]
        public void UncheckedWriteHelpersPerformOnlyDirectByteStoresWithoutBoundsChecks()
        {
            var root = ParseBinaryEncodingSyntaxRoot();
            VerifyUncheckedWriteHelper(root, "WriteU32LEUnchecked", expectedByteWriteCount: 4);
            VerifyUncheckedWriteHelper(root, "WriteU64LEUnchecked", expectedByteWriteCount: 8);
        }

        [Fact]
        public void MessageDataReusableEncoderRejectsInsufficientPayloadSpaceWithoutWritingHeader()
        {
            const int offset = 2;
            var payload = new byte[] { 0x11, 0x22, 0x33, 0x44 };

            // Header (13 bytes) and first 3 payload bytes fit, but final payload byte overflows by 1 byte.
            var shortForPayload = new byte[offset + BinaryEncoding.ServerMessageDataHeaderLength + payload.Length - 1];
            Array.Fill(shortForPayload, (byte)0xCC);

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BinaryEncoding.EncodeServerMessageData(shortForPayload, offset, 0x10203040u, 0x0102030405060708UL, payload));
            Assert.All(shortForPayload, b => Assert.Equal((byte)0xCC, b));

            // Null destination and negative offset must also fail cleanly before writing.
            Assert.Throws<ArgumentNullException>(() =>
                BinaryEncoding.EncodeServerMessageData(null, 0, 1u, 2UL, payload));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BinaryEncoding.EncodeServerMessageData(shortForPayload, -1, 1u, 2UL, payload));
            Assert.All(shortForPayload, b => Assert.Equal((byte)0xCC, b));

            // Exact full-frame capacity succeeds without disturbing prefix guard bytes.
            var exactFit = new byte[offset + BinaryEncoding.ServerMessageDataHeaderLength + payload.Length];
            Array.Fill(exactFit, (byte)0xCC);
            BinaryEncoding.EncodeServerMessageData(exactFit, offset, 0x10203040u, 0x0102030405060708UL, payload);

            Assert.Equal((byte)0xCC, exactFit[0]);
            Assert.Equal((byte)0xCC, exactFit[1]);
            Assert.Equal(ServerOpcode.MessageData, exactFit[offset]);
            Assert.Equal(payload, new[] { exactFit[offset + 13], exactFit[offset + 14], exactFit[offset + 15], exactFit[offset + 16] });
        }

        [Fact]
        public void TryDecodeServerMessageDataRejectsNullTruncatedAndWrongOpcodeFrames()
        {
            Assert.False(BinaryEncoding.TryDecodeServerMessageData(null, out var nullSubId, out var nullTime, out var nullPayload));
            Assert.Equal(0u, nullSubId);
            Assert.Equal(0UL, nullTime);
            Assert.Null(nullPayload);

            Assert.False(BinaryEncoding.TryDecodeServerMessageData(Array.Empty<byte>(), out var emptySubId, out var emptyTime, out var emptyPayload));
            Assert.Equal(0u, emptySubId);
            Assert.Equal(0UL, emptyTime);
            Assert.Null(emptyPayload);

            var truncated = new byte[BinaryEncoding.ServerMessageDataHeaderLength - 1];
            truncated[0] = ServerOpcode.MessageData;
            Assert.False(BinaryEncoding.TryDecodeServerMessageData(truncated, out var truncSubId, out var truncTime, out var truncPayload));
            Assert.Equal(0u, truncSubId);
            Assert.Equal(0UL, truncTime);
            Assert.Null(truncPayload);

            foreach (var badOpcode in new byte[] { ServerOpcode.Time, 0x00, 0xFF })
            {
                var wrongOpcode = new byte[BinaryEncoding.ServerMessageDataHeaderLength];
                wrongOpcode[0] = badOpcode;
                Assert.False(BinaryEncoding.TryDecodeServerMessageData(wrongOpcode, out var badSubId, out var badTime, out var badPayload));
                Assert.Equal(0u, badSubId);
                Assert.Equal(0UL, badTime);
                Assert.Null(badPayload);
            }

            var headerOnly = new byte[BinaryEncoding.ServerMessageDataHeaderLength];
            headerOnly[0] = ServerOpcode.MessageData;
            headerOnly[1] = 0x78;
            headerOnly[2] = 0x56;
            headerOnly[3] = 0x34;
            headerOnly[4] = 0x12;
            headerOnly[5] = 0x01;
            Assert.True(BinaryEncoding.TryDecodeServerMessageData(headerOnly, out var okSubId, out var okTime, out var okPayload));
            Assert.Equal(0x12345678u, okSubId);
            Assert.Equal(1UL, okTime);
            Assert.NotNull(okPayload);
            Assert.Empty(okPayload);
        }

        private static void VerifyUncheckedWriteHelper(
            SyntaxNode root,
            string helperName,
            int expectedByteWriteCount)
        {
            var helper = FindBinaryEncodingMethod(
                root,
                helperName,
                isPublic: false,
                expectedParameterCount: 3,
                firstParameterType: "byte[]");

            Assert.NotNull(helper.Body);
            Assert.Empty(helper.DescendantNodes().OfType<InvocationExpressionSyntax>());
            Assert.Empty(helper.DescendantNodes().OfType<IfStatementSyntax>());
            Assert.Empty(helper.DescendantNodes().OfType<ThrowStatementSyntax>());
            Assert.Empty(helper.DescendantNodes().OfType<ThrowExpressionSyntax>());
            Assert.Equal(expectedByteWriteCount, helper.Body.Statements.Count);

            var bufferStores = helper.Body.Statements
                .Select(statement => Assert.IsType<ExpressionStatementSyntax>(statement).Expression)
                .Select(expr => Assert.IsType<AssignmentExpressionSyntax>(expr))
                .Where(assign => assign.Left is ElementAccessExpressionSyntax elem
                                 && SyntaxFactory.AreEquivalent(elem.Expression, SyntaxFactory.ParseExpression("buf")))
                .ToArray();
            Assert.Equal(expectedByteWriteCount, bufferStores.Length);
        }

        private static int FindTopLevelExpressionStatementIndex(
            SyntaxList<StatementSyntax> statements,
            InvocationExpressionSyntax targetInvocation)
        {
            for (var i = 0; i < statements.Count; i++)
            {
                if (statements[i] is ExpressionStatementSyntax exprStmt
                    && ReferenceEquals(exprStmt.Expression, targetInvocation))
                {
                    return i;
                }
            }

            return -1;
        }

        private static SyntaxNode ParseBinaryEncodingSyntaxRoot()
        {
            var path = Path.Combine(
                LocateRepoRoot(),
                "Packages",
                "backends", "dev.terun.foxglove",
                "Runtime",
                "Protocol",
                "BinaryEncoding.cs");
            Assert.True(File.Exists(path), "BinaryEncoding.cs not found at: " + path);
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path));
            Assert.Empty(tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
            return tree.GetRoot();
        }

        private static MethodDeclarationSyntax FindBinaryEncodingMethod(
            SyntaxNode root,
            string methodName,
            bool isPublic,
            int expectedParameterCount,
            string firstParameterType)
        {
            var visibilityKeyword = isPublic ? SyntaxKind.PublicKeyword : SyntaxKind.PrivateKeyword;
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m =>
                    string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal)
                    && m.Modifiers.Any(mod => mod.IsKind(visibilityKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ParameterList.Parameters.Count == expectedParameterCount
                    && m.ParameterList.Parameters[0].Type != null
                    && string.Equals(m.ParameterList.Parameters[0].Type.ToString(), firstParameterType, StringComparison.Ordinal));
        }

        private static string ExtractInvokedMethodName(InvocationExpressionSyntax invocation)
        {
            return invocation.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                GenericNameSyntax gen => gen.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                _ => string.Empty
            };
        }

        private static string LocateRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from: " + AppContext.BaseDirectory);
        }

        [Fact]
        public void ReusableBinaryFrameEncodersAndCachedJsonEncodingMatchWireBytes()
        {
            var payload = new byte[] { 0xAA, 0xBB, 0xCC };
            var allocatedMessage = BinaryEncoding.EncodeServerMessageData(0x01020304u, 0x0102030405060708ul, payload);
            var pooledMessage = new byte[allocatedMessage.Length + 4];
            BinaryEncoding.EncodeServerMessageData(pooledMessage, 2, 0x01020304u, 0x0102030405060708ul, payload);
            Assert.Equal(allocatedMessage.Length, BinaryEncoding.GetServerMessageDataFrameLength(payload.Length));
            Assert.Equal(allocatedMessage, pooledMessage.Skip(2).Take(allocatedMessage.Length).ToArray());

            var allocatedTime = BinaryEncoding.EncodeTime(0x0102030405060708ul);
            var pooledTime = new byte[allocatedTime.Length + 3];
            BinaryEncoding.EncodeTime(pooledTime, 1, 0x0102030405060708ul);
            Assert.Equal(BinaryEncoding.TimeFrameLength, allocatedTime.Length);
            Assert.Equal(allocatedTime, pooledTime.Skip(1).Take(allocatedTime.Length).ToArray());

            var jsonResponse = BinaryEncoding.EncodeServerServiceCallResponse(1, 2, "json", new byte[] { 3 });
            Assert.Equal(4u, BinaryEncoding.ReadU32LE(jsonResponse, 9));
        }
    }
}
