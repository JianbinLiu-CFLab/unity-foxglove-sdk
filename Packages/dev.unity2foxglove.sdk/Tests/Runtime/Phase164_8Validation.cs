using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_8Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-8 Tests ---");
            _passed = 0;

            VerifyReplayEngineSnapshotAndHistoryReuse();
            VerifyCursorEndpointHotPostPathAvoidsTransientBuffers();
            VerifyUnsafeTimeFrameBufferReuseIsNotIntroduced();
            VerifyRegistry();

            Console.WriteLine("Phase 164-8: " + _passed + " checks passed.\n");
        }

        private static void VerifyReplayEngineSnapshotAndHistoryReuse()
        {
            // 164-8A-1..2 migrated to DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests and RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyCursorEndpointHotPostPathAvoidsTransientBuffers()
        {
            // 164-8B-1..3 migrated to DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests and RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyUnsafeTimeFrameBufferReuseIsNotIntroduced()
        {
            var replay = PhaseValidationSourceHelpers.ReadReplayControllerSources();

            var hasTimeFrameBuffer = CSharpSyntaxTree.ParseText(replay).GetRoot()
                .DescendantTokens()
                .Any(token => token.IsKind(SyntaxKind.IdentifierToken)
                    && string.Equals(token.ValueText, "_timeFrameBuffer", StringComparison.Ordinal));
            // Positive queue/session checks migrated to DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests.ReplayReuseAndCursorEndpointAllocationContractsHold.
            Check(!hasTimeFrameBuffer,
                "164-8C: replay time frames do not reuse a mutable buffer while transport queues retain payload references");
        }

        private static void VerifyRegistry()
        {
            // 164-8D-1..2 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests and DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests.
        }

        private static string ReadRepoText(string relativePath)
        {
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName,
                        "Packages",
                        "dev.unity2foxglove.sdk",
                        "Tests",
                        "Runtime",
                        "FoxgloveSdk.Tests.csproj")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new InvalidOperationException("Could not locate repository root.");
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
