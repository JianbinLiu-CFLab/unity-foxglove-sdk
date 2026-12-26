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
            var readBody = PhaseValidationSourceHelpers.SourceMethod(source, "private string ReadBody(");

            // 164-55B-1 and positive 164-55B-2 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests.CursorEndpointPreencodedResponseAndCorsCacheContractsHold.
            Check(!readBody.Contains("new char[maxBodyBytes + 1]", StringComparison.Ordinal),
                "164-55B-2: cursor endpoint rents request body buffers");
        }

        private static void VerifyCursorEndpointResolvesCorsOncePerHandledRequest()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var tryWriteBytes = PhaseValidationSourceHelpers.SourceMethod(source, "private void TryWrite(HttpListenerContext context, int statusCode, byte[] bytes, CorsDecision cors)");

            // 164-55C-1, 164-55C-2 and positive 164-55C-3 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests.CursorEndpointPreencodedResponseAndCorsCacheContractsHold.
            Check(!tryWriteBytes.Contains("IsCorsOriginAllowed", StringComparison.Ordinal),
                "164-55C-3: cursor response writer does not rescan allowed origins");
        }

        private static void VerifyRemoteRouterParsesIsoTimesWithoutIntermediateStrings()
        {
            var source = PhaseValidationSourceHelpers.ReadRemoteMcapHttpRouterSources();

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
            // 164-55E-1 migrated to RuntimeValidationSurfaceAndRegistryWiringContractsTests.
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
