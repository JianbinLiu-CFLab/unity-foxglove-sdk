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
    /// Verifies BinaryEncoding reusable-buffer hot-path contracts (single bounds check followed by
    /// unchecked little-endian writes), wire-format header constants, and malformed decoder inputs.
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
        public void MessageDataReusableEncoderValidatesBoundsOnceBeforeUncheckedWrites()
        {
            var root = ParseBinaryEncodingSyntaxRoot();
            var method = FindReusableBinaryEncodingMethod(
                root,
                "EncodeServerMessageData",
                expectedParameterCount: 5);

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
            var checkedWriteCalls = invocations
                .Where(inv =>
                {
                    var name = ExtractInvokedMethodName(inv);
                    return string.Equals(name, "WriteU32LE", StringComparison.Ordinal)
                        || string.Equals(name, "WriteU64LE", StringComparison.Ordinal);
                })
                .ToArray();

            var validateCall = Assert.Single(validateCalls);
            Assert.True(validateCall.ArgumentList.Arguments.Count == 3);
            Assert.True(SyntaxFactory.AreEquivalent(
                validateCall.ArgumentList.Arguments[0].Expression,
                SyntaxFactory.ParseExpression("destination")));

            var uncheckedU32Call = Assert.Single(uncheckedU32Calls);
            var uncheckedU64Call = Assert.Single(uncheckedU64Calls);
            Assert.True(validateCall.Span.End < uncheckedU32Call.SpanStart);
            Assert.True(validateCall.Span.End < uncheckedU64Call.SpanStart);
            Assert.Empty(checkedWriteCalls);

            Assert.True(method.DescendantNodes()
                .OfType<IdentifierNameSyntax>()
                .Any(id => string.Equals(id.Identifier.ValueText, "ServerMessageDataHeaderLength", StringComparison.Ordinal)));
        }

        [Fact]
        public void TimeReusableEncoderValidatesBoundsOnceBeforeUncheckedWrite()
        {
            var root = ParseBinaryEncodingSyntaxRoot();
            var method = FindReusableBinaryEncodingMethod(
                root,
                "EncodeTime",
                expectedParameterCount: 3);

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
            Assert.True(validateCall.ArgumentList.Arguments.Count == 3);
            Assert.True(SyntaxFactory.AreEquivalent(
                validateCall.ArgumentList.Arguments[0].Expression,
                SyntaxFactory.ParseExpression("destination")));
            Assert.True(SyntaxFactory.AreEquivalent(
                validateCall.ArgumentList.Arguments[2].Expression,
                SyntaxFactory.ParseExpression("TimeFrameLength")));

            var uncheckedU64Call = Assert.Single(uncheckedU64Calls);
            Assert.True(validateCall.Span.End < uncheckedU64Call.SpanStart);
            Assert.Empty(checkedWriteCalls);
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

        private static SyntaxNode ParseBinaryEncodingSyntaxRoot()
        {
            var path = Path.Combine(
                LocateRepoRoot(),
                "Packages",
                "dev.unity2foxglove.sdk",
                "Runtime",
                "Protocol",
                "BinaryEncoding.cs");
            Assert.True(File.Exists(path), "BinaryEncoding.cs not found at: " + path);
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path));
            Assert.Empty(tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
            return tree.GetRoot();
        }

        private static MethodDeclarationSyntax FindReusableBinaryEncodingMethod(
            SyntaxNode root,
            string methodName,
            int expectedParameterCount)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m =>
                    string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal)
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ParameterList.Parameters.Count == expectedParameterCount
                    && m.ParameterList.Parameters[0].Type != null
                    && string.Equals(m.ParameterList.Parameters[0].Type.ToString(), "byte[]", StringComparison.Ordinal));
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
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from: " + AppContext.BaseDirectory);
        }
    }
}
