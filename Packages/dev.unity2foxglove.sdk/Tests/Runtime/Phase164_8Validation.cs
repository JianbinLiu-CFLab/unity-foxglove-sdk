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
            var entry = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                PhaseValidationSourceHelpers.SourceMethod(engine, "public List<McapMessage> History(ulong fromTimeNs, ulong toTimeNs, List<McapMessage> result, int maxMessages)"));
            var history = PhaseValidationSourceHelpers.SourceMethod(engine, "public List<McapMessage> History( ulong fromTimeNs, ulong toTimeNs, List<McapMessage> result, int maxMessages, ISet<ushort> channelFilter)");

            Check(engine.Contains("_snapshotLatestByChannel", StringComparison.Ordinal)
                  && snapshot.Contains("var latestByChannel = _snapshotLatestByChannel", StringComparison.Ordinal)
                  && snapshot.Contains("latestByChannel.Clear()", StringComparison.Ordinal)
                  && !snapshot.Contains("new Dictionary<ushort, McapMessage>", StringComparison.Ordinal),
                "164-8A-1: replay snapshots reuse the latest-by-channel dictionary");
            Check(SyntaxFactory.AreEquivalent(entry.ExpressionBody?.Expression,
                      SyntaxFactory.ParseExpression("History(fromTimeNs, toTimeNs, result, maxMessages, null)"))
                  && history.Contains("result.Add(new McapMessage", StringComparison.Ordinal)
                  && history.Contains("result.Sort(CompareMessages)", StringComparison.Ordinal)
                  && history.Contains("TrimHistoryToLatestMessages(result, maxMessages)", StringComparison.Ordinal)
                  && !history.Contains("result.Insert(", StringComparison.Ordinal)
                  && engine.Contains("private static void TrimHistoryToLatestMessages", StringComparison.Ordinal),
                "164-8A-2: capped replay history sorts once and trims without per-message Insert");
        }

        private static void VerifyCursorEndpointHotPostPathAvoidsTransientBuffers()
        {
            var endpoint = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var readBody = PhaseValidationSourceHelpers.SourceMethod(endpoint, "private string ReadBody");
            var handle = PhaseValidationSourceHelpers.SourceMethod(endpoint, "private void Handle");
            var tryWriteBytes = PhaseValidationSourceHelpers.SourceMethod(endpoint, "private void TryWrite(HttpListenerContext context, int statusCode, byte[] bytes, CorsDecision cors)");

            Check(endpoint.Contains("AcceptedCursorResponseBytes", StringComparison.Ordinal)
                  && handle.Contains("result.Success && string.Equals(result.Message, \"Cursor accepted.\"", StringComparison.Ordinal)
                  && handle.Contains("TryWrite(context, 202, AcceptedCursorResponseBytes, cors)", StringComparison.Ordinal),
                "164-8B-1: common accepted cursor responses use pre-encoded bytes");
            Check(readBody.Contains("var maxBodyBytes = generation.Options.MaxBodyBytes", StringComparison.Ordinal)
                  && readBody.Contains("ArrayPool<byte>.Shared.Rent(maxBodyBytes + 1)", StringComparison.Ordinal)
                  && readBody.Contains("ArrayPool<byte>.Shared.Return(buffer)", StringComparison.Ordinal)
                  && readBody.Contains("encoding.GetString(buffer, 0, total)", StringComparison.Ordinal)
                  && !endpoint.Contains("private byte[] _readBodyBuffer", StringComparison.Ordinal)
                  && !readBody.Contains("new MemoryStream()", StringComparison.Ordinal)
                  && !readBody.Contains("memory.ToArray()", StringComparison.Ordinal),
                "164-8B-2: cursor request bodies rent a per-request buffer without MemoryStream.ToArray");
            Check(tryWriteBytes.Contains("bytes ??= Array.Empty<byte>()", StringComparison.Ordinal)
                  && tryWriteBytes.Contains("context.Response.OutputStream.Write(bytes, 0, bytes.Length)", StringComparison.Ordinal)
                  && !endpoint.Contains("private void TryWrite(HttpListenerContext context, int statusCode, byte[] bytes)\r\n", StringComparison.Ordinal),
                "164-8B-3: cursor response writer sends pre-encoded bytes through the explicit CORS path");
        }

        private static void VerifyUnsafeTimeFrameBufferReuseIsNotIntroduced()
        {
            var session = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.cs");
            var queue = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsSendQueue.cs");
            var replay = PhaseValidationSourceHelpers.ReadReplayControllerSources();

            var hasTimeFrameBuffer = CSharpSyntaxTree.ParseText(replay).GetRoot()
                .DescendantTokens()
                .Any(token => token.IsKind(SyntaxKind.IdentifierToken)
                    && string.Equals(token.ValueText, "_timeFrameBuffer", StringComparison.Ordinal));
            Check(queue.Contains("Payload = payload ?? Array.Empty<byte>()", StringComparison.Ordinal)
                  && session.Contains("BroadcastReplayBinary(byte[] data)", StringComparison.Ordinal)
                  && !hasTimeFrameBuffer,
                "164-8C: replay time frames do not reuse a mutable buffer while transport queues retain payload references");
        }

        private static void VerifyRegistry()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            Check(registry.Contains("\"--phase164-8\"", StringComparison.Ordinal), "164-8D-1: validation registry exposes Phase164-8");
            Check(project.Contains("Phase164_8Validation.cs", StringComparison.Ordinal), "164-8D-2: runtime validation project compiles Phase164-8");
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
