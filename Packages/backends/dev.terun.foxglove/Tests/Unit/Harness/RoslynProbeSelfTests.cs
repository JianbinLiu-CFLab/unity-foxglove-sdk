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
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class RoslynProbeSelfTests
    {
        /// <summary>
        /// Verifies that Phase181 decomposed validator guards, fully-qualified static load/resolve guards,
        /// and Python os.system attribute-reference guards catch regressions while allowing clean code.
        /// </summary>
        [Fact]
        public void DecomposedValidatorQualifiedLoadAndPythonOsSystemContractsCatchMutations()
        {
            var cleanValidator = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "internal static partial class TerunGenerationModelValidator { private const string OkDiag = \"TERUN008\"; }",
                "Decomposed/TerunGenerationModelValidator/ValidationRules.cs");
            R2CrdAssertNoRetiredR2fuValidatorDiagnostics(cleanValidator);

            foreach (var retiredId in new[]
            {
                "CustomNativeBidirectionalContractDiagnosticId",
                "NativeSubscribeDiagnosticId",
                "NativeEncodingDiagnosticId",
                "NativeSourcePublishDiagnosticId",
            })
            {
                var badDecomposed = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                    "internal static partial class TerunGenerationModelValidator { private const string " + retiredId + " = \"TERUN999\"; }",
                    "Decomposed/TerunGenerationModelValidator/ValidationTopology.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R2CrdAssertNoRetiredR2fuValidatorDiagnostics(badDecomposed));
            }

            var cleanLoader = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class C { void Run() { var ok = 1; } }",
                "SyntheticCleanPhase181.cs");
            R2CrdAssertNoQualifiedStaticMember(cleanLoader, "Assembly", "Load");
            R2CrdAssertNoQualifiedStaticMember(cleanLoader, "NativeLibrary", "Load");
            R2CrdAssertNoQualifiedStaticMember(cleanLoader, "Client", "Resolve");
            R2CrdAssertNoQualifiedStaticMember(cleanLoader, "Ros2cs", "Init");

            foreach (var badCase in new[]
            {
                ("Assembly", "Load", "class C { void Run(string n) { Assembly.Load(n); } }"),
                ("Assembly", "Load", "class C { void Run(string n) { System.Reflection.Assembly.Load(n); } }"),
                ("Assembly", "Load", "class C { void Run(string n) { global::System.Reflection.Assembly.Load(n); } }"),
                ("Assembly", "Load", "using static System.Reflection.Assembly; class C { void Run(string n) { Load(n); } }"),
                ("NativeLibrary", "Load", "class C { void Run(string n) { System.Runtime.InteropServices.NativeLibrary.Load(n); } }"),
                ("Client", "Resolve", "class C { void Run() { UnityEditor.PackageManager.Client.Resolve(); } }"),
                ("Client", "Resolve", "class C { void Run() { global::UnityEditor.PackageManager.Client.Resolve(); } }"),
                ("Ros2cs", "Init", "class C { void Run() { global::ROS2.Ros2cs.Init(); } }"),
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badCase.Item3, "SyntheticBadQualifiedCall.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R2CrdAssertNoQualifiedStaticMember(roots, badCase.Item1, badCase.Item2));
            }

            var tempDir = Path.Combine(Path.GetTempPath(), "r2crd_py_guard_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var pyFile = Path.Combine(tempDir, "probe.py");
                File.WriteAllText(pyFile, "import subprocess\nsubprocess.run(['echo', 'ok'], shell=False)\n");
                R2CrdAssertPythonFilesNoShellTrueOrOsSystem(new[] { pyFile });

                foreach (var badPy in new[]
                {
                    "import os\nos.system('echo hi')\n",
                    "import os\nrunner = os.system\nrunner('echo hi')\n",
                    "from os import system\nsystem('echo hi')\n",
                    "import os\nfn = getattr(os, 'system')\nfn('echo hi')\n",
                    "import subprocess\nsubprocess.run('echo hi', shell=True)\n",
                })
                {
                    File.WriteAllText(pyFile, badPy);
                    Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                        R2CrdAssertPythonFilesNoShellTrueOrOsSystem(new[] { pyFile }));
                }
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        /// <summary>
        /// Verifies RED/GREEN mutation detection for FoxgloveCameraPublisherEditor partial files:
        /// restoring a Browse button in Paths.cs, deleting a required partial file, or adding an
        /// unlisted conditional-compiled partial file must fail closed.
        /// </summary>
        [Fact]
        public void CameraEditorPartialMutationsAreCaught()
        {
            var tempRepo = Path.Combine(Path.GetTempPath(), "r5ltc_cam_mut_" + Guid.NewGuid().ToString("N"));
            try
            {
                var pubDir = Path.Combine(tempRepo, "Packages", "backends", "dev.terun.foxglove", "Editor", "Publishers");
                Directory.CreateDirectory(pubDir);

                const string cleanMain = "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { } }\n#endif\n";
                const string cleanPaths = "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { void DrawPath() { UnityEngine.GUILayout.Button(\"...\"); } } }\n#endif\n";
                const string cleanSections = "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { } }\n#endif\n";
                const string cleanWindows = "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { } }\n#endif\n";

                File.WriteAllText(Path.Combine(pubDir, "FoxgloveCameraPublisherEditor.cs"), cleanMain);
                var pathsFile = Path.Combine(pubDir, "FoxgloveCameraPublisherEditor.Paths.cs");
                File.WriteAllText(pathsFile, cleanPaths);
                File.WriteAllText(Path.Combine(pubDir, "FoxgloveCameraPublisherEditor.Sections.cs"), cleanSections);
                var windowsFile = Path.Combine(pubDir, "FoxgloveCameraPublisherEditor.Windows.cs");
                File.WriteAllText(windowsFile, cleanWindows);

                R5LtcAssertCameraEditorContracts(R5LtcParseCameraEditorSources(tempRepo));

                File.WriteAllText(pathsFile, "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { void DrawPath() { GUILayout.Button(\"Browse\"); } } }\n#endif\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5LtcAssertCameraEditorContracts(R5LtcParseCameraEditorSources(tempRepo)));

                File.WriteAllText(pathsFile, "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { void DrawPath() { global::UnityEngine.GUILayout.Button(\"Browse\"); } } }\n#endif\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5LtcAssertCameraEditorContracts(R5LtcParseCameraEditorSources(tempRepo)));

                File.WriteAllText(pathsFile, cleanPaths);
                File.Delete(windowsFile);
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R5LtcParseCameraEditorSources(tempRepo));
                File.WriteAllText(windowsFile, cleanWindows);

                var unlistedFile = Path.Combine(pubDir, "FoxgloveCameraPublisherEditorExtra.cs");
                File.WriteAllText(unlistedFile, "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class FoxgloveCameraPublisherEditor { } }\n#endif\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R5LtcParseCameraEditorSources(tempRepo));
                File.Delete(unlistedFile);

                R5LtcAssertCameraEditorContracts(R5LtcParseCameraEditorSources(tempRepo));
            }
            finally
            {
                if (Directory.Exists(tempRepo))
                    Directory.Delete(tempRepo, recursive: true);
            }

            foreach (var badEncoding in new[]
            {
                "class P { object E => PublisherEffectiveEncoding.Ros2; }",
                "class P { object E => Unity.FoxgloveSDK.Components.PublisherEffectiveEncoding.Ros2; }",
                "class P { object E => global::Unity.FoxgloveSDK.Components.PublisherEffectiveEncoding.Ros2; }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5LtcAssertNoRos2EffectiveEncoding(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badEncoding)));
            }
            R5LtcAssertNoRos2EffectiveEncoding(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles("class P { object E => Unity.FoxgloveSDK.Components.PublisherEffectiveEncoding.Protobuf; }"));

            foreach (var badFrameCount in new[]
            {
                "class G { int F => Time.frameCount; }",
                "class G { int F => UnityEngine.Time.frameCount; }",
                "class G { int F => global::UnityEngine.Time.frameCount; }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5LtcAssertNoTimeFrameCount(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badFrameCount)));
            }
            R5LtcAssertNoTimeFrameCount(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles("class G { int F => 0; }"));
        }

        /// <summary>
        /// Verifies that EditorApplication.OpenProject and ThreadPool.QueueUserWorkItem guards catch
        /// simple, namespace-qualified, global::-qualified, and using-static forms.
        /// </summary>
        [Fact]
        public void QualifiedTypeReceiverContractsCatchMutations()
        {
            var clean = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class C { void Run() { var ok = 1; } }",
                "SyntheticCleanB4B2.cs");
            B4B2AssertNoEditorApplicationOpenProject(clean);
            B4B2AssertNoThreadPoolQueueUserWorkItem(clean);

            foreach (var badOpen in new[]
            {
                "class C { void Run() { EditorApplication.OpenProject(\"p\"); } }",
                "class C { void Run() { UnityEditor.EditorApplication.OpenProject(\"p\"); } }",
                "class C { void Run() { global::UnityEditor.EditorApplication.OpenProject(\"p\"); } }",
                "using static UnityEditor.EditorApplication; class C { void Run() { OpenProject(\"p\"); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badOpen, "SyntheticBadOpenProject.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B4B2AssertNoEditorApplicationOpenProject(roots));
            }

            foreach (var badQueue in new[]
            {
                "class C { void Run() { ThreadPool.QueueUserWorkItem(_ => {}); } }",
                "class C { void Run() { System.Threading.ThreadPool.QueueUserWorkItem(_ => {}); } }",
                "class C { void Run() { global::System.Threading.ThreadPool.QueueUserWorkItem(_ => {}); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badQueue, "SyntheticBadQueue.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B4B2AssertNoThreadPoolQueueUserWorkItem(roots));
            }
        }

        private static void R2CrdAssertNoRetiredR2fuValidatorDiagnostics(IReadOnlyList<CompilationUnitSyntax> validatorRoots)
        {
            foreach (var retiredId in new[]
            {
                "CustomNativeBidirectionalContractDiagnosticId",
                "NativeSubscribeDiagnosticId",
                "NativeEncodingDiagnosticId",
                "NativeSourcePublishDiagnosticId",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(validatorRoots, retiredId);
                R2CrdAssertNoTokenOrLiteral(validatorRoots, retiredId, StringComparison.Ordinal);
            }
        }

        private static void R2CrdAssertNoQualifiedStaticMember(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string simpleTypeName,
            string memberName)
        {
            foreach (var root in roots)
            {
                var staticUsing = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .FirstOrDefault(u => u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
                                         && R2CrdIsTypeReceiver(u.Name, simpleTypeName));
                Assert.Null(staticUsing);
            }

            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, memberName,
                node => node is MemberAccessExpressionSyntax ma
                        && R2CrdIsTypeReceiver(ma.Expression, simpleTypeName));
        }

        private static bool R2CrdIsTypeReceiver(ExpressionSyntax expr, string simpleTypeName)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            string terminal = null;
            if (expr is IdentifierNameSyntax id)
                terminal = id.Identifier.ValueText;
            else if (expr is GenericNameSyntax gen)
                terminal = gen.Identifier.ValueText;
            else if (expr is MemberAccessExpressionSyntax ma)
                terminal = ma.Name.Identifier.ValueText;
            else if (expr is AliasQualifiedNameSyntax aq)
                terminal = aq.Name.Identifier.ValueText;
            else if (expr is QualifiedNameSyntax qn)
                terminal = qn.Right.Identifier.ValueText;

            return string.Equals(terminal, simpleTypeName, StringComparison.Ordinal);
        }

        private static void R2CrdAssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static void R2CrdAssertPythonFilesNoShellTrueOrOsSystem(IReadOnlyList<string> paths)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "for fp in sys.argv[1:]:\n"
                + "    tree = ast.parse(pathlib.Path(fp).read_text(encoding='utf-8'), filename=fp)\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Attribute) and isinstance(n.value, ast.Name) and n.value.id == 'os' and n.attr == 'system':\n"
                + "            sys.exit('FORBIDDEN_OS_SYSTEM_ATTR:' + fp)\n"
                + "        if isinstance(n, ast.ImportFrom) and n.module == 'os' and any(a.name == 'system' for a in n.names):\n"
                + "            sys.exit('FORBIDDEN_OS_SYSTEM_IMPORT:' + fp)\n"
                + "        if isinstance(n, ast.Call):\n"
                + "            if isinstance(n.func, ast.Name) and n.func.id == 'getattr' and len(n.args) >= 2:\n"
                + "                if isinstance(n.args[0], ast.Name) and n.args[0].id == 'os' and isinstance(n.args[1], ast.Constant) and n.args[1].value == 'system':\n"
                + "                    sys.exit('FORBIDDEN_OS_SYSTEM_GETATTR:' + fp)\n"
                + "            for kw in n.keywords:\n"
                + "                if kw.arg == 'shell' and isinstance(kw.value, ast.Constant) and kw.value.value is True:\n"
                + "                    sys.exit('FORBIDDEN_SHELL_TRUE:' + fp)\n";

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
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for AST probe.");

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
            foreach (var p in paths)
                psi.ArgumentList.Add(p);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "Python AST safety probe timed out.");
                Assert.True(proc.ExitCode == 0, "Python script violated shell=True/os.system AST guard: " + stderr + stdout);
            }
        }

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private static readonly string[] R5LtcExpectedCameraEditorFiles =
        {
            "FoxgloveCameraPublisherEditor.cs",
            "FoxgloveCameraPublisherEditor.Paths.cs",
            "FoxgloveCameraPublisherEditor.Sections.cs",
            "FoxgloveCameraPublisherEditor.Windows.cs",
        };

        private static IReadOnlyList<CompilationUnitSyntax> R5LtcParseCameraEditorSources(string repoRoot)
        {
            var pubDir = Path.Combine(repoRoot, "Packages", "backends", "dev.terun.foxglove", "Editor", "Publishers");
            Assert.True(Directory.Exists(pubDir), "Missing Camera Publisher editor directory: " + pubDir);

            var expectedRelSet = new HashSet<string>(
                R5LtcExpectedCameraEditorFiles.Select(name => CoreRoot + "/Editor/Publishers/" + name),
                StringComparer.OrdinalIgnoreCase);
            var roots = new List<CompilationUnitSyntax>();
            foreach (var fileName in R5LtcExpectedCameraEditorFiles)
            {
                var fullPath = Path.Combine(pubDir, fileName);
                Assert.True(File.Exists(fullPath), "Missing expected Camera Editor partial file: " + fileName);
                var rel = CoreRoot + "/Editor/Publishers/" + fileName;
                roots.AddRange(RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(repoRoot, rel));
            }

            foreach (var otherFull in Directory.GetFiles(pubDir, "*.cs", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(repoRoot, otherFull).Replace('\\', '/');
                if (expectedRelSet.Contains(rel))
                    continue;
                var otherRoots = RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(repoRoot, rel);
                foreach (var otherRoot in otherRoots)
                {
                    Assert.DoesNotContain(
                        otherRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                        c => string.Equals(c.Identifier.ValueText, "FoxgloveCameraPublisherEditor", StringComparison.Ordinal));
                }
            }

            return roots;
        }

        private static void R5LtcAssertCameraEditorContracts(IEnumerable<CompilationUnitSyntax> camEditorRoots)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                camEditorRoots,
                "PropertyField",
                inv => inv.ArgumentList.Arguments.Count > 0
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "outputMode", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                camEditorRoots,
                "Button",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R5LtcIsTypeReceiverNamed(ma.Expression, "GUILayout")
                       && inv.ArgumentList.Arguments.Count > 0
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && string.Equals(lit.Token.ValueText, "Browse", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                camEditorRoots,
                "RevealInFinder",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R5LtcIsTypeReceiverNamed(ma.Expression, "EditorUtility")
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "dir", StringComparison.Ordinal));
            R5LtcAssertNoTokenOrLiteral(camEditorRoots, "Bridge Topic Override", StringComparison.Ordinal);
        }

        private static void R5LtcAssertNoRos2EffectiveEncoding(IEnumerable<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                roots,
                "Ros2",
                n => n is MemberAccessExpressionSyntax ma
                     && R5LtcIsTypeReceiverNamed(ma.Expression, "PublisherEffectiveEncoding"));
        }

        private static void R5LtcAssertNoTimeFrameCount(IEnumerable<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                roots,
                "frameCount",
                n => n is MemberAccessExpressionSyntax ma
                     && R5LtcIsTypeReceiverNamed(ma.Expression, "Time"));
        }

        private static bool R5LtcIsTypeReceiverNamed(ExpressionSyntax expr, string typeSimpleName)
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

        private static void R5LtcAssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static void B4B2AssertNoEditorApplicationOpenProject(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                var staticUsing = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .FirstOrDefault(u => u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
                                         && B4B2IsTypeReceiver(u.Name, "EditorApplication"));
                Assert.Null(staticUsing);
            }

            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "OpenProject",
                node => node is MemberAccessExpressionSyntax ma
                        && B4B2IsTypeReceiver(ma.Expression, "EditorApplication"));
        }

        private static void B4B2AssertNoThreadPoolQueueUserWorkItem(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "QueueUserWorkItem",
                node => node is MemberAccessExpressionSyntax ma
                        && B4B2IsTypeReceiver(ma.Expression, "ThreadPool"));
        }

        private static bool B4B2IsTypeReceiver(ExpressionSyntax expr, string simpleTypeName)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            string terminal = null;
            if (expr is IdentifierNameSyntax id)
                terminal = id.Identifier.ValueText;
            else if (expr is GenericNameSyntax gen)
                terminal = gen.Identifier.ValueText;
            else if (expr is MemberAccessExpressionSyntax ma)
                terminal = ma.Name.Identifier.ValueText;
            else if (expr is AliasQualifiedNameSyntax aq)
                terminal = aq.Name.Identifier.ValueText;
            else if (expr is QualifiedNameSyntax qn)
                terminal = qn.Right.Identifier.ValueText;

            return string.Equals(terminal, simpleTypeName, StringComparison.Ordinal);
        }
    }
}
