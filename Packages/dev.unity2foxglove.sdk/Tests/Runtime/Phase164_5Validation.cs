using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_5Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-5 Tests ---");
            _passed = 0;

            VerifyBroadcastPathsAvoidPerClientEncodingAndSnapshots();
            // 164-5B, positive 164-5C/5D-2, and 164-5E-2 migrated to FoxRunProviderDescriptorQosAndWebSocketStructuralContractTests.WebSocketBatchSendQueueClearAndMonotonicClockContractsHold.
            VerifyDataQueueClearUsesDataByteCounter();
            VerifyStatsAndMonotonicHotPaths();
            VerifyRegistry();

            Console.WriteLine("Phase 164-5: " + _passed + " checks passed.\n");
        }

        private static void VerifyBroadcastPathsAvoidPerClientEncodingAndSnapshots()
        {
            var backend = PhaseValidationSourceHelpers.ReadManagedWsBackendSources();
            var broadcastText = PhaseValidationSourceHelpers.SourceMethod(backend, "public void BroadcastText(string json)");
            var broadcastBinary = PhaseValidationSourceHelpers.SourceMethod(backend, "public void BroadcastBinary(byte[] data)");

            var broadcastTextNode = SyntaxFactory.ParseMemberDeclaration(broadcastText) as MethodDeclarationSyntax;
            var broadcastBinaryNode = SyntaxFactory.ParseMemberDeclaration(broadcastBinary) as MethodDeclarationSyntax;

            Check(broadcastTextNode != null
                  && broadcastTextNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("Encoding.UTF8.GetBytes(json ?? string.Empty)")))
                  && broadcastTextNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(call => SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("conn.SendTextEncoded"))),
                "164-5A-1: text broadcasts encode once and enqueue pre-encoded frames");
            Check(broadcastTextNode != null && broadcastBinaryNode != null
                  && !broadcastTextNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_clients.ToArray()")))
                  && !broadcastBinaryNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_clients.ToArray()"))),
                "164-5A-2: broadcast text/binary paths avoid client snapshot arrays");
        }

        private static void VerifyDataQueueClearUsesDataByteCounter()
        {
            var queue = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsSendQueue.cs");
            var clear = PhaseValidationSourceHelpers.SourceMethod(queue, "public int ClearDataFrames()");

            Check(!clear.Contains("_dataFrames.Dequeue()", StringComparison.Ordinal),
                "164-5C: clearing data frames subtracts a maintained byte total and clears the queue directly");
        }

        private static void VerifyStatsAndMonotonicHotPaths()
        {
            var backend = PhaseValidationSourceHelpers.ReadManagedWsBackendSources();
            var connection = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsConnection.cs");
            var stats = PhaseValidationSourceHelpers.SourceMethod(backend, "public TransportStatsSnapshot GetStatsSnapshot()");
            var monotonic = PhaseValidationSourceHelpers.SourceMethod(connection, "private static long MonotonicMilliseconds()");

            var statsNode = SyntaxFactory.ParseMemberDeclaration(stats) as MethodDeclarationSyntax;
            Check(statsNode != null
                  && !statsNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_clients.ToArray()")))
                  && statsNode.DescendantNodes().OfType<ForEachStatementSyntax>()
                      .Any(loop => loop.Identifier.ValueText == "kv"
                          && SyntaxFactory.AreEquivalent(loop.Expression, SyntaxFactory.ParseExpression("_clients"))),
                "164-5D-1: stats snapshot iterates connected clients without array snapshots");
            Check(!monotonic.Contains("Stopwatch.Frequency", StringComparison.Ordinal)
                  && !monotonic.Contains("%", StringComparison.Ordinal),
                "164-5D-2: monotonic millisecond conversion uses cached frequency scaling");
        }

        private static void VerifyRegistry()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-5\"", StringComparison.Ordinal), "164-5E-1: validation registry exposes Phase164-5");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = FindRepoRoot();
            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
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
