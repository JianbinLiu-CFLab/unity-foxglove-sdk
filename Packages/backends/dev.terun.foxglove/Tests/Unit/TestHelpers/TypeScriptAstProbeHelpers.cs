// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/TestHelpers
// Purpose: Shared TypeScript AST subprocess probe and lexical tokenizer helpers.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;

namespace Unity.FoxgloveSDK.UnitTests.TestHelpers
{
    /// <summary>
    /// Shared Node.js TypeScript compiler API probes and lexical token helpers for extension contract tests.
    /// </summary>
    internal static class TypeScriptAstProbeHelpers
    {
        internal static bool B1dTcTryLocateTypeScriptRuntime(out string nodeExe, out string tsModulePath)
        {
            nodeExe = null;
            tsModulePath = null;
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var tsCandidates = new[]
            {
                Path.Combine(repoRoot, "Tools", "foxglove-extensions", "unity-cursor-bridge", "node_modules", "typescript", "lib", "typescript.js"),
                Path.Combine(repoRoot, "Tools", "foxglove-extensions", "terun-publish-panel", "node_modules", "typescript", "lib", "typescript.js"),
            };
            tsModulePath = tsCandidates.FirstOrDefault(p => File.Exists(p));
            if (tsModulePath == null)
                return false;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "node",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("--version");
                using (var proc = Process.Start(psi))
                {
                    if (proc == null)
                        return false;
                    var o = proc.StandardOutput.ReadToEndAsync();
                    var e = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(5000))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        return false;
                    }
                    _ = o.GetAwaiter().GetResult();
                    _ = e.GetAwaiter().GetResult();
                    if (proc.ExitCode == 0)
                    {
                        nodeExe = "node";
                        return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        internal static string B1dTcRunNodeTypeScriptAstProbe(string nodeExe, string tsModulePath, bool useStdin, string stdinText)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            const string jsScript =
                "const fs = require('fs');\n"
                + "const path = require('path');\n"
                + "const ts = require(process.argv[1]);\n"
                + "const useStdin = process.argv[2] === '1';\n"
                + "const rootDir = process.argv[3];\n"
                + "function collectTsFiles(dir) {\n"
                + "  const out = [];\n"
                + "  for (const ent of fs.readdirSync(dir, { withFileTypes: true }).sort((a, b) => a.name.localeCompare(b.name))) {\n"
                + "    const full = path.join(dir, ent.name);\n"
                + "    if (ent.isDirectory()) out.push(...collectTsFiles(full));\n"
                + "    else if (ent.isFile() && ent.name.endsWith('.ts')) out.push(full);\n"
                + "  }\n"
                + "  return out;\n"
                + "}\n"
                + "const sources = useStdin\n"
                + "  ? [{ file: 'stdin.ts', text: fs.readFileSync(0, 'utf8') }]\n"
                + "  : collectTsFiles(path.join(rootDir, 'Tools', 'foxglove-extensions', 'unity-cursor-bridge', 'src')).map(f => ({ file: f, text: fs.readFileSync(f, 'utf8') }));\n"
                + "const sfs = sources.map(s => {\n"
                + "  const sf = ts.createSourceFile(s.file, s.text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TS);\n"
                + "  if (sf.parseDiagnostics && sf.parseDiagnostics.length > 0) throw new Error('TS parse error in ' + s.file + ': ' + sf.parseDiagnostics[0].messageText);\n"
                + "  return sf;\n"
                + "});\n"
                + "const sendCursors = [], follows = [], onRenders = [];\n"
                + "function walk(node, fn) { fn(node); ts.forEachChild(node, c => walk(c, fn)); }\n"
                + "for (const sf of sfs) {\n"
                + "  walk(sf, n => {\n"
                + "    if (ts.isFunctionDeclaration(n) && n.name && n.body) {\n"
                + "      const isAsync = (n.modifiers || []).some(m => m.kind === ts.SyntaxKind.AsyncKeyword);\n"
                + "      if (isAsync && n.name.text === 'sendCursor') sendCursors.push(n.body);\n"
                + "      if (!isAsync && n.name.text === 'buildFollowPayload') follows.push(n.body);\n"
                + "    }\n"
                + "    if (ts.isBinaryExpression(n) && n.operatorToken.kind === ts.SyntaxKind.EqualsToken\n"
                + "        && ts.isPropertyAccessExpression(n.left) && ts.isIdentifier(n.left.expression)\n"
                + "        && n.left.expression.text === 'context' && n.left.name.text === 'onRender') {\n"
                + "      if ((ts.isArrowFunction(n.right) || ts.isFunctionExpression(n.right)) && ts.isBlock(n.right.body))\n"
                + "        onRenders.push(n.right.body);\n"
                + "      else throw new Error('unsupported context.onRender handler form');\n"
                + "    }\n"
                + "  });\n"
                + "}\n"
                + "if (sendCursors.length !== 1) throw new Error('expected unique async sendCursor, found ' + sendCursors.length);\n"
                + "if (follows.length !== 1) throw new Error('expected unique buildFollowPayload, found ' + follows.length);\n"
                + "if (onRenders.length !== 1) throw new Error('expected unique context.onRender, found ' + onRenders.length);\n"
                + "let inlineHeaders = false;\n"
                + "walk(sendCursors[0], n => {\n"
                + "  if (ts.isVariableDeclaration(n) && ts.isIdentifier(n.name) && n.name.text === 'headers' && n.initializer && ts.isObjectLiteralExpression(n.initializer)) {\n"
                + "    const props = n.initializer.properties;\n"
                + "    if (props.length === 1 && ts.isPropertyAssignment(props[0])) {\n"
                + "      const key = ts.isStringLiteral(props[0].name) || ts.isIdentifier(props[0].name) ? props[0].name.text : null;\n"
                + "      const val = ts.isStringLiteral(props[0].initializer) ? props[0].initializer.text : null;\n"
                + "      if (key === 'Content-Type' && val === 'application/json') inlineHeaders = true;\n"
                + "    }\n"
                + "  }\n"
                + "});\n"
                + "const retObjs = [];\n"
                + "function walkShallow(node, fn) {\n"
                + "  fn(node);\n"
                + "  ts.forEachChild(node, c => { if (!ts.isFunctionLike(c)) walkShallow(c, fn); });\n"
                + "}\n"
                + "walkShallow(follows[0], n => { if (ts.isReturnStatement(n) && n.expression && ts.isObjectLiteralExpression(n.expression)) retObjs.push(n.expression); });\n"
                + "if (retObjs.length !== 1) throw new Error('expected unique return object, found ' + retObjs.length);\n"
                + "function hasSpread(name) {\n"
                + "  let found = false;\n"
                + "  walk(retObjs[0], n => {\n"
                + "    if ((ts.isSpreadAssignment(n) || ts.isSpreadElement(n)) && ts.isIdentifier(n.expression) && n.expression.text === name)\n"
                + "      found = true;\n"
                + "  });\n"
                + "  return found;\n"
                + "}\n"
                + "let renderInterval = false;\n"
                + "walk(onRenders[0], n => {\n"
                + "  if (ts.isVariableDeclaration(n) && ts.isIdentifier(n.name) && n.name.text === 'minIntervalMs'\n"
                + "      && n.parent && ts.isVariableDeclarationList(n.parent) && (n.parent.flags & ts.NodeFlags.Const) !== 0\n"
                + "      && n.initializer) {\n"
                + "    walk(n.initializer, sub => {\n"
                + "      if (ts.isBinaryExpression(sub) && sub.operatorToken.kind === ts.SyntaxKind.SlashToken\n"
                + "          && ts.isNumericLiteral(sub.left) && sub.left.text === '1000'\n"
                + "          && ts.isPropertyAccessExpression(sub.right) && ts.isIdentifier(sub.right.expression)\n"
                + "          && sub.right.expression.text === 'state' && sub.right.name.text === 'maxHz') {\n"
                + "        renderInterval = true;\n"
                + "      }\n"
                + "    });\n"
                + "  }\n"
                + "});\n"
                + "console.log(JSON.stringify({ no_inline_headers: !inlineHeaders, no_start_spread: !hasSpread('startTime'), no_end_spread: !hasSpread('endTime'), no_render_interval: !renderInterval }));\n";

            var psi = new ProcessStartInfo
            {
                FileName = nodeExe,
                UseShellExecute = false,
                RedirectStandardInput = useStdin,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(jsScript);
            psi.ArgumentList.Add(tsModulePath);
            psi.ArgumentList.Add(useStdin ? "1" : "0");
            psi.ArgumentList.Add(repoRoot);
            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("Failed to start Node.js for TypeScript AST probe.");
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (useStdin)
                {
                    proc.StandardInput.Write(stdinText ?? string.Empty);
                    proc.StandardInput.Close();
                }
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Node.js TypeScript AST probe timed out.");
                }
                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException("TypeScript AST probe failed (exit " + proc.ExitCode + "): " + stderr);
                return stdout.Trim();
            }
        }

