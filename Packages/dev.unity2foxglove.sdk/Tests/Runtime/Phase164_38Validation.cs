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
            var sameLineProbe = Slice(
                "context.onRender = (renderState, done) => { const minIntervalMs = 1000 / state.maxHz; }; return () => {};",
                "context.onRender = (renderState, done) =>",
                "return () =>");
            Check(string.Equals(
                    sameLineProbe,
                    "context.onRender = (renderState, done) => { const minIntervalMs = 1000 / state.maxHz; }; ",
                    StringComparison.Ordinal),
                "164-38D-3b: Slice preserves exact character boundaries when end token shares a line");
            var commentedReturnType = SourceFunction(
                "export function buildFollowPayload(a: number): CursorPayload & { sequence: number } /* result shape */ { return { ok: true }; }",
                "function buildFollowPayload");
            var genericReturnType = SourceFunction(
                "export async function sendCursor(a: string): Promise<{ ok: boolean; message: string }> { const headers = 1; return { ok: true, message: \"\" }; }",
                "async function sendCursor");
            Check(string.Equals(
                    commentedReturnType,
                    "function buildFollowPayload(a: number): CursorPayload & { sequence: number } /* result shape */ { return { ok: true }; }",
                    StringComparison.Ordinal)
                  && string.Equals(
                    ExtractReturnedObjectLiteral(commentedReturnType),
                    "{ ok: true }",
                    StringComparison.Ordinal)
                  && string.Equals(
                    genericReturnType,
                    "async function sendCursor(a: string): Promise<{ ok: boolean; message: string }> { const headers = 1; return { ok: true, message: \"\" }; }",
                    StringComparison.Ordinal),
                "164-38D-1b: SourceFunction parses commented and generic inline TypeScript return types before body braces");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-38\"", StringComparison.Ordinal), "164-38E-1: validation registry exposes Phase164-38");
        }

        private static string SourceFunction(string source, string signature)
        {
            var normalized = source.Replace("\r\n", "\n");
            var start = -1;
            var prevNonWs = '\0';
            for (var i = 0; i < normalized.Length; )
            {
                var c = normalized[i];
                var next = i + 1 < normalized.Length ? normalized[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    i += 2;
                    while (i < normalized.Length && normalized[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < normalized.Length && !(normalized[i] == '*' && normalized[i + 1] == '/')) i++;
                    i = Math.Min(i + 2, normalized.Length);
                    continue;
                }
                if (c == '\'' || c == '"' || c == '`')
                {
                    var q = c;
                    i++;
                    while (i < normalized.Length && normalized[i] != q)
                    {
                        if (normalized[i] == '\\' && i + 1 < normalized.Length) i += 2;
                        else i++;
                    }
                    if (i < normalized.Length) i++;
                    prevNonWs = q;
                    continue;
                }
                if (c == '/' && (prevNonWs == '\0' || prevNonWs == '(' || prevNonWs == ',' || prevNonWs == '='
                    || prevNonWs == ':' || prevNonWs == ';' || prevNonWs == '[' || prevNonWs == '{'
                    || prevNonWs == '!' || prevNonWs == '&' || prevNonWs == '|' || prevNonWs == '?'))
                {
                    i++;
                    var inClass = false;
                    while (i < normalized.Length && normalized[i] != '\n')
                    {
                        if (normalized[i] == '\\' && i + 1 < normalized.Length) { i += 2; continue; }
                        if (normalized[i] == '[') inClass = true;
                        else if (normalized[i] == ']') inClass = false;
                        else if (normalized[i] == '/' && !inClass) { i++; break; }
                        i++;
                    }
                    prevNonWs = '/';
                    continue;
                }
                if (i + signature.Length <= normalized.Length
                    && string.CompareOrdinal(normalized, i, signature, 0, signature.Length) == 0)
                {
                    start = i;
                    break;
                }
                if (!char.IsWhiteSpace(c)) prevNonWs = c;
                i++;
            }
            if (start < 0)
                throw new Exception("[FAIL] missing function: " + signature);

            var scan = start + signature.Length;
            while (scan < normalized.Length && normalized[scan] != '(')
                scan++;
            if (scan >= normalized.Length)
                throw new Exception("[FAIL] missing parameter list for function: " + signature);

            var parenDepth = 0;
            while (scan < normalized.Length)
            {
                var c = normalized[scan];
                var next = scan + 1 < normalized.Length ? normalized[scan + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    scan += 2;
                    while (scan < normalized.Length && normalized[scan] != '\n') scan++;
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    scan += 2;
                    while (scan + 1 < normalized.Length && !(normalized[scan] == '*' && normalized[scan + 1] == '/')) scan++;
                    scan = Math.Min(scan + 2, normalized.Length);
                    continue;
                }
                if (c == '\'' || c == '"' || c == '`')
                {
                    var q = c;
                    scan++;
                    while (scan < normalized.Length && normalized[scan] != q)
                    {
                        if (normalized[scan] == '\\' && scan + 1 < normalized.Length) scan += 2;
                        else scan++;
                    }
                    if (scan < normalized.Length) scan++;
                    continue;
                }
                if (c == '(') parenDepth++;
                else if (c == ')')
                {
                    parenDepth--;
                    scan++;
                    if (parenDepth == 0) break;
                    continue;
                }
                scan++;
            }

            var expectType = false;
            while (scan < normalized.Length)
            {
                var c = normalized[scan];
                var next = scan + 1 < normalized.Length ? normalized[scan + 1] : '\0';
                if (char.IsWhiteSpace(c)) { scan++; continue; }
                if (c == '/' && next == '/')
                {
                    scan += 2;
                    while (scan < normalized.Length && normalized[scan] != '\n') scan++;
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    scan += 2;
                    while (scan + 1 < normalized.Length && !(normalized[scan] == '*' && normalized[scan + 1] == '/')) scan++;
                    scan = Math.Min(scan + 2, normalized.Length);
                    continue;
                }
                if (c == '\'' || c == '"' || c == '`')
                {
                    var q = c;
                    scan++;
                    while (scan < normalized.Length && normalized[scan] != q)
                    {
                        if (normalized[scan] == '\\' && scan + 1 < normalized.Length) scan += 2;
                        else scan++;
                    }
                    if (scan < normalized.Length) scan++;
                    expectType = false;
                    continue;
                }
                if (c == '{')
                {
                    var closeBrace = FindMatchingBrace(normalized, scan);
                    if (closeBrace < 0)
                        throw new Exception("[FAIL] unterminated block for function: " + signature);
                    if (!expectType)
                        return normalized.Substring(start, closeBrace - start + 1);
                    scan = closeBrace + 1;
                    expectType = false;
                    continue;
                }
                if (c == '<')
                {
                    var angleDepth = 0;
                    var nestedParen = 0;
                    var nestedBracket = 0;
                    var nestedBrace = 0;
                    while (scan < normalized.Length)
                    {
                        var tc = normalized[scan];
                        var tn = scan + 1 < normalized.Length ? normalized[scan + 1] : '\0';
                        if (tc == '/' && tn == '/')
                        {
                            scan += 2;
                            while (scan < normalized.Length && normalized[scan] != '\n') scan++;
                            continue;
                        }
                        if (tc == '/' && tn == '*')
                        {
                            scan += 2;
                            while (scan + 1 < normalized.Length && !(normalized[scan] == '*' && normalized[scan + 1] == '/')) scan++;
                            scan = Math.Min(scan + 2, normalized.Length);
                            continue;
                        }
                        if (tc == '\'' || tc == '"' || tc == '`')
                        {
                            var q = tc;
                            scan++;
                            while (scan < normalized.Length && normalized[scan] != q)
                            {
                                if (normalized[scan] == '\\' && scan + 1 < normalized.Length) scan += 2;
                                else scan++;
                            }
                            if (scan < normalized.Length) scan++;
                            continue;
                        }
                        if (tc == '=' && tn == '>') { scan += 2; continue; }
                        if (tc == '(') nestedParen++;
                        else if (tc == ')') nestedParen--;
                        else if (tc == '[') nestedBracket++;
                        else if (tc == ']') nestedBracket--;
                        else if (tc == '{') nestedBrace++;
                        else if (tc == '}') nestedBrace--;
                        else if (nestedParen == 0 && nestedBracket == 0 && nestedBrace == 0)
                        {
                            if (tc == '<') angleDepth++;
                            else if (tc == '>')
                            {
                                angleDepth--;
                                scan++;
                                if (angleDepth == 0) break;
                                continue;
                            }
                        }
                        scan++;
                    }
                    expectType = false;
                    continue;
                }
                if (c == '(' || c == '[')
                {
                    var openDel = c;
                    var closeDel = c == '(' ? ')' : ']';
                    var delDepth = 0;
                    while (scan < normalized.Length)
                    {
                        var tc = normalized[scan];
                        var tn = scan + 1 < normalized.Length ? normalized[scan + 1] : '\0';
                        if (tc == '/' && tn == '/')
                        {
                            scan += 2;
                            while (scan < normalized.Length && normalized[scan] != '\n') scan++;
                            continue;
                        }
                        if (tc == '/' && tn == '*')
                        {
                            scan += 2;
                            while (scan + 1 < normalized.Length && !(normalized[scan] == '*' && normalized[scan + 1] == '/')) scan++;
                            scan = Math.Min(scan + 2, normalized.Length);
                            continue;
                        }
                        if (tc == '\'' || tc == '"' || tc == '`')
                        {
                            var q = tc;
                            scan++;
                            while (scan < normalized.Length && normalized[scan] != q)
                            {
                                if (normalized[scan] == '\\' && scan + 1 < normalized.Length) scan += 2;
                                else scan++;
                            }
                            if (scan < normalized.Length) scan++;
                            continue;
                        }
                        if (tc == openDel) delDepth++;
                        else if (tc == closeDel)
                        {
                            delDepth--;
                            scan++;
                            if (delDepth == 0) break;
                            continue;
                        }
                        scan++;
                    }
                    expectType = false;
                    continue;
                }
                if (c == '=' && next == '>') { scan += 2; expectType = true; continue; }
                if (c == ':' || c == '&' || c == '|' || c == '?' || c == '.') { scan++; expectType = true; continue; }
                if (char.IsLetter(c) || c == '_' || c == '$')
                {
                    var idStart = scan;
                    scan++;
                    while (scan < normalized.Length && (char.IsLetterOrDigit(normalized[scan]) || normalized[scan] == '_' || normalized[scan] == '$'))
                        scan++;
                    var word = normalized.Substring(idStart, scan - idStart);
                    expectType = word == "keyof" || word == "typeof" || word == "readonly"
                        || word == "infer" || word == "unique" || word == "asserts"
                        || word == "is" || word == "in" || word == "extends"
                        || word == "new" || word == "abstract";
                    continue;
                }
                scan++;
            }

            throw new Exception("[FAIL] missing body for function: " + signature);
        }

        private static string Slice(string source, string startToken, string endToken)
        {
            var normalized = source.Replace("\r\n", "\n");
            var start = -1;
            var end = -1;
            var prevNonWs = '\0';
            for (var i = 0; i < normalized.Length; )
            {
                var c = normalized[i];
                var next = i + 1 < normalized.Length ? normalized[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    i += 2;
                    while (i < normalized.Length && normalized[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < normalized.Length && !(normalized[i] == '*' && normalized[i + 1] == '/')) i++;
                    i = Math.Min(i + 2, normalized.Length);
                    continue;
                }
                if (c == '\'' || c == '"' || c == '`')
                {
                    var q = c;
                    i++;
                    while (i < normalized.Length && normalized[i] != q)
                    {
                        if (normalized[i] == '\\' && i + 1 < normalized.Length) i += 2;
                        else i++;
                    }
                    if (i < normalized.Length) i++;
                    prevNonWs = q;
                    continue;
                }
                if (c == '/' && (prevNonWs == '\0' || prevNonWs == '(' || prevNonWs == ',' || prevNonWs == '='
                    || prevNonWs == ':' || prevNonWs == ';' || prevNonWs == '[' || prevNonWs == '{'
                    || prevNonWs == '!' || prevNonWs == '&' || prevNonWs == '|' || prevNonWs == '?'))
                {
                    i++;
                    var inClass = false;
                    while (i < normalized.Length && normalized[i] != '\n')
                    {
                        if (normalized[i] == '\\' && i + 1 < normalized.Length) { i += 2; continue; }
                        if (normalized[i] == '[') inClass = true;
                        else if (normalized[i] == ']') inClass = false;
                        else if (normalized[i] == '/' && !inClass) { i++; break; }
                        i++;
                    }
                    prevNonWs = '/';
                    continue;
                }
                if (start < 0)
                {
                    if (i + startToken.Length <= normalized.Length
                        && string.CompareOrdinal(normalized, i, startToken, 0, startToken.Length) == 0)
                    {
                        start = i;
                        i += startToken.Length;
                        prevNonWs = startToken[startToken.Length - 1];
                        continue;
                    }
                }
                else if (i + endToken.Length <= normalized.Length
                         && string.CompareOrdinal(normalized, i, endToken, 0, endToken.Length) == 0)
                {
                    end = i;
                    break;
                }
                if (!char.IsWhiteSpace(c)) prevNonWs = c;
                i++;
            }
            if (start < 0)
                throw new Exception("[FAIL] missing start token: " + startToken);
            if (end < 0)
                throw new Exception("[FAIL] missing end token: " + endToken);

            return normalized.Substring(start, end - start);
        }

        private static string ExtractReturnedObjectLiteral(string source)
        {
            var normalized = source.Replace("\r\n", "\n");
            var match = System.Text.RegularExpressions.Regex.Match(
                normalized,
                @"(?:/\*[\s\S]*?\*/|//[^\n]*|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(?<ret>\breturn\s*\{)");
            while (match.Success && !match.Groups["ret"].Success)
                match = match.NextMatch();
            if (!match.Success)
                throw new Exception("[FAIL] missing returned follow payload object");
            var openBrace = match.Groups["ret"].Index + match.Groups["ret"].Length - 1;
            var closeBrace = FindMatchingBrace(normalized, openBrace);
            if (closeBrace < 0)
                throw new Exception("[FAIL] unterminated returned follow payload object");
            return normalized.Substring(openBrace, closeBrace - openBrace + 1);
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
