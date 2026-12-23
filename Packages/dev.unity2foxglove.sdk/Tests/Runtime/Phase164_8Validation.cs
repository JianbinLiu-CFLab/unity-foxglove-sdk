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
            var engine = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            var snapshot = PhaseValidationSourceHelpers.SourceMethod(engine, "public List<McapMessage> Snapshot");
            var history = PhaseValidationSourceHelpers.SourceMethod(engine, "public List<McapMessage> History( ulong fromTimeNs, ulong toTimeNs, List<McapMessage> result, int maxMessages, ISet<ushort> channelFilter)");

            // Positive 164-8A-1 and 164-8A-2 checks migrated to DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests.ReplayReuseAndCursorEndpointAllocationContractsHold.
            Check(!snapshot.Contains("new Dictionary<ushort, McapMessage>", StringComparison.Ordinal),
                "164-8A-1: replay snapshots reuse the latest-by-channel dictionary");
            Check(!history.Contains("result.Insert(", StringComparison.Ordinal),
                "164-8A-2: capped replay history sorts once and trims without per-message Insert");
        }

        private static void VerifyCursorEndpointHotPostPathAvoidsTransientBuffers()
        {
            var endpoint = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var readBody = PhaseValidationSourceHelpers.SourceMethod(endpoint, "private string ReadBody");

            // 164-8B-1 and positive 164-8B-2/164-8B-3 checks migrated to DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests.ReplayReuseAndCursorEndpointAllocationContractsHold.
            Check(!endpoint.Contains("private byte[] _readBodyBuffer", StringComparison.Ordinal)
                  && !readBody.Contains("new MemoryStream()", StringComparison.Ordinal)
                  && !readBody.Contains("memory.ToArray()", StringComparison.Ordinal),
                "164-8B-2: cursor request bodies rent a per-request buffer without MemoryStream.ToArray");
            Check(!endpoint.Contains("private void TryWrite(HttpListenerContext context, int statusCode, byte[] bytes)\r\n", StringComparison.Ordinal),
                "164-8B-3: cursor response writer sends pre-encoded bytes through the explicit CORS path");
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
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-8\"", StringComparison.Ordinal), "164-8D-1: validation registry exposes Phase164-8");
            // 164-8D-2 migrated to DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests.ReplayReuseAndCursorEndpointAllocationContractsHold.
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