        internal static IReadOnlyList<string> U3PtExtractTypeScriptFunctionTokens(
            string relativePath,
            IReadOnlyList<string> signatureTokens)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            return U3PtExtractTypeScriptFunctionTokensFromSource(File.ReadAllText(fullPath), signatureTokens);
        }

        internal static IReadOnlyList<string> U3PtExtractTypeScriptFunctionTokensFromSource(
            string source,
            IReadOnlyList<string> signatureTokens)
        {
            var tokens = U3PtTokenizeTypeScript(source);
            var matchIndex = -1;
            for (var i = 0; i <= tokens.Count - signatureTokens.Count; i++)
            {
                var matched = true;
                for (var j = 0; j < signatureTokens.Count; j++)
                {
                    if (!string.Equals(tokens[i + j], signatureTokens[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                {
                    matchIndex = i;
                    break;
                }
            }
            if (matchIndex < 0)
                return Array.Empty<string>();

            var braceIndex = -1;
            for (var i = matchIndex + signatureTokens.Count; i < tokens.Count; i++)
            {
                if (string.Equals(tokens[i], "{", StringComparison.Ordinal))
                {
                    braceIndex = i;
                    break;
                }
            }
            if (braceIndex < 0)
                return Array.Empty<string>();

            var depth = 0;
            var body = new List<string>();
            for (var i = braceIndex; i < tokens.Count; i++)
            {
                var tok = tokens[i];
                body.Add(tok);
                if (string.Equals(tok, "{", StringComparison.Ordinal)
                    || string.Equals(tok, "${", StringComparison.Ordinal))
                {
                    depth++;
                }
                else if (string.Equals(tok, "}", StringComparison.Ordinal))
                {
                    depth--;
                    if (depth == 0)
                        return body;
                }
            }
            return body;
        }

        internal static bool U3PtContainsTokenSequence(IReadOnlyList<string> tokens, IReadOnlyList<string> sequence)
        {
            if (sequence.Count == 0 || tokens.Count < sequence.Count)
                return false;
            for (var i = 0; i <= tokens.Count - sequence.Count; i++)
            {
                var matched = true;
                for (var j = 0; j < sequence.Count; j++)
                {
                    if (!string.Equals(tokens[i + j], sequence[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                    return true;
            }
            return false;
        }

        internal static List<string> U3PtTokenizeTypeScript(string source)
        {
            var tokens = new List<string>();
            var parenIsCondition = new Stack<bool>();
            var i = 0;
            var prevCanPrecedeRegex = true;
            var prevIsConditionKeyword = false;
            var prevWasDot = false;
            var braceDepth = 0;
            var templateBraceDepths = new Stack<int>();

            void ScanTemplateSegment()
            {
                var start = i;
                while (i < source.Length)
                {
                    if (source[i] == '\\')
                    {
                        i = Math.Min(i + 2, source.Length);
                        continue;
                    }
                    if (source[i] == '`')
                    {
                        i++;
                        tokens.Add("`" + source.Substring(start, i - start));
                        prevCanPrecedeRegex = false;
                        prevIsConditionKeyword = false;
                        prevWasDot = false;
                        return;
                    }
                    if (source[i] == '$' && i + 1 < source.Length && source[i + 1] == '{')
                    {
                        tokens.Add("`" + source.Substring(start, i - start));
                        i += 2;
                        tokens.Add("${");
                        templateBraceDepths.Push(braceDepth);
                        braceDepth++;
                        prevCanPrecedeRegex = true;
                        prevIsConditionKeyword = false;
                        prevWasDot = false;
                        return;
                    }
                    i++;
                }
                tokens.Add("`" + source.Substring(start, i - start));
                prevCanPrecedeRegex = false;
                prevIsConditionKeyword = false;
                prevWasDot = false;
            }

            while (i < source.Length)
            {
                var ch = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && next == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (ch == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i = Math.Min(i + 2, source.Length);
                    continue;
                }
                if (ch == '/' && prevCanPrecedeRegex)
                {
                    var start = i++;
                    var inCharClass = false;
                    while (i < source.Length && source[i] != '\n')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length) { i += 2; continue; }
                        if (source[i] == '[') inCharClass = true;
                        else if (source[i] == ']') inCharClass = false;
                        else if (source[i] == '/' && !inCharClass)
                        {
                            i++;
                            while (i < source.Length && char.IsLetter(source[i])) i++;
                            break;
                        }
                        i++;
                    }
                    tokens.Add(source.Substring(start, i - start));
                    prevCanPrecedeRegex = false;
                    prevIsConditionKeyword = false;
                    prevWasDot = false;
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    var start = i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\') { i += 2; continue; }
                        if (source[i] == quote) { i++; break; }
                        i++;
                    }
                    tokens.Add(source.Substring(start, i - start));
                    prevCanPrecedeRegex = false;
                    prevIsConditionKeyword = false;
                    prevWasDot = false;
                    continue;
                }
                if (ch == '`')
                {
                    i++;
                    ScanTemplateSegment();
                    continue;
                }
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '$')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_' || source[i] == '$'))
                        i++;
                    var ident = source.Substring(start, i - start);
                    tokens.Add(ident);
                    if (prevWasDot)
                    {
                        prevCanPrecedeRegex = false;
                        prevIsConditionKeyword = false;
                    }
                    else
                    {
                        prevCanPrecedeRegex = ident == "return" || ident == "case" || ident == "throw"
                            || ident == "typeof" || ident == "void" || ident == "delete"
                            || ident == "in" || ident == "instanceof" || ident == "of"
                            || ident == "new" || ident == "yield" || ident == "await"
                            || ident == "else" || ident == "do" || ident == "export" || ident == "default";
                        prevIsConditionKeyword = ident == "if" || ident == "while" || ident == "for" || ident == "with"
                            || (ident == "await" && prevIsConditionKeyword);
                    }
                    prevWasDot = false;
                    continue;
                }
                if ((ch == '+' && next == '+') || (ch == '-' && next == '-'))
                {
                    tokens.Add(source.Substring(i, 2));
                    i += 2;
                    prevCanPrecedeRegex = false;
                    prevIsConditionKeyword = false;
                    prevWasDot = false;
                    continue;
                }
                if (ch == '{')
                {
                    braceDepth++;
                    tokens.Add("{");
                    prevCanPrecedeRegex = true;
                    prevIsConditionKeyword = false;
                    prevWasDot = false;
                    i++;
                    continue;
                }
                if (ch == '}')
                {
                    braceDepth--;
                    tokens.Add("}");
                    i++;
                    if (templateBraceDepths.Count > 0 && braceDepth == templateBraceDepths.Peek())
                    {
                        templateBraceDepths.Pop();
                        ScanTemplateSegment();
                    }
                    else
                    {
                        prevCanPrecedeRegex = true;
                        prevIsConditionKeyword = false;
                        prevWasDot = false;
                    }
                    continue;
                }
                tokens.Add(ch.ToString());
                if (ch == '(')
                {
                    parenIsCondition.Push(prevIsConditionKeyword);
                    prevCanPrecedeRegex = true;
                }
                else if (ch == ')')
                {
                    prevCanPrecedeRegex = parenIsCondition.Count > 0 && parenIsCondition.Pop();
                }
                else
                {
                    prevCanPrecedeRegex = ch == ',' || ch == '=' || ch == ':' || ch == '?'
                        || ch == '!' || ch == '[' || ch == ';'
                        || ch == '&' || ch == '|' || ch == '^' || ch == '~' || ch == '+'
                        || ch == '-' || ch == '*' || ch == '%' || ch == '<' || ch == '>';
                }
                prevIsConditionKeyword = false;
                prevWasDot = ch == '.';
                i++;
            }
            return tokens;
        }
    }
}
