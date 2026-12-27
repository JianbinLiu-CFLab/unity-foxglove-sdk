// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R6 (MCAP compatibility/conformance/DataLoader wiring, McapReplayEngine, and transport/TLS/frame-codec security closure).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces multi-profile Roslyn AST, Python AST, and Phase Registry contracts replacing
    /// source-text assertions in Phase120, Phase120B, Phase121, Phase140_10, and Phase140_6
    /// validations (Wave 233-R6).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class McapConformanceReplayAndTransportSecurityClosureContractsTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";

        /// <summary>
        /// Verifies Phase120/120B/121 PhaseValidationRegistry wiring, DataLoader backfill bounds,
        /// McapReader zero-temp schema/channel decode, and Phase121 conformance overlay isolation.
        /// </summary>
        [Fact]
        public void McapCompatibilityConformanceAndDataLoaderClosureContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            var p120 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase120");
            Assert.Equal("Phase120Validation.Validate", p120.TargetMethodExpression);
            var p120Official = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase120-official");
            Assert.Equal("Phase120Validation.ValidateOfficial", p120Official.TargetMethodExpression);
            foreach (var prior in new[] { "--phase116", "--phase117", "--phase118" })
                PhaseRegistryReflectionContract.RequireFlagEntry(entries, prior);

            var p120b = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase120b");
            Assert.Equal("Phase120BValidation.Validate", p120b.TargetMethodExpression);

            var p121 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase121");
            Assert.Equal("Phase121Validation.Validate", p121.TargetMethodExpression);
            var p121Conf = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase121-conformance");
            Assert.Equal("Phase121Validation.ValidateConformance", p121Conf.TargetMethodExpression);

            var dataLoaderRoots = R6McrParseWithPartials(
                CoreRoot + "/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var getBackfillMethods = dataLoaderRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "GetBackfill"))
                .ToArray();
            Assert.NotEmpty(getBackfillMethods);
            foreach (var m in getBackfillMethods)
            {
                Assert.DoesNotContain(
                    m.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "StartTimeNs", StringComparison.Ordinal)
                         && string.Equals(a.Right.ToString(), "0", StringComparison.Ordinal));
            }

            var readerRoots = R6McrParseWithPartials(CoreRoot + "/Runtime/IO/Mcap/Reader/McapReader.cs");
            foreach (var root in readerRoots)
            {
                foreach (var forbiddenVar in new[] { "schemaContent", "channelContent" })
                {
                    Assert.DoesNotContain(
                        root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                        v => string.Equals(v.Identifier.ValueText, forbiddenVar, StringComparison.Ordinal)
                             && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                             && arr.Type.ElementType is PredefinedTypeSyntax pt
                             && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                             && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                                 string.Equals(s.ToString(), "recordLength", StringComparison.Ordinal))));
                    Assert.DoesNotContain(
                        root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                        a => string.Equals(a.Left.ToString(), forbiddenVar, StringComparison.Ordinal)
                             && a.Right is ArrayCreationExpressionSyntax arr
                             && arr.Type.ElementType is PredefinedTypeSyntax pt
                             && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                             && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                                 string.Equals(s.ToString(), "recordLength", StringComparison.Ordinal))));
                }
            }

            R6McrAssertConformanceScriptContracts(RoslynNegativeContractAssert.LocateRepositoryRoot());
        }

        /// <summary>
        /// Verifies Phase140_10 McapReplayEngine null-safety/sorting/cleanup guards and
        /// Phase140_6 WsSendQueue, CertificateDistributor, TlsOptions, and WsFrameCodec security guards.
        /// </summary>
        [Fact]
        public void ReplayEngineAndTransportSecurityClosureContractsHold()
        {
            var replayRoots = R6McrParseWithPartials(CoreRoot + "/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            foreach (var root in replayRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.GreaterThanExpression)
                         && string.Equals(b.Left.ToString(), "_summary.ChunkIndexes.Count", StringComparison.Ordinal)
                         && string.Equals(b.Right.ToString(), "0", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantTrivia(),
                    tr => tr.ToFullString().IndexOf("Dequeues the oldest pending message and updates the last emitted time.", StringComparison.Ordinal) >= 0);
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.LessThanOrEqualExpression)
                         && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("PeekPending().LogTime"))
                         && string.Equals(b.Right.ToString(), "clampedNow", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "LogCrcWarning", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                replayRoots,
                "Insert",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "result", StringComparison.Ordinal));
            var snapshotMethods = replayRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Snapshot"))
                .ToArray();
            Assert.NotEmpty(snapshotMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(snapshotMethods, "OrderBy");
            RoslynNegativeContractAssert.AssertNoInvocation(snapshotMethods, "ThenBy");

            var sendQueueRoots = R6McrParseWithPartials(
                CoreRoot + "/Runtime/Transport/WebSocket/WsSendQueue.cs");
            var waitMethods = sendQueueRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "WaitUntilEmpty"))
                .ToArray();
            Assert.NotEmpty(waitMethods);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                waitMethods,
                "UtcNow",
                n => n is MemberAccessExpressionSyntax ma
                     && R6McrIsTypeReceiverNamed(ma.Expression, "DateTime"));

            var certDistRoots = R6McrParseWithPartials(
                CoreRoot + "/Runtime/Transport/Security/FoxgloveCertificateDistributor.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(certDistRoots, "FileInfo");

            var tlsRoots = R6McrParseWithPartials(
                CoreRoot + "/Runtime/Transport/Security/FoxgloveTlsOptions.cs");
            R6McrAssertTlsOptionsNoExportableFlag(tlsRoots);

            var frameCodecRoots = R6McrParseWithPartials(
                CoreRoot + "/Runtime/Transport/WebSocket/WsFrameCodec.cs");
            var tryReadFrame = frameCodecRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryReadFrame"))
                .ToArray();
            Assert.NotEmpty(tryReadFrame);
            foreach (var m in tryReadFrame)
            {
                Assert.DoesNotContain(
                    m.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                           && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                           && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                               string.Equals(s.ToString(), "2", StringComparison.Ordinal)
                               || string.Equals(s.ToString(), "4", StringComparison.Ordinal)
                               || string.Equals(s.ToString(), "8", StringComparison.Ordinal))));
            }
        }

        /// <summary>
        /// Verifies RED/GREEN mutation detection for split run_phase121_conformance implementation
        /// modules (overlay.py and missing/unlisted package sections) and qualified
        /// X509KeyStorageFlags.Exportable TLS regressions.
        /// </summary>
        [Fact]
        public void R6ConformanceSplitPackageAndQualifiedTlsExportableMutationsAreCaught()
        {
            var tempRepo = Path.Combine(Path.GetTempPath(), "r6mcr_mut_" + Guid.NewGuid().ToString("N"));
            try
            {
                var confDir = Path.Combine(tempRepo, "Scripts", "mcap", "conformance");
                var pkgDir = Path.Combine(confDir, "run_phase121_conformance");
                Directory.CreateDirectory(pkgDir);
                File.WriteAllText(Path.Combine(confDir, "run_phase121_conformance.py"), "from .run_phase121_conformance import *\n");
                File.WriteAllText(Path.Combine(pkgDir, "__init__.py"), "from . import overlay as _s0\nfrom . import cli as _s1\n");
                var overlayPath = Path.Combine(pkgDir, "overlay.py");
                const string cleanOverlay = "def apply_overlay():\n    return 'build/conformance/overlay'\n";
                File.WriteAllText(overlayPath, cleanOverlay);
                File.WriteAllText(Path.Combine(pkgDir, "cli.py"), "def main():\n    return 0\n");

                R6McrAssertConformanceScriptContracts(tempRepo);

                File.WriteAllText(
                    overlayPath,
                    "def apply_overlay():\n    return 'third-party/mcap/regression_checks/conformance/scripts/run-tests/runners/index.ts'\n");
                var litEx = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R6McrAssertConformanceScriptContracts(tempRepo));
                Assert.Contains("FORBIDDEN_CONFORMANCE_OVERLAY_LITERAL", litEx.Message, StringComparison.Ordinal);

                File.Delete(overlayPath);
                var missingEx = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R6McrAssertConformanceScriptContracts(tempRepo));
                Assert.Contains("MISSING_PKG_SECTION", missingEx.Message, StringComparison.Ordinal);
                File.WriteAllText(overlayPath, cleanOverlay);

                var extraPath = Path.Combine(pkgDir, "unlisted.py");
                File.WriteAllText(extraPath, "x = 1\n");
                var extraEx = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R6McrAssertConformanceScriptContracts(tempRepo));
                Assert.Contains("PKG_SECTION_MISMATCH", extraEx.Message, StringComparison.Ordinal);
                File.Delete(extraPath);

                R6McrAssertConformanceScriptContracts(tempRepo);
            }
            finally
            {
                if (Directory.Exists(tempRepo))
                    Directory.Delete(tempRepo, recursive: true);
            }

            foreach (var badTls in new[]
            {
                "class T { object f = X509KeyStorageFlags.Exportable; }",
                "class T { object f = X509KeyStorageFlags.DefaultKeySet | System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.Exportable; }",
                "class T { object f = global::System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.Exportable; }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R6McrAssertTlsOptionsNoExportableFlag(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badTls)));
            }
            R6McrAssertTlsOptionsNoExportableFlag(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                    "class T { object f = System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.DefaultKeySet; }"));
        }

        private static void R6McrAssertTlsOptionsNoExportableFlag(IEnumerable<CompilationUnitSyntax> tlsRoots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                tlsRoots,
                "Exportable",
                n => n is MemberAccessExpressionSyntax ma
                     && R6McrIsTypeReceiverNamed(ma.Expression, "X509KeyStorageFlags"));
        }

        private static bool R6McrIsTypeReceiverNamed(ExpressionSyntax expr, string typeSimpleName)
        {
            var terminal = expr switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };
            return string.Equals(terminal, typeSimpleName, StringComparison.Ordinal);
        }

        private static void R6McrAssertConformanceScriptContracts(string repoRoot)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "repo = pathlib.Path(sys.argv[1])\n"
                + "rel = 'Scripts/mcap/conformance/run_phase121_conformance.py'\n"
                + "p = repo / rel\n"
                + "if not p.is_file(): sys.exit('MISSING_PY_FILE:' + rel)\n"
                + "pkg = p.parent / p.stem\n"
                + "if not pkg.is_dir(): sys.exit('MISSING_PKG_DIR:' + rel)\n"
                + "init_py = pkg / '__init__.py'\n"
                + "if not init_py.is_file(): sys.exit('MISSING_PKG_INIT:' + rel)\n"
                + "init_tree = ast.parse(init_py.read_text(encoding='utf-8'), filename=str(init_py))\n"
                + "declared, seen = [], set()\n"
                + "for stmt in init_tree.body:\n"
                + "    if isinstance(stmt, ast.ImportFrom) and stmt.level == 1:\n"
                + "        if stmt.module:\n"
                + "            m = stmt.module.split('.')[0]\n"
                + "            if m != '__init__':\n"
                + "                if m in seen: sys.exit('DUPLICATE_PKG_SECTION:' + m)\n"
                + "                seen.add(m); declared.append(m)\n"
                + "        else:\n"
                + "            for al in stmt.names:\n"
                + "                if al.name == '*': sys.exit('STAR_PKG_SECTION')\n"
                + "                if al.name == '__init__': continue\n"
                + "                if al.name in seen: sys.exit('DUPLICATE_PKG_SECTION:' + al.name)\n"
                + "                seen.add(al.name); declared.append(al.name)\n"
                + "if not declared: sys.exit('EMPTY_PKG_SECTIONS')\n"
                + "files = [p, init_py]\n"
                + "declared_rel = set()\n"
                + "for name in declared:\n"
                + "    sec = pkg / (name + '.py')\n"
                + "    if not sec.is_file(): sys.exit('MISSING_PKG_SECTION:' + name)\n"
                + "    declared_rel.add(name + '.py')\n"
                + "    files.append(sec)\n"
                + "main_py = pkg / '__main__.py'\n"
                + "if main_py.is_file(): files.append(main_py)\n"
                + "actual_rel = {x.relative_to(pkg).as_posix() for x in pkg.rglob('*.py') if x.relative_to(pkg).as_posix() not in ('__init__.py', '__main__.py')}\n"
                + "if actual_rel != declared_rel: sys.exit('PKG_SECTION_MISMATCH')\n"
                + "forbidden = 'third-party/mcap/regression_checks/conformance/scripts/run-tests/runners/index.ts'\n"
                + "for f in files:\n"
                + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Constant) and isinstance(n.value, str) and forbidden in n.value:\n"
                + "            sys.exit('FORBIDDEN_CONFORMANCE_OVERLAY_LITERAL:' + f.name)\n";

            R6McrRunPythonScript(script, repoRoot);
        }

        private static void R6McrRunPythonScript(string script, string repoRoot)
        {
            string pythonExe = null;
            foreach (var candidate in OperatingSystem.IsWindows() ? new[] { "python", "python3" } : new[] { "python3", "python" })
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
                        if (p == null)
                            continue;
                        var pOut = p.StandardOutput.ReadToEndAsync();
                        var pErr = p.StandardError.ReadToEndAsync();
                        if (!p.WaitForExit(5000))
                        {
                            try { p.Kill(entireProcessTree: true); } catch { }
                            continue;
                        }
                        _ = pOut.GetAwaiter().GetResult();
                        _ = pErr.GetAwaiter().GetResult();
                        if (p.ExitCode == 0)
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
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for split-module AST check.");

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
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    Assert.Fail("Python split-module AST check timed out after 30000 ms.");
                }
                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Split Python conformance AST check failed: " + stderr + stdout);
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> R6McrParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }
    }
}
