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
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SourceRuleGuardTests
    {
        /// <summary>
        /// Verifies that the cursor-bridge 4-file source manifest covers all implementation files and fails closed
        /// on missing/extra files, and that CopySubscribersForPublish rejects both direct calls and delegate bindings
        /// to SendBinary / SendDataBinary.
        /// </summary>
        [Fact]
        public void CursorBridgeAllFilesAndLockSendDelegateContractsCatchMutations()
        {
            var tempSrc = Path.Combine(Path.GetTempPath(), "r2rcb_ts_guard_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempSrc);
            try
            {
                File.WriteAllText(Path.Combine(tempSrc, "index.ts"), "export const ok = 1;\n");
                File.WriteAllText(Path.Combine(tempSrc, "helpers.ts"), "export function helper() { return 1; }\n");
                File.WriteAllText(Path.Combine(tempSrc, "panel.ts"), "export function initPanel() {}\n");
                File.WriteAllText(Path.Combine(tempSrc, "panel_dom.ts"), "export const label = 'Sync';\n");
                File.WriteAllText(Path.Combine(tempSrc, "index.test.ts"), "export const testOnly = 'Sent sequence';\n");

                R2RcbAssertCursorBridgeSourcesForbiddenTokens(
                    tempSrc,
                    new[] { "/v1/data", "Current time", "Sent sequence", "Unity rejected sequence" },
                    new[] { "fetchUnityState", "suppressForwardUntilMs" });

                File.WriteAllText(Path.Combine(tempSrc, "panel_dom.ts"), "export const label = 'Sent sequence';\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R2RcbAssertCursorBridgeSourcesForbiddenTokens(
                        tempSrc,
                        new[] { "/v1/data", "Current time", "Sent sequence", "Unity rejected sequence" },
                        new[] { "fetchUnityState", "suppressForwardUntilMs" }));

                File.WriteAllText(Path.Combine(tempSrc, "panel_dom.ts"), "export const label = 'Sync';\n");
                File.WriteAllText(Path.Combine(tempSrc, "helpers.ts"), "export function fetchUnityState() { return 1; }\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R2RcbAssertCursorBridgeSourcesForbiddenTokens(
                        tempSrc,
                        new[] { "/v1/data", "Current time", "Sent sequence", "Unity rejected sequence" },
                        new[] { "fetchUnityState", "suppressForwardUntilMs" }));

                File.WriteAllText(Path.Combine(tempSrc, "helpers.ts"), "export function helper() { return 1; }\n");
                File.WriteAllText(Path.Combine(tempSrc, "extra.ts"), "export const extra = 1;\n");
                Assert.Throws<InvalidDataException>(() =>
                    R2RcbAssertCursorBridgeSourcesForbiddenTokens(
                        tempSrc,
                        new[] { "Sent sequence" },
                        new[] { "fetchUnityState" }));
            }
            finally
            {
                if (Directory.Exists(tempSrc))
                    Directory.Delete(tempSrc, recursive: true);
            }

            var cleanLock = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class S { void CopySubscribersForPublish() { lock (_lock) { _scratch.Add(1); } } }",
                "SyntheticCleanLock.cs");
            R2RcbAssertCopySubscribersNoTransportSend(
                cleanLock.SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CopySubscribersForPublish")));

            foreach (var badLock in new[]
            {
                "class S { void CopySubscribersForPublish(uint c, byte[] p) { lock (_lock) { _transport.SendBinary(c, p); } } }",
                "class S { void CopySubscribersForPublish(uint c, byte[] p) { lock (_lock) { System.Action<uint, byte[]> send = _transport.SendBinary; send(c, p); } } }",
                "class S { void CopySubscribersForPublish(uint c, byte[] p) { lock (_lock) { System.Action<uint, byte[]> send = _transport.SendDataBinary; send(c, p); } } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badLock, "SyntheticBadLockSend.cs");
                var methods = roots.SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CopySubscribersForPublish"));
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R2RcbAssertCopySubscribersNoTransportSend(methods));
            }
        }

        /// <summary>
        /// Verifies the string-literal negative contract catches both plain and interpolated string regressions.
        /// </summary>
        [Fact]
        public void StringLiteralContractCatchesPlainAndInterpolatedRegressions()
        {
            var cleanRoots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class Hook { string P() => \"Assets/Other/file.cs\"; }",
                "SyntheticCleanHook.cs");
            B2BrAssertNoStringLiteralContaining(cleanRoots, "Scripts/Generated", StringComparison.Ordinal);

            var plainRegression = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class Hook { string P() => \"Assets/Scripts/Generated/file.cs\"; }",
                "SyntheticPlainHook.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                B2BrAssertNoStringLiteralContaining(plainRegression, "Scripts/Generated", StringComparison.Ordinal));

            var interpolatedRegression = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class Hook { string P(string root, string file) => $\"{root}/Scripts/Generated/{file}\"; }",
                "SyntheticInterpolatedHook.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                B2BrAssertNoStringLiteralContaining(interpolatedRegression, "Scripts/Generated", StringComparison.Ordinal));
        }

        private static void R2RcbAssertCopySubscribersNoTransportSend(IEnumerable<MethodDeclarationSyntax> copySubs)
        {
            var methods = copySubs.ToArray();
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(methods, "SendBinary");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(methods, "SendDataBinary");
        }

        private static void R2RcbAssertCursorBridgeSourcesForbiddenTokens(
            string srcDirectory,
            string[] forbiddenLiterals,
            string[] forbiddenIdentifiers)
        {
            if (!Directory.Exists(srcDirectory))
                throw new DirectoryNotFoundException("Cursor bridge src directory was not found: " + srcDirectory);

            var expectedSources = new[] { "helpers.ts", "index.ts", "panel.ts", "panel_dom.ts" };
            var knownTestFiles = new HashSet<string>(new[] { "index.test.ts" }, StringComparer.Ordinal);
            var actualAll = Directory.GetFiles(srcDirectory, "*.ts", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(srcDirectory, p).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            var unexpectedTests = actualAll
                .Where(name => name.EndsWith(".test.ts", StringComparison.OrdinalIgnoreCase) && !knownTestFiles.Contains(name))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (unexpectedTests.Length > 0)
            {
                throw new InvalidDataException(
                    "Cursor bridge source set contains unknown test files: " + string.Join(", ", unexpectedTests));
            }

            var actualSources = actualAll
                .Except(knownTestFiles, StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (!expectedSources.SequenceEqual(actualSources, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    "Cursor bridge source set mismatch. Expected: " + string.Join(", ", expectedSources)
                    + "; actual: " + string.Join(", ", actualSources));
            }

            var fullPaths = expectedSources.Select(name => Path.Combine(srcDirectory, name)).ToArray();
            R2RcbAssertTypeScriptFilesForbiddenTokens(fullPaths, forbiddenLiterals, forbiddenIdentifiers);
        }

        private static void R2RcbAssertTypeScriptFilesForbiddenTokens(
            string[] fullTsPaths,
            string[] forbiddenLiterals,
            string[] forbiddenIdentifiers)
        {
            const string script =
                "import json, pathlib, sys\n"
                + "forb_lits = json.loads(sys.argv[1])\n"
                + "forb_ids = set(json.loads(sys.argv[2]))\n"
                + "for fp in sys.argv[3:]:\n"
                + "    src = pathlib.Path(fp).read_text(encoding='utf-8')\n"
                + "    i, n = 0, len(src)\n"
                + "    lits, ids = [], []\n"
                + "    while i < n:\n"
                + "        c = src[i]\n"
                + "        if c == '/' and i + 1 < n and src[i + 1] == '/':\n"
                + "            j = src.find('\\n', i + 2)\n"
                + "            i = n if j < 0 else j + 1\n"
                + "        elif c == '/' and i + 1 < n and src[i + 1] == '*':\n"
                + "            j = src.find('*/', i + 2)\n"
                + "            i = n if j < 0 else j + 2\n"
                + "        elif c in ('\"', \"'\", '`'):\n"
                + "            q = c; i += 1; buf = []\n"
                + "            while i < n:\n"
                + "                ch = src[i]\n"
                + "                if ch == '\\\\' and i + 1 < n: buf.append(src[i + 1]); i += 2\n"
                + "                elif ch == q: i += 1; break\n"
                + "                else: buf.append(ch); i += 1\n"
                + "            lits.append(''.join(buf))\n"
                + "        elif c.isalpha() or c in ('_', '$'):\n"
                + "            j = i + 1\n"
                + "            while j < n and (src[j].isalnum() or src[j] in ('_', '$')): j += 1\n"
                + "            ids.append(src[i:j]); i = j\n"
                + "        else:\n"
                + "            i += 1\n"
                + "    for f in forb_lits:\n"
                + "        if any(f in lit for lit in lits): sys.exit('FORBIDDEN_TS_LITERAL:' + f + ':' + fp)\n"
                + "    for fid in forb_ids:\n"
                + "        if fid in ids or any(fid in lit for lit in lits): sys.exit('FORBIDDEN_TS_ID:' + fid + ':' + fp)\n";

            var args = new List<string>(fullTsPaths.Length + 2)
            {
                JsonSerializer.Serialize(forbiddenLiterals),
                JsonSerializer.Serialize(forbiddenIdentifiers),
            };
            args.AddRange(fullTsPaths);
            R2RcbRunPythonProbe(script, args.ToArray());
        }

        private static void R2RcbRunPythonProbe(string script, params string[] args)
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
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for structured probe.");

            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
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
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "Structured probe timed out.");
                Assert.True(proc.ExitCode == 0, "Structured probe failed: " + stderr + stdout);
            }
        }

        private static string B2BrFormatSpan(FileLinePositionSpan span)
        {
            var path = string.IsNullOrEmpty(span.Path) ? "<memory>" : span.Path;
            return path + ":" + (span.StartLinePosition.Line + 1);
        }

        private static void B2BrAssertNoStringLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(literalHit == null,
                    "Forbidden string literal containing '" + fragment + "' at "
                    + (literalHit == null ? string.Empty : B2BrFormatSpan(literalHit.GetLocation().GetLineSpan()) + ": " + literalHit));

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(interpHit == null,
                    "Forbidden interpolated string text containing '" + fragment + "' at "
                    + (interpHit == null ? string.Empty : B2BrFormatSpan(interpHit.GetLocation().GetLineSpan()) + ": " + interpHit.TextToken.ValueText));
            }
        }
    }
}
