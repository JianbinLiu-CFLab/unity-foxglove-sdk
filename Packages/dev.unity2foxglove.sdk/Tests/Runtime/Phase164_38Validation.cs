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
                "164-38A-1: cursor endpoint avoids sharing a mutable read body buffer field");
        }

        private static void VerifyCursorEndpointAvoidsCorsTrimAllocationsOnAllowCheck()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var cors = PhaseValidationSourceHelpers.SourceMethod(source, "private static bool IsCorsOriginAllowed(");

            Check(!cors.Contains("origin.Trim().TrimEnd", StringComparison.Ordinal),
                "164-38B-1: CORS allow checks avoid allocating trimmed origin strings");
        }

        private static void VerifyExtensionAvoidsPerSendAndPerFollowAllocations()
        {
            var source = Read("Tools/foxglove-extensions/unity-cursor-bridge/src/index.ts");
            var sendCursor = SourceFunction(source, "async function sendCursor");
            var buildFollowPayload = SourceFunction(source, "function buildFollowPayload");
            var followPayloadObject = ExtractReturnedObjectLiteral(buildFollowPayload);
            var renderTail = Slice(source, "context.onRender = (renderState, done) =>", "return () =>");

            Check(!sendCursor.Contains("const headers: Record<string, string> = { \"Content-Type\": \"application/json\" };", StringComparison.Ordinal),
                "164-38D-1: extension sendCursor avoids allocating default no-token headers");
            Check(!followPayloadObject.Contains("...startTime", StringComparison.Ordinal)
                  && !followPayloadObject.Contains("...endTime", StringComparison.Ordinal),
                "164-38D-2: follow payload avoids timeline bound object spreads");
            Check(!renderTail.Contains("const minIntervalMs = 1000 / state.maxHz", StringComparison.Ordinal),
                "164-38D-3: extension avoids recomputing cursor interval inside render frames");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-38\"", StringComparison.Ordinal), "164-38E-1: validation registry exposes Phase164-38");
        }

        private static string SourceFunction(string source, string signature)
        {
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var startLine = -1;
            for (var i = 0; i < lines.Length; i++)
            {
                if (LineContainsToken(lines[i], signature))
                {
                    startLine = i;
                    break;
                }
            }
            if (startLine < 0)
                throw new Exception("[FAIL] missing function: " + signature);

            var endLine = lines.Length;
            for (var i = startLine + 1; i < lines.Length; i++)
            {
                if (LineHasPrefix(lines[i], "function ") || LineHasPrefix(lines[i], "export function "))
                {
                    endLine = i;
                    break;
                }
            }
            return string.Join("\n", lines, startLine, endLine - startLine);
        }

        private static string Slice(string source, string startToken, string endToken)
        {
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var startLine = -1;
            for (var i = 0; i < lines.Length; i++)
            {
                if (LineContainsToken(lines[i], startToken))
                {
                    startLine = i;
                    break;
                }
            }
            if (startLine < 0)
                throw new Exception("[FAIL] missing start token: " + startToken);

            var endLine = -1;
            for (var i = startLine + 1; i < lines.Length; i++)
            {
                if (LineContainsToken(lines[i], endToken))
                {
                    endLine = i;
                    break;
                }
            }
            if (endLine < 0)
                throw new Exception("[FAIL] missing end token: " + endToken);

            return string.Join("\n", lines, startLine, endLine - startLine);
        }

        private static string ExtractReturnedObjectLiteral(string source)
        {
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var returnLine = -1;
            for (var i = 0; i < lines.Length; i++)
            {
                if (LineContainsToken(lines[i], "return {"))
                {
                    returnLine = i;
                    break;
                }
            }
            if (returnLine < 0)
                throw new Exception("[FAIL] missing returned follow payload object");
            var joined = string.Join("\n", lines, returnLine, lines.Length - returnLine);
            var openBrace = -1;
            for (var i = 0; i < joined.Length; i++)
            {
                if (joined[i] == '{')
                {
                    openBrace = i;
                    break;
                }
            }
            var closeBrace = openBrace >= 0 ? FindMatchingBrace(joined, openBrace) : -1;
            if (closeBrace < 0)
                throw new Exception("[FAIL] unterminated returned follow payload object");
            return joined.Substring(openBrace, closeBrace - openBrace + 1);
        }

        private static bool LineHasPrefix(string line, string prefix)
            => line.Length >= prefix.Length
               && string.Equals(line.Substring(0, prefix.Length), prefix, StringComparison.Ordinal);

        private static bool LineContainsToken(string line, string token)
        {
            if (token.Length == 0 || line.Length < token.Length)
                return false;
            var limit = line.Length - token.Length;
            for (var i = 0; i <= limit; i++)
            {
                if (string.Equals(line.Substring(i, token.Length), token, StringComparison.Ordinal))
                    return true;
            }
            return false;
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
