// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class RoslynGuardSelfTests
    {
        /// <summary>
        /// Verifies that Phase115F decomposed model checks, Phase175C member-qualified event invocation checks,
        /// Phase176D saveState token-persistence checks (including regex literals), and Phase122 supportsVariant
        /// method-declaration checks (including preceding calls and destructured parameters) catch mutations.
        /// </summary>
        [Fact]
        public void ecomposedEventAndTypeScriptContractsCatchMutations()
        {
            var cleanSubSession = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class M { public event System.Action<int> TerunSubscriptionSessionChanged; void Notify(int p) { var h = TerunSubscriptionSessionChanged; if (h != null) { foreach (System.Action<int> d in h.GetInvocationList()) d(p); } } }",
                "SyntheticCleanSubSession.cs");
            R3CwmAssertNoDirectSubscriptionSessionEventInvocation(cleanSubSession);

            foreach (var badEventInvoke in new[]
            {
                "class M { void F(int p) { TerunSubscriptionSessionChanged?.Invoke(p); } }",
                "class M { void F(int p) { this.TerunSubscriptionSessionChanged?.Invoke(p); } }",
                "class M { void F(int p) { this.TerunSubscriptionSessionChanged.Invoke(p); } }",
                "class M { void F(int p) { this.TerunSubscriptionSessionChanged(p); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badEventInvoke, "SyntheticBadSubSession.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R3CwmAssertNoDirectSubscriptionSessionEventInvocation(roots));
            }

            var cleanMember = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class TerunGenerationMember { object ToTopicMember() => new TopicMember(EmissionTypeName, Topic); }",
                "Decomposed/TerunGenerationModel/GenerationMember.cs");
            R3CwmAssertTerunGenerationModelUsesNormalizedEmissionType(cleanMember);

            var badMember = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class TerunGenerationMember { object ToTopicMember() => new TopicMember(RawTypeName, Topic); }",
                "Decomposed/TerunGenerationModel/GenerationMember.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R3CwmAssertTerunGenerationModelUsesNormalizedEmissionType(badMember));

            var cleanSaveStateWithRegex =
                "function saveState(): void {\n"
                + "  const normalizedEndpoint = state.endpoint.replace(/[}]/g, \"\");\n"
                + "  context.saveState({ endpoint: normalizedEndpoint });\n"
                + "}\n";
            var badSaveStateAfterRegex =
                "function saveState(): void {\n"
                + "  const normalizedEndpoint = state.endpoint.replace(/[}]/g, \"\");\n"
                + "  context.saveState({ token: panel.token.value, endpoint: normalizedEndpoint });\n"
                + "}\n";
            var badSaveStateShorthand =
                "function saveState(): void {\n"
                + "  const token = panel.token.value;\n"
                + "  context.saveState({ token, endpoint: state.endpoint });\n"
                + "}\n";

            R3CwmRunPythonSaveStateContract(cleanSaveStateWithRegex);
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3CwmRunPythonSaveStateContract(badSaveStateAfterRegex));
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3CwmRunPythonSaveStateContract(badSaveStateShorthand));

            var cleanSupportsVariantDestructured =
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n"
                + "  helper(v: TestVariant): boolean { return this.supportsVariant(v); }\n"
                + "  supportsVariant({ features }: TestVariant): boolean {\n"
                + "    if (features.has(TestFeatures.AddExtraDataToRecords)) { return false; }\n"
                + "    return true;\n"
                + "  }\n"
                + "}\n";
            var badSupportsVariantCases = new[]
            {
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n  helper(v: TestVariant): boolean { return this.supportsVariant(v); }\n  supportsVariant(variant: TestVariant): boolean { if (variant.features.has(TestFeatures.UseChunks)) { return false; } return true; }\n}\n",
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n  supportsVariant({ features }: TestVariant): boolean { if (features.has(TestFeatures.UseChunks)) { return false; } return true; }\n}\n",
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n  supportsVariant(variant: TestVariant): boolean { if (variant.features.has(VariantTypes.TestFeatures.UseChunks)) { return false; } return true; }\n}\n",
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n  supportsVariant(variant: TestVariant): boolean { if (variant.features.has(TestFeatures[\"UseChunks\"])) { return false; } return true; }\n}\n",
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n  supportsVariant(variant: TestVariant): boolean { if (variant.features.has(VariantTypes.TestFeatures[\"UseChunks\"])) { return false; } return true; }\n}\n",
            };

            R3CwmRunPythonSupportsVariantContract(cleanSupportsVariantDestructured);
            foreach (var badCase in badSupportsVariantCases)
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3CwmRunPythonSupportsVariantContract(badCase));

            if (R3CwmTryLocateTypeScriptRuntime(out var nodeExe, out var tsModulePath))
            {
                R3CwmRunNodeTsContract(nodeExe, tsModulePath, "saveState", cleanSaveStateWithRegex);
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R3CwmRunNodeTsContract(nodeExe, tsModulePath, "saveState", badSaveStateAfterRegex));
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R3CwmRunNodeTsContract(nodeExe, tsModulePath, "saveState", badSaveStateShorthand));
                R3CwmRunNodeTsContract(nodeExe, tsModulePath, "supportsVariant", cleanSupportsVariantDestructured);
                foreach (var badCase in badSupportsVariantCases)
                    Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3CwmRunNodeTsContract(nodeExe, tsModulePath, "supportsVariant", badCase));
            }
        }

        /// <summary>
        /// Verifies that preprocessor-directive checks, method-group API bans, and fail-closed partial
        /// source-set validation reject regressions while allowing clean code.
        /// </summary>
        [Fact]
        public void nd138NegativeGuardsCatchPreprocessorMethodGroupAndPartialDriftMutations()
        {
            var cleanWarningState = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "internal sealed class WarningDebounceState { internal bool WarnedNotRunning; }",
                "SyntheticCleanWarningState.cs");
            B3R1AssertNoSymbolOrLiteralContaining(cleanWarningState, "ROS2", StringComparison.Ordinal);

            var ros2DirectiveWarningState = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY\ninternal sealed class WarningDebounceState { internal bool WarnedNotRunning = true; }\n#else\ninternal sealed class WarningDebounceState { internal bool WarnedNotRunning; }\n#endif\n",
                "SyntheticRos2DirectiveWarningState.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                B3R1AssertNoSymbolOrLiteralContaining(ros2DirectiveWarningState, "ROS2", StringComparison.Ordinal));

            var cleanCertGen = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class G { void Run() { FoxgloveEditorProcessRunner.Run(null, 1000); } }",
                "SyntheticCleanCertGen.cs");
            B3R1AssertNoSyncProcessStreamReadToEnd(cleanCertGen);

            foreach (var badReadToEnd in new[]
            {
                "class G { string Run(System.Diagnostics.Process process) => process.StandardOutput.ReadToEnd(); }",
                "class G { string Run(System.Diagnostics.Process process) { System.Func<string> read = process.StandardOutput.ReadToEnd; return read(); } }",
                "class G { string Run(System.Diagnostics.Process process) { System.Func<string> read = process.StandardError.ReadToEnd; return read(); } }",
                "class G { string Run(System.Diagnostics.Process process) => process.StandardOutput?.ReadToEnd(); }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badReadToEnd, "SyntheticBadReadToEnd.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B3R1AssertNoSyncProcessStreamReadToEnd(roots));
            }

            var cleanSchemaSettings = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class S { void Sync(dynamic serialized) { serialized.ApplyModifiedProperties(); } }",
                "SyntheticCleanSchemaSettings.cs");
            B3R1AssertNoApplyModifiedPropertiesWithoutUndo(cleanSchemaSettings);

            foreach (var badUndoBypass in new[]
            {
                "class S { void Sync(dynamic serialized) { serialized.ApplyModifiedPropertiesWithoutUndo(); } }",
                "class S { bool Sync(dynamic serialized) { System.Func<bool> apply = serialized.ApplyModifiedPropertiesWithoutUndo; return apply(); } }",
                "class S { void Sync(dynamic serialized) { serialized?.ApplyModifiedPropertiesWithoutUndo(); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badUndoBypass, "SyntheticBadUndoBypass.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B3R1AssertNoApplyModifiedPropertiesWithoutUndo(roots));
            }

            var tempRoot = Path.Combine(Path.GetTempPath(), "b3r1_partial_guard_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var sampleDir = Path.Combine(tempRoot, "Sub");
                Directory.CreateDirectory(sampleDir);
                File.WriteAllText(Path.Combine(sampleDir, "Sample.cs"),
                    "namespace Demo { public partial class Sample { private sealed partial class Binding {} } }");
                File.WriteAllText(Path.Combine(sampleDir, "Sample.PartA.cs"),
                    "namespace Demo { public partial class Sample {} }");
                File.WriteAllText(Path.Combine(sampleDir, "OtherBridge.cs"),
                    "namespace Demo { public partial class OtherBridge { private sealed partial class Binding {} } }");

                var okRoots = B3R1ParseRequiredSourceSetFromRoot(tempRoot, "Sub/Sample.cs", new[] { "Sample.PartA.cs" });
                Assert.NotEmpty(okRoots);

                Assert.Throws<InvalidDataException>(() =>
                    B3R1ParseRequiredSourceSetFromRoot(tempRoot, "Sub/Sample.cs", new[] { "Sample.PartA.cs", "Sample.PartB.cs" }));

                Assert.Throws<InvalidDataException>(() =>
                    B3R1ParseRequiredSourceSetFromRoot(tempRoot, "Sub/Sample.cs", Array.Empty<string>()));

                File.WriteAllText(Path.Combine(sampleDir, "HiddenPartial.cs"),
                    "namespace Demo { public partial class Sample {} }");
                Assert.Throws<InvalidDataException>(() =>
                    B3R1ParseRequiredSourceSetFromRoot(tempRoot, "Sub/Sample.cs", new[] { "Sample.PartA.cs" }));
                File.Delete(Path.Combine(sampleDir, "HiddenPartial.cs"));

                File.WriteAllText(Path.Combine(sampleDir, "SampleLegacy.cs"),
                    "#if UNITY_EDITOR\nnamespace Demo { public partial class Sample {} }\n#endif\n");
                Assert.Throws<InvalidDataException>(() =>
                    B3R1ParseRequiredSourceSetFromRoot(tempRoot, "Sub/Sample.cs", new[] { "Sample.PartA.cs" }));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        private static void R3CwmAssertNoDirectSubscriptionSessionEventInvocation(
            IReadOnlyList<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                    ca => string.Equals(R3CwmExtractTerminalIdentifier(ca.Expression), "TerunSubscriptionSessionChanged", StringComparison.Ordinal)
                          && ca.WhenNotNull is InvocationExpressionSyntax inv
                          && inv.Expression is MemberBindingExpressionSyntax mb
                          && string.Equals(mb.Name.Identifier.ValueText, "Invoke", StringComparison.Ordinal));

                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv =>
                    {
                        if (string.Equals(R3CwmExtractTerminalIdentifier(inv.Expression), "TerunSubscriptionSessionChanged", StringComparison.Ordinal))
                            return true;
                        if (inv.Expression is MemberAccessExpressionSyntax ma
                            && string.Equals(ma.Name.Identifier.ValueText, "Invoke", StringComparison.Ordinal)
                            && string.Equals(R3CwmExtractTerminalIdentifier(ma.Expression), "TerunSubscriptionSessionChanged", StringComparison.Ordinal))
                        {
                            return true;
                        }
                        return false;
                    });
            }
        }

        private static string R3CwmExtractTerminalIdentifier(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            if (expr is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (expr is GenericNameSyntax gen)
                return gen.Identifier.ValueText;
            if (expr is MemberAccessExpressionSyntax ma)
                return ma.Name.Identifier.ValueText;
            if (expr is AliasQualifiedNameSyntax aq)
                return aq.Name.Identifier.ValueText;
            if (expr is QualifiedNameSyntax qn)
                return qn.Right.Identifier.ValueText;
            return null;
        }

        private static void R3CwmAssertTerunGenerationModelUsesNormalizedEmissionType(
            IReadOnlyList<CompilationUnitSyntax> genModelRoots)
        {
            foreach (var root in genModelRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ArgumentListSyntax>(),
                    al =>
                    {
                        for (var i = 0; i + 1 < al.Arguments.Count; i++)
                        {
                            if (string.Equals(al.Arguments[i].Expression.ToString(), "RawTypeName", StringComparison.Ordinal)
                                && string.Equals(al.Arguments[i + 1].Expression.ToString(), "Topic", StringComparison.Ordinal))
                            {
                                return true;
                            }
                        }
                        return false;
                    });
            }
        }

        private static bool R3CwmTryLocateTypeScriptRuntime(out string nodeExe, out string tsModulePath)
        {
            nodeExe = null;
            tsModulePath = null;
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var tsCandidates = new[]
            {
                Path.Combine(repoRoot, "Tools", "foxglove-extensions", "terun-publish-panel", "node_modules", "typescript", "lib", "typescript.js"),
                Path.Combine(repoRoot, "Tools", "foxglove-extensions", "unity-cursor-bridge", "node_modules", "typescript", "lib", "typescript.js"),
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
                    if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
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

        private static void R3CwmRunNodeTsContract(string nodeExe, string tsModulePath, string mode, string sourceText)
        {
            const string jsScript =
                "const fs = require('fs');\n"
                + "const ts = require(process.argv[1]);\n"
                + "const mode = process.argv[2];\n"
                + "const src = fs.readFileSync(0, 'utf8');\n"
                + "const sf = ts.createSourceFile('input.ts', src, ts.ScriptTarget.Latest, true, ts.ScriptKind.TS);\n"
                + "if (sf.parseDiagnostics && sf.parseDiagnostics.length > 0) { console.error('TS_PARSE_ERROR'); process.exit(2); }\n"
                + "function walk(node, fn) { fn(node); ts.forEachChild(node, c => walk(c, fn)); }\n"
                + "if (mode === 'saveState') {\n"
                + "  walk(sf, n => {\n"
                + "    if ((ts.isStringLiteralLike(n) || ts.isTemplateHead(n) || ts.isTemplateMiddle(n) || ts.isTemplateTail(n)) && n.text.includes('<textarea id=\"payload\"')) {\n"
                + "      console.error('FORBIDDEN_TEXTAREA_PAYLOAD'); process.exit(1);\n"
                + "    }\n"
                + "  });\n"
                + "  const fns = [];\n"
                + "  walk(sf, n => { if (ts.isFunctionDeclaration(n) && n.name && n.name.text === 'saveState' && n.body) fns.push(n.body); });\n"
                + "  if (fns.length !== 1) { console.error('EXPECTED_UNIQUE_SAVE_STATE:' + fns.length); process.exit(2); }\n"
                + "  walk(fns[0], n => {\n"
                + "    if (ts.isPropertyAssignment(n)) {\n"
                + "      const k = (ts.isIdentifier(n.name) || ts.isStringLiteral(n.name)) ? n.name.text : null;\n"
                + "      if (k === 'token') { console.error('FORBIDDEN_TOKEN_IN_SAVE_STATE'); process.exit(1); }\n"
                + "    }\n"
                + "    if (ts.isShorthandPropertyAssignment(n) && n.name.text === 'token') { console.error('FORBIDDEN_TOKEN_SHORTHAND_IN_SAVE_STATE'); process.exit(1); }\n"
                + "  });\n"
                + "} else if (mode === 'supportsVariant') {\n"
                + "  const methods = [];\n"
                + "  walk(sf, n => {\n"
                + "    if (ts.isClassDeclaration(n) && n.name && n.name.text === 'CsharpWriterTestRunner') {\n"
                + "      for (const m of n.members) {\n"
                + "        if (ts.isMethodDeclaration(m) && m.name && ts.isIdentifier(m.name) && m.name.text === 'supportsVariant' && m.body) methods.push(m.body);\n"
                + "      }\n"
                + "    }\n"
                + "  });\n"
                + "  if (methods.length !== 1) { console.error('EXPECTED_UNIQUE_SUPPORTS_VARIANT:' + methods.length); process.exit(2); }\n"
                + "  const isTestFeatures = e => (ts.isIdentifier(e) && e.text === 'TestFeatures') || (ts.isPropertyAccessExpression(e) && e.name.text === 'TestFeatures');\n"
                + "  walk(methods[0], n => {\n"
                + "    if (ts.isPropertyAccessExpression(n) && isTestFeatures(n.expression) && n.name.text === 'UseChunks') {\n"
                + "      console.error('FORBIDDEN_USE_CHUNKS_IN_SUPPORTS_VARIANT'); process.exit(1);\n"
                + "    }\n"
                + "    if (ts.isElementAccessExpression(n) && isTestFeatures(n.expression) && ts.isStringLiteral(n.argumentExpression) && n.argumentExpression.text === 'UseChunks') {\n"
                + "      console.error('FORBIDDEN_USE_CHUNKS_INDEX_IN_SUPPORTS_VARIANT'); process.exit(1);\n"
                + "    }\n"
                + "  });\n"
                + "} else { console.error('UNKNOWN_MODE'); process.exit(2); }\n";

            var psi = new ProcessStartInfo
            {
                FileName = nodeExe,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(jsScript);
            psi.ArgumentList.Add(tsModulePath);
            psi.ArgumentList.Add(mode);
            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                proc.StandardInput.Write(sourceText);
                proc.StandardInput.Close();
                Assert.True(proc.WaitForExit(30000), "Node TS AST probe timed out.");
                var stdout = outTask.GetAwaiter().GetResult();
                var stderr = errTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Node TS AST contract failed (" + mode + "): " + stderr + stdout);
            }
        }

        private static string R3CwmBuildPythonTsLexerHeader()
        {
            return "import sys\n"
                + "src = sys.stdin.read().replace('\\r\\n', '\\n')\n"
                + "REGEX_KW = {'return','case','throw','typeof','void','delete','in','instanceof','of','new','yield','await','else','do'}\n"
                + "CTRL_KW = {'if','while','for','with'}\n"
                + "def lex_ts(s):\n"
                + "    toks, i, n = [], 0, len(s)\n"
                + "    brace_depth, tpl_depths, paren_stack, slash_mode = 0, [], [], 'regex'\n"
                + "    def read_tpl(idx):\n"
                + "        buf = []\n"
                + "        while idx < n:\n"
                + "            ch = s[idx]\n"
                + "            if ch == '\\\\':\n"
                + "                if idx + 1 >= n: sys.exit('UNSUPPORTED_TPL_ESCAPE')\n"
                + "                buf.append(s[idx:idx+2]); idx += 2; continue\n"
                + "            if ch == '`': toks.append(('STR', ''.join(buf))); return idx + 1, False\n"
                + "            if ch == '$' and idx + 1 < n and s[idx+1] == '{': toks.append(('STR', ''.join(buf))); return idx + 2, True\n"
                + "            buf.append(ch); idx += 1\n"
                + "        sys.exit('UNSUPPORTED_UNTERMINATED_TPL')\n"
                + "    while i < n:\n"
                + "        c, nxt = s[i], (s[i+1] if i+1 < n else '')\n"
                + "        if c.isspace(): i += 1; continue\n"
                + "        if c == '/' and nxt == '/':\n"
                + "            j = s.find('\\n', i + 2); i = n if j < 0 else j + 1; continue\n"
                + "        if c == '/' and nxt == '*':\n"
                + "            j = s.find('*/', i + 2)\n"
                + "            if j < 0: sys.exit('UNSUPPORTED_COMMENT')\n"
                + "            i = j + 2; continue\n"
                + "        if c in ('\"', \"'\"):\n"
                + "            q = c; i += 1; buf = []\n"
                + "            while i < n and s[i] != q:\n"
                + "                if s[i] == '\\n': sys.exit('UNSUPPORTED_STR')\n"
                + "                if s[i] == '\\\\' and i + 1 < n: buf.append(s[i+1]); i += 2\n"
                + "                else: buf.append(s[i]); i += 1\n"
                + "            if i >= n: sys.exit('UNSUPPORTED_STR')\n"
                + "            toks.append(('STR', ''.join(buf))); i += 1; slash_mode = 'div'; continue\n"
                + "        if c == '`':\n"
                + "            i, opened = read_tpl(i + 1)\n"
                + "            if opened: tpl_depths.append(brace_depth); brace_depth += 1; slash_mode = 'regex'\n"
                + "            else: slash_mode = 'div'\n"
                + "            continue\n"
                + "        if c == '/':\n"
                + "            if slash_mode == 'ambiguous': sys.exit('UNSUPPORTED_AMBIGUOUS_SLASH')\n"
                + "            if slash_mode == 'regex':\n"
                + "                i += 1; in_cls = False; closed = False\n"
                + "                while i < n:\n"
                + "                    rc = s[i]\n"
                + "                    if rc == '\\n': sys.exit('UNSUPPORTED_REGEX')\n"
                + "                    if rc == '\\\\' and i + 1 < n: i += 2; continue\n"
                + "                    if rc == '[': in_cls = True; i += 1; continue\n"
                + "                    if rc == ']': in_cls = False; i += 1; continue\n"
                + "                    if rc == '/' and not in_cls: i += 1; closed = True; break\n"
                + "                    i += 1\n"
                + "                if not closed: sys.exit('UNSUPPORTED_REGEX')\n"
                + "                while i < n and (s[i].isalpha() or s[i] == '_'): i += 1\n"
                + "                toks.append(('REGEX', '/.../')); slash_mode = 'div'; continue\n"
                + "            toks.append(('SYM', '/')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if (c == '+' and nxt == '+') or (c == '-' and nxt == '-'):\n"
                + "            toks.append(('SYM', c + nxt)); i += 2; continue\n"
                + "        if c == '=' and nxt == '>':\n"
                + "            toks.append(('SYM', '=>')); i += 2; slash_mode = 'regex'; continue\n"
                + "        if c.isalpha() or c in ('_', '$'):\n"
                + "            j = i + 1\n"
                + "            while j < n and (s[j].isalnum() or s[j] in ('_', '$')): j += 1\n"
                + "            w = s[i:j]\n"
                + "            prev_dot = bool(toks) and toks[-1] == ('SYM', '.')\n"
                + "            toks.append(('ID', w)); i = j\n"
                + "            slash_mode = 'regex' if ((not prev_dot) and w in REGEX_KW) else 'div'; continue\n"
                + "        if c.isdigit():\n"
                + "            j = i + 1\n"
                + "            while j < n and (s[j].isalnum() or s[j] in ('_', '.')): j += 1\n"
                + "            toks.append(('NUM', s[i:j])); i = j; slash_mode = 'div'; continue\n"
                + "        if c == '{': brace_depth += 1; toks.append(('SYM', '{')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if c == '}':\n"
                + "            if tpl_depths and brace_depth - 1 == tpl_depths[-1]:\n"
                + "                tpl_depths.pop(); brace_depth -= 1; i, opened = read_tpl(i + 1)\n"
                + "                if opened: tpl_depths.append(brace_depth); brace_depth += 1; slash_mode = 'regex'\n"
                + "                else: slash_mode = 'div'\n"
                + "                continue\n"
                + "            brace_depth -= 1; toks.append(('SYM', '}')); i += 1; slash_mode = 'ambiguous'; continue\n"
                + "        if c == '>': toks.append(('SYM', '>')); i += 1; slash_mode = 'ambiguous'; continue\n"
                + "        if c == '(':\n"
                + "            prev = toks[-1] if toks else ('','')\n"
                + "            paren_stack.append(prev[0] == 'ID' and prev[1] in CTRL_KW)\n"
                + "            toks.append(('SYM', '(')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if c == ')':\n"
                + "            is_c = paren_stack.pop() if paren_stack else False\n"
                + "            toks.append(('SYM', ')')); i += 1; slash_mode = 'regex' if is_c else 'div'; continue\n"
                + "        if c == ']': toks.append(('SYM', ']')); i += 1; slash_mode = 'div'; continue\n"
                + "        toks.append(('SYM', c)); i += 1; slash_mode = 'regex'\n"
                + "    return toks\n"
                + "def match_bal(toks, idx, op, cl):\n"
                + "    d, j = 0, idx\n"
                + "    while j < len(toks):\n"
                + "        if toks[j] == ('SYM', op): d += 1\n"
                + "        elif toks[j] == ('SYM', cl):\n"
                + "            d -= 1\n"
                + "            if d == 0: return j\n"
                + "        j += 1\n"
                + "    sys.exit('UNSUPPORTED_UNBALANCED_' + op)\n"
                + "def skip_ret_to_body(toks, after_paren):\n"
                + "    k, expect_type = after_paren, False\n"
                + "    while k < len(toks):\n"
                + "        tk = toks[k]\n"
                + "        if tk == ('SYM', '{'):\n"
                + "            end_b = match_bal(toks, k, '{', '}')\n"
                + "            if not expect_type: return k, end_b\n"
                + "            k = end_b + 1; expect_type = False; continue\n"
                + "        if tk == ('SYM', '<'): k = match_bal(toks, k, '<', '>') + 1; expect_type = False; continue\n"
                + "        if tk == ('SYM', '('): k = match_bal(toks, k, '(', ')') + 1; expect_type = False; continue\n"
                + "        if tk in (('SYM', ':'), ('SYM', '&'), ('SYM', '|')): expect_type = True; k += 1; continue\n"
                + "        if tk == ('SYM', ';'): return None, None\n"
                + "        expect_type = False; k += 1\n"
                + "    return None, None\n";
        }

        private static void R3CwmRunPythonSaveStateContract(string sourceText)
        {
            var script = R3CwmBuildPythonTsLexerHeader()
                + "toks = lex_ts(src)\n"
                + "for k, v in toks:\n"
                + "    if k == 'STR' and '<textarea id=\"payload\"' in v: sys.exit('FORBIDDEN_TEXTAREA_PAYLOAD')\n"
                + "bodies = []\n"
                + "for idx in range(len(toks) - 2):\n"
                + "    if toks[idx] == ('ID', 'function') and toks[idx + 1] == ('ID', 'saveState') and toks[idx + 2] == ('SYM', '('):\n"
                + "        end_p = match_bal(toks, idx + 2, '(', ')')\n"
                + "        b0, b1 = skip_ret_to_body(toks, end_p + 1)\n"
                + "        if b0 is not None: bodies.append(toks[b0:b1 + 1])\n"
                + "if len(bodies) != 1: sys.exit('EXPECTED_UNIQUE_SAVE_STATE:' + str(len(bodies)))\n"
                + "body = bodies[0]\n"
                + "for j in range(len(body) - 1):\n"
                + "    if body[j] in (('ID', 'token'), ('STR', 'token')) and body[j + 1] == ('SYM', ':'):\n"
                + "        sys.exit('FORBIDDEN_TOKEN_IN_SAVE_STATE')\n"
                + "    if body[j] == ('ID', 'token') and body[j + 1] in (('SYM', ','), ('SYM', '}')) and j > 0 and body[j - 1] in (('SYM', '{'), ('SYM', ',')):\n"
                + "        sys.exit('FORBIDDEN_TOKEN_SHORTHAND_IN_SAVE_STATE')\n";

            R3CwmRunPythonProbe(script, stdinText: sourceText);
        }

        private static void R3CwmRunPythonSupportsVariantContract(string sourceText)
        {
            var script = R3CwmBuildPythonTsLexerHeader()
                + "toks = lex_ts(src)\n"
                + "cls_idx = next((i for i in range(len(toks) - 1) if toks[i] == ('ID', 'class') and toks[i + 1] == ('ID', 'CsharpWriterTestRunner')), None)\n"
                + "if cls_idx is None: sys.exit('MISSING_RUNNER_CLASS')\n"
                + "cb0 = next((j for j in range(cls_idx, len(toks)) if toks[j] == ('SYM', '{')), None)\n"
                + "if cb0 is None: sys.exit('MISSING_RUNNER_CLASS_BODY')\n"
                + "cb1 = match_bal(toks, cb0, '{', '}')\n"
                + "bodies = []\n"
                + "k = cb0 + 1\n"
                + "while k < cb1:\n"
                + "    if toks[k] == ('SYM', '{'): k = match_bal(toks, k, '{', '}') + 1; continue\n"
                + "    if toks[k] == ('ID', 'supportsVariant') and k + 1 < cb1 and toks[k + 1] == ('SYM', '('):\n"
                + "        end_p = match_bal(toks, k + 1, '(', ')')\n"
                + "        b0, b1 = skip_ret_to_body(toks, end_p + 1)\n"
                + "        if b0 is None: sys.exit('MISSING_SUPPORTS_VARIANT_BODY')\n"
                + "        bodies.append(toks[b0:b1 + 1]); k = b1 + 1; continue\n"
                + "    k += 1\n"
                + "if len(bodies) != 1: sys.exit('EXPECTED_UNIQUE_SUPPORTS_VARIANT:' + str(len(bodies)))\n"
                + "body = bodies[0]\n"
                + "for j in range(len(body) - 2):\n"
                + "    if body[j:j + 3] == [('ID', 'TestFeatures'), ('SYM', '.'), ('ID', 'UseChunks')]:\n"
                + "        sys.exit('FORBIDDEN_USE_CHUNKS_IN_SUPPORTS_VARIANT')\n"
                + "    if j + 3 < len(body) and body[j:j + 4] == [('ID', 'TestFeatures'), ('SYM', '['), ('STR', 'UseChunks'), ('SYM', ']')]:\n"
                + "        sys.exit('FORBIDDEN_USE_CHUNKS_INDEX_IN_SUPPORTS_VARIANT')\n";

            R3CwmRunPythonProbe(script, stdinText: sourceText);
        }

        private static void R3CwmRunPythonProbe(string script, string stdinText = null, params string[] args)
        {
            string pythonExe = null;
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var probe = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    probe.ArgumentList.Add("--version");
                    using (var p = Process.Start(probe))
                    {
                        if (p != null && p.WaitForExit(5000) && p.ExitCode == 0)
                        {
                            pythonExe = candidate;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for TS lexer probe.");

            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardInput = stdinText != null,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                if (stdinText != null)
                {
                    proc.StandardInput.Write(stdinText);
                    proc.StandardInput.Close();
                }
                Assert.True(proc.WaitForExit(30000), "TS lexer probe timed out.");
                var stdout = outTask.GetAwaiter().GetResult();
                var stderr = errTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "TS lexer probe failed: " + stderr + stdout);
            }
        }

        private static void B3R1AssertNoSyncProcessStreamReadToEnd(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "ReadToEnd",
                node =>
                {
                    if (node is MemberAccessExpressionSyntax ma)
                    {
                        var recv = B3R1ExtractTerminalIdentifier(ma.Expression);
                        return string.Equals(recv, "StandardOutput", StringComparison.Ordinal)
                               || string.Equals(recv, "StandardError", StringComparison.Ordinal);
                    }

                    if (node is MemberBindingExpressionSyntax
                        && node.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault() is ConditionalAccessExpressionSyntax ca)
                    {
                        var recv = B3R1ExtractTerminalIdentifier(ca.Expression);
                        return string.Equals(recv, "StandardOutput", StringComparison.Ordinal)
                               || string.Equals(recv, "StandardError", StringComparison.Ordinal);
                    }

                    return false;
                });
        }

        private static void B3R1AssertNoApplyModifiedPropertiesWithoutUndo(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(roots, "ApplyModifiedPropertiesWithoutUndo");
            B3R1AssertNoSymbolOrLiteralContaining(roots, "ApplyModifiedPropertiesWithoutUndo", StringComparison.Ordinal);
        }

        private static string B3R1ExtractTerminalIdentifier(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            if (expr is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (expr is GenericNameSyntax gen)
                return gen.Identifier.ValueText;
            if (expr is MemberAccessExpressionSyntax ma)
                return ma.Name.Identifier.ValueText;
            if (expr is AliasQualifiedNameSyntax aq)
                return aq.Name.Identifier.ValueText;
            if (expr is QualifiedNameSyntax qn)
                return qn.Right.Identifier.ValueText;
            return null;
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R1ParseRequiredSourceSetFromRoot(
            string rootDir,
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames)
        {
            var primaryFull = Path.Combine(rootDir, primaryRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(primaryFull))
                throw new FileNotFoundException("Expected source file was not found: " + primaryRelativePath, primaryFull);

            var dir = Path.GetDirectoryName(primaryFull)
                      ?? throw new DirectoryNotFoundException("Missing directory for: " + primaryRelativePath);
            var primaryName = Path.GetFileName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            var expectedNames = new HashSet<string>(StringComparer.Ordinal) { primaryName };
            if (expectedSiblingFileNames != null)
            {
                foreach (var sibling in expectedSiblingFileNames)
                    expectedNames.Add(sibling);
            }

            var missingExpected = expectedNames
                .Where(n => !File.Exists(Path.Combine(dir, n)))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var actualStemSiblings = Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetFileName(p))
                .Append(primaryName)
                .ToHashSet(StringComparer.Ordinal);
            var unexpectedStemSiblings = actualStemSiblings
                .Except(expectedNames)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            if (missingExpected.Length > 0 || unexpectedStemSiblings.Length > 0)
            {
                throw new InvalidDataException(
                    "Partial source set mismatch for " + primaryRelativePath
                    + ". Missing: " + string.Join(", ", missingExpected)
                    + "; unexpected: " + string.Join(", ", unexpectedStemSiblings));
            }

            var roots = new List<CompilationUnitSyntax>();
            var primaryRoots = RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, primaryRelativePath);
            roots.AddRange(primaryRoots);

            var primaryPartialTypes = primaryRoots
                .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .Where(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)))
                .Select(t => B3R1GetQualifiedTypeKey(t))
                .ToHashSet(StringComparer.Ordinal);

            var dirRel = Path.GetRelativePath(rootDir, dir).Replace('\\', '/');
            foreach (var siblingName in expectedNames.Where(n => !string.Equals(n, primaryName, StringComparison.Ordinal))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                var siblingRel = string.IsNullOrEmpty(dirRel) || dirRel == "."
                    ? siblingName
                    : dirRel + "/" + siblingName;
                roots.AddRange(RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, siblingRel));
            }

            if (primaryPartialTypes.Count > 0)
            {
                foreach (var otherFile in Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var fileName = Path.GetFileName(otherFile);
                    if (expectedNames.Contains(fileName))
                        continue;

                    var otherRoots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(File.ReadAllText(otherFile), fileName);
                    var unexpectedPartial = otherRoots
                        .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                        .FirstOrDefault(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))
                                             && primaryPartialTypes.Contains(B3R1GetQualifiedTypeKey(t)));
                    if (unexpectedPartial != null)
                    {
                        throw new InvalidDataException(
                            "Unexpected partial declaration of '" + B3R1GetQualifiedTypeKey(unexpectedPartial)
                            + "' found in unlisted file '" + fileName + "' alongside " + primaryRelativePath + ".");
                    }
                }
            }

            return roots;
        }

        private static string B3R1GetQualifiedTypeKey(TypeDeclarationSyntax typeDecl)
        {
            var typeParts = typeDecl.AncestorsAndSelf()
                .OfType<TypeDeclarationSyntax>()
                .Reverse()
                .Select(t => t.Identifier.ValueText + (t.Arity > 0 ? "`" + t.Arity : string.Empty));
            var nsParts = typeDecl.Ancestors()
                .OfType<BaseNamespaceDeclarationSyntax>()
                .Reverse()
                .Select(ns => ns.Name.ToString());
            var nsPrefix = string.Join(".", nsParts);
            var typeChain = string.Join("+", typeParts);
            return string.IsNullOrEmpty(nsPrefix) ? typeChain : nsPrefix + "." + typeChain;
        }

        private static void B3R1AssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var directiveTokenHit = root.DescendantNodes(descendIntoTrivia: true)
                    .OfType<DirectiveTriviaSyntax>()
                    .SelectMany(d => d.DescendantTokens())
                    .FirstOrDefault(t => (t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken))
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(directiveTokenHit == default,
                    "Forbidden preprocessor directive token containing '" + fragment + "' found: " + directiveTokenHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }
    }
}
