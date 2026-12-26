using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_48Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-48 Tests ---");
            _passed = 0;

            VerifyManagedWsBackendUsesAdmissionSnapshots();
            VerifyHandshakeAllocationOptimizations();
            VerifyTokenAndValidationWaitOptimizations();
            VerifyRegistry();

            Console.WriteLine("Phase 164-48: " + _passed + " checks passed.\n");
        }

        private static void VerifyManagedWsBackendUsesAdmissionSnapshots()
        {
            var backend = PhaseValidationSourceHelpers.ReadManagedWsBackendSources();
            var broadcastText = SourceMethod(backend, "public void BroadcastText(string json)");
            var broadcastBinary = SourceMethod(backend, "public void BroadcastBinary(byte[] data)");
            var stats = SourceMethod(backend, "public TransportStatsSnapshot GetStatsSnapshot()");

            var backendRoot = CSharpSyntaxTree.ParseText(backend).GetRoot();
            var broadcastTextNode = SyntaxFactory.ParseMemberDeclaration(broadcastText) as MethodDeclarationSyntax;
            var broadcastBinaryNode = SyntaxFactory.ParseMemberDeclaration(broadcastBinary) as MethodDeclarationSyntax;
            var statsNode = SyntaxFactory.ParseMemberDeclaration(stats) as MethodDeclarationSyntax;

            Check(broadcastTextNode != null
                  && broadcastTextNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(call => call.Expression is SimpleNameSyntax name && name.Identifier.ValueText == "SnapshotAnnouncedClients")
                  && broadcastBinaryNode != null
                  && broadcastBinaryNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(call => call.Expression is SimpleNameSyntax name && name.Identifier.ValueText == "SnapshotAnnouncedClients")
                  && backendRoot.DescendantNodes().OfType<ReturnStatementSyntax>()
                      .Any(ret => SyntaxFactory.AreEquivalent(ret.Expression, SyntaxFactory.ParseExpression("clients.ToArray()"))),
                "164-48A-1: control broadcast paths snapshot admitted clients under the admission gate");
            Check(statsNode != null
                  && !statsNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_clients.ToArray()")))
                  && statsNode.DescendantNodes().OfType<ForEachStatementSyntax>()
                      .Any(loop => loop.Identifier.ValueText == "kv"
                          && SyntaxFactory.AreEquivalent(loop.Expression, SyntaxFactory.ParseExpression("_clients"))),
                "164-48A-2: transport stats iterate clients without array snapshots");
        }

        private static void VerifyHandshakeAllocationOptimizations()
        {
            // 164-48B..D migrated to HandshakeFfmpegDocsAcceptanceConformanceAndBaselineStructuralContractTests and RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyTokenAndValidationWaitOptimizations()
        {
            // 164-48C-2 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-48D-1 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static string SourceMethod(string source, string signature)
            => PhaseValidationSourceHelpers.SourceMethod(source, signature);

        private static string Read(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
