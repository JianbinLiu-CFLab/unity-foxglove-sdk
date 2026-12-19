using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_38Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-38 Tests ---");
            _passed = 0;

            VerifyCursorEndpointUsesPooledRequestBuffersAndCachedResponses();
            VerifyCursorEndpointAvoidsCorsTrimAllocationsOnAllowCheck();
            VerifyExtensionAvoidsPerSendAndPerFollowAllocations();
            VerifyRegistry();

            Console.WriteLine("Phase 164-38: " + _passed + " checks passed.\n");
        }

        private static void VerifyCursorEndpointUsesPooledRequestBuffersAndCachedResponses()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");

            Check(!source.Contains("private byte[] _readBodyBuffer", StringComparison.Ordinal),
                "164-38A-1: cursor endpoint does not keep a shared mutable read-body buffer field");
        }

        private static void VerifyCursorEndpointAvoidsCorsTrimAllocationsOnAllowCheck()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var cors = PhaseValidationSourceHelpers.SourceMethod(source, "private static bool IsCorsOriginAllowed(");

            Check(!cors.Contains("origin.Trim().TrimEnd", StringComparison.Ordinal),
                "164-38B-1: CORS allow checks compare origin spans without allocating trimmed strings");
        }

        private static void VerifyExtensionAvoidsPerSendAndPerFollowAllocations()
        {
            var source = Read("Tools/foxglove-extensions/unity-cursor-bridge/src/index.ts");
            var sendCursor = SourceFunction(source, "async function sendCursor");
            var buildFollowPayload = SourceFunction(source, "function buildFollowPayload");
            var followPayloadObject = ExtractReturnedObjectLiteral(buildFollowPayload);
            var renderTail = Slice(source, "context.onRender = (renderState, done) =>", "return () =>");

            Check(!sendCursor.Contains("const headers: Record<string, string> = { \"Content-Type\": \"application/json\" };", StringComparison.Ordinal),
                "164-38D-1: extension sendCursor reuses no-token headers");
            Check(!followPayloadObject.Contains("...startTime", StringComparison.Ordinal)
                  && !followPayloadObject.Contains("...endTime", StringComparison.Ordinal),
                "164-38D-2: follow payload returns cached timeline bounds without object spreads");
            Check(!renderTail.Contains("const minIntervalMs = 1000 / state.maxHz", StringComparison.Ordinal),
                "164-38D-3: extension caches cursor interval outside render frames");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-38\"", StringComparison.Ordinal), "164-38E-1: validation registry exposes Phase164-38");
        }

        private static string SourceFunction(string source, string signature)
        {
            var start = source.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0)
                throw new Exception("[FAIL] missing function: " + signature);

            var next = source.IndexOf("\nfunction ", start + signature.Length, StringComparison.Ordinal);
            var nextExport = source.IndexOf("\nexport function ", start + signature.Length, StringComparison.Ordinal);
            if (next < 0 || (nextExport >= 0 && nextExport < next))
                next = nextExport;
            return next < 0 ? source.Substring(start) : source.Substring(start, next - start);
        }

        private static string Slice(string source, string startToken, string endToken)
        {
            var start = source.IndexOf(startToken, StringComparison.Ordinal);
            if (start < 0)
                throw new Exception("[FAIL] missing start token: " + startToken);
            var end = source.IndexOf(endToken, start + startToken.Length, StringComparison.Ordinal);
            if (end < 0)
                throw new Exception("[FAIL] missing end token: " + endToken);
            return source.Substring(start, end - start);
        }

        private static string ExtractReturnedObjectLiteral(string source)
        {
            var returnIndex = source.IndexOf("return {", StringComparison.Ordinal);
            if (returnIndex < 0)
                throw new Exception("[FAIL] missing returned follow payload object");
            var openBrace = source.IndexOf('{', returnIndex);
            var closeBrace = FindMatchingBrace(source, openBrace);
            if (closeBrace < 0)
                throw new Exception("[FAIL] unterminated returned follow payload object");
            return source.Substring(openBrace, closeBrace - openBrace + 1);
        }

        private static int FindMatchingBrace(string source, int openBrace)
        {
            var depth = 0;
            var quote = '\0';
            var lineComment = false;
            var blockComment = false;
            for (var index = openBrace; index < source.Length; index++)
            {
                var current = source[index];
                var next = index + 1 < source.Length ? source[index + 1] : '\0';
                if (lineComment)
                {
                    if (current == '\n')
                        lineComment = false;
                    continue;
                }
                if (blockComment)
                {
                    if (current == '*' && next == '/')
                    {
                        blockComment = false;
                        index++;
                    }
                    continue;
                }
                if (quote != '\0')
                {
                    if (current == '\\')
                    {
                        index++;
                        continue;
                    }
                    if (current == quote)
                        quote = '\0';
                    continue;
                }
                if (current == '/' && next == '/')
                {
                    lineComment = true;
                    index++;
                    continue;
                }
                if (current == '/' && next == '*')
                {
                    blockComment = true;
                    index++;
                    continue;
                }
                if (current == '\'' || current == '"' || current == '`')
                {
                    quote = current;
                    continue;
                }
                if (current == '{')
                    depth++;
                else if (current == '}' && --depth == 0)
                    return index;
            }
            return -1;
        }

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
