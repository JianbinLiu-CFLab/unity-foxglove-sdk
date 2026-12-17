// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 164-55 optimization guards for Phase 139 remote timeline paths.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>Source-shape validation for Phase 164-55 optimization fixes.</summary>
    public static class Phase164_55Validation
    {
        private static int _passed;

        /// <summary>Runs Phase 164-55 validation checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("--- Phase 164-55 Tests ---");
            _passed = 0;

            VerifyCursorEndpointUsesPooledBodyAndPreencodedResponses();
            VerifyCursorEndpointResolvesCorsOncePerHandledRequest();
            VerifyRemoteRouterParsesIsoTimesWithoutIntermediateStrings();
            VerifyRegistryAndProjectWiring();

            Console.WriteLine($"Phase 164-55: {_passed} checks passed.");
        }

        private static void VerifyCursorEndpointUsesPooledBodyAndPreencodedResponses()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var readBody = ExtractMethodBody(source, "private string ReadBody(");

            Check(source.Contains("private static readonly byte[] AcceptedCursorResponseBytes", StringComparison.Ordinal)
                  && source.Contains("private static readonly byte[] DuplicateCursorResponseBytes", StringComparison.Ordinal),
                "164-55B-1: cursor endpoint pre-encodes common fixed responses");
            Check(readBody.Contains("var maxBodyBytes = generation.Options.MaxBodyBytes", StringComparison.Ordinal)
                  && readBody.Contains("ArrayPool<byte>.Shared.Rent(maxBodyBytes + 1)", StringComparison.Ordinal)
                  && readBody.Contains("ArrayPool<byte>.Shared.Return(buffer)", StringComparison.Ordinal)
                  && !readBody.Contains("new char[maxBodyBytes + 1]", StringComparison.Ordinal),
                "164-55B-2: cursor endpoint rents request body buffers");
        }

        private static void VerifyCursorEndpointResolvesCorsOncePerHandledRequest()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var handle = ExtractMethodBody(
                source,
                "private void Handle(WorkerGeneration generation, HttpListenerContext context)");
            var tryWriteBytes = ExtractMethodBody(source, "private void TryWrite(HttpListenerContext context, int statusCode, byte[] bytes, CorsDecision cors)");

            Check(source.Contains("private readonly struct CorsDecision", StringComparison.Ordinal)
                  && source.Contains("private CorsDecision ResolveCors(", StringComparison.Ordinal)
                  && source.Contains("WorkerGeneration generation", StringComparison.Ordinal),
                "164-55C-1: cursor endpoint caches CORS decision in a small value type");
            Check(Count(handle, "ResolveCors(generation, context.Request)") == 1
                  && handle.Contains("TryWrite(context, 202, AcceptedCursorResponseBytes, cors)", StringComparison.Ordinal)
                  && handle.Contains("TryWrite(context, 204, string.Empty, cors)", StringComparison.Ordinal),
                "164-55C-2: cursor endpoint resolves CORS once and passes it through hot responses");
            Check(tryWriteBytes.Contains("cors.ResponseOrigin", StringComparison.Ordinal)
                  && !tryWriteBytes.Contains("IsCorsOriginAllowed", StringComparison.Ordinal),
                "164-55C-3: cursor response writer does not rescan allowed origins");
        }

        private static void VerifyRemoteRouterParsesIsoTimesWithoutIntermediateStrings()
        {
            var source = PhaseValidationSourceHelpers.ReadRemoteMcapHttpRouterSources();
            var parse = ExtractMethodBody(source, "private static bool TryParseIsoUtcNs(string value, out ulong nanoseconds)");

            var parseNode = CSharpSyntaxTree.ParseText(source).GetRoot()
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "TryParseIsoUtcNs");
            var parseCalls = parseNode.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var parseMemberNames = parseNode.DescendantNodes().OfType<SimpleNameSyntax>().Select(n => n.Identifier.ValueText).ToArray();

            Check(parseCalls.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("value.AsSpan(0, value.Length - 1)")))
                  && parseCalls.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("withoutZone.Slice(0, dot)")))
                  && parseNode.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                      .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("ReadOnlySpan<char>.Empty"))),
                "164-55D-1: ISO timestamp parser uses span slices instead of Substring");
            Check(!parseMemberNames.Any(s => string.Equals(s, "Substring", StringComparison.Ordinal))
                  && !parseMemberNames.Any(s => string.Equals(s, "PadRight", StringComparison.Ordinal))
                  && !parseCalls.Any(c => SyntaxFactory.AreEquivalent(c.Expression, SyntaxFactory.ParseExpression("ulong.Parse"))),
                "164-55D-2: ISO timestamp parser avoids intermediate fraction strings");
        }

        private static void VerifyRegistryAndProjectWiring()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");

            Check(registry.Contains("Ci(\"--phase164-55\", \"Phase 164-55: optimization guards for Phase 139 remote timeline paths\", Phase164_55Validation.Validate, includeInDefault: false", StringComparison.Ordinal)
                  && project.Contains("Phase164_55Validation.cs", StringComparison.Ordinal),
                "164-55E-1: validation registry and project compile Phase164-55");
        }

        private static string ExtractMethodBody(string source, string signature)
        {
            var start = source.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0)
                return string.Empty;
            var brace = source.IndexOf('{', start);
            if (brace < 0)
                return string.Empty;

            var depth = 0;
            for (var i = brace; i < source.Length; i++)
            {
                if (source[i] == '{')
                    depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(brace, i - brace + 1);
                }
            }

            return string.Empty;
        }

        private static int Count(string source, string value)
        {
            var count = 0;
            var index = 0;
            while ((index = source.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }

            return count;
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot()
                ?? throw new InvalidOperationException("Could not find repository root.");
            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
