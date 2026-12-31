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
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class DemoSceneSampleContractsTests
    {
        /// <summary>
        /// Verifies Phase130 MarkerArray smoke script, Python acceptance helper, README/evidence docs,
        /// and validation registry wiring.
        /// </summary>
        [Fact]
        public void MarkerArrayScriptDocsAndRegistryContractsHold()
        {
            var smokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                OptionalPackage + "/Samples~/RViz2 MarkerArray Acceptance/Rviz2MarkerArraySample.cs");
            foreach (var root in smokeRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                    l => string.Equals(l.Token.ValueText, "/clock", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<GenericNameSyntax>(),
                    g => string.Equals(g.Identifier.ValueText, "CreatePublisher", StringComparison.Ordinal)
                         && g.TypeArgumentList.Arguments.Any(a => a.ToString().StartsWith("sensor_msgs.msg", StringComparison.Ordinal)));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CastExpressionSyntax>(),
                    c => string.Equals(c.Type.ToString(), "uint", StringComparison.Ordinal)
                         && string.Equals(c.Expression.ToString(), "sec", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(smokeRoots, "QualityOfServiceProfile");
            R1P130AssertNoTokenOrLiteral(smokeRoots, "QualityOfServiceProfile", StringComparison.Ordinal);

            var acceptModules = R1P130InspectPythonScriptOrPackage("Scripts/smoke/ros2/phase130_markerarray_acceptance.py");
            Assert.NotEmpty(acceptModules);
            R1P130AssertPhase130PythonHelperAvoidsForcedSubnetAndRos2RunRviz2(
                "Scripts/smoke/ros2/phase130_markerarray_acceptance.py");

            var optionalReadme = MarkdownContractDocument.LoadRepositoryFile(OptionalPackage + "/README.md");
            var optionalLines = R1P130AllDocLines(optionalReadme);
            foreach (var token in new[] { "RViz2 MarkerArray Acceptance", "/markers", "visualization_msgs/msg/MarkerArray" })
                Assert.Contains(optionalLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);

            var sampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                OptionalPackage + "/Samples~/RViz2 MarkerArray Acceptance/README.md");
            var sampleLines = R1P130AllDocLines(sampleReadme);
            foreach (var token in new[]
            {
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "ROS_AUTOMATIC_DISCOVERY_RANGE",
                "ros2-script.py",
                "/markers",
                "/tf",
                "frame_id = map",
                "FNV-1a",
                "DELETE",
                "DELETEALL",
            })
            {
                Assert.Contains(sampleLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }
            foreach (var tokenIgnoreCase in new[] { "external ROS2 For Unity", "lifetime is zero", "leave RViz2 clean" })
                Assert.Contains(sampleLines, l => l.IndexOf(tokenIgnoreCase, StringComparison.OrdinalIgnoreCase) >= 0);

            Assert.DoesNotContain(sampleLines, l => l.StartsWith("ros2 topic", StringComparison.Ordinal));

            var scriptsReadmeLines = R1P130AllDocLines(MarkdownContractDocument.LoadRepositoryFile("Scripts/README.md"));
            foreach (var token in new[]
            {
                "python Scripts\\smoke\\ros2\\phase130_markerarray_acceptance.py",
                "--ros2-root ros2-windows\\ros2_jazzy",
                "--rviz-config",
            })
            {
                Assert.Contains(scriptsReadmeLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var evidenceDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Scripts/smoke/ros2/evidence_templates/rviz2_markerarray_evidence_template.md");
            var evidenceLines = R1P130AllDocLines(evidenceDoc);
            foreach (var tokenIgnoreCase in new[]
            {
                "OS", "Unity version", "ROS2 distro", "RMW implementation", "runtime root",
                "topic info -v /markers", "topic info -v /tf", "/markers echo", "/tf echo",
                "RViz2 MarkerArray observation", "screenshot", "verdict",
            })
            {
                Assert.Contains(evidenceLines, l => l.IndexOf(tokenIgnoreCase, StringComparison.OrdinalIgnoreCase) >= 0);
            }
        }

        [Fact]
        public void R2fuAdapterSampleContracts()
        {
            var sampleSymbols = new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN", "UNITY_STANDALONE_WIN" };
            var smoke = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 For Unity External Adapter/Ros2ForUnityStringPublishSample.cs", sampleSymbols);
            var maxField = Assert.Single(smoke.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MaxDirectReceived"));
            Assert.Equal("32", maxField.Declaration.Variables.Single().Initializer?.Value.ToString());
            var queueDirect = GetMethod(smoke, "QueueDirectStringReceived");
            var boundWhile = Assert.Single(queueDirect.DescendantNodes().OfType<WhileStatementSyntax>(),
                w => w.Condition.ToString() == "_directReceived.Count >= MaxDirectReceived");
            AssertInvokedMethod(boundWhile.Statement, "Dequeue", receiver: "_directReceived");
            var enqueueCall = queueDirect.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_directReceived.Enqueue"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "message.Data");
            Assert.True(boundWhile.Span.End < enqueueCall.SpanStart);

            var onEnable = GetMethod(smoke, "OnEnable");
            AssertAssignment(onEnable, "_directInitializationFailed", "false");
            AssertFieldExists(smoke, "_ownsDirectRos2Unity");
            AssertAssignment(smoke, "_ownsDirectRos2Unity", "true");
            Assert.Contains(smoke.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "Destroy") && i.ArgumentList.Arguments.Single().ToString() == "_directRos2Unity");
            AssertAssignment(smoke, "_directRos2Unity", "null");
            AssertInvokedMethod(GetMethod(smoke, "OnDestroy"), "OnDisable");
            AssertInvokedMethod(GetMethod(smoke, "OnDisable"), "TryDisposeAdapter");
            AssertInvokedMethod(GetMethod(smoke, "TryDisposeAdapter"), "DisposeDirectEndpoints");
            Assert.NotNull(GetMethod(smoke, "TryEnsureDirectEndpoints"));
            AssertHasStringLiteralContaining(smoke, "Direct ROS2 For Unity endpoint setup failed");
            Assert.Contains(smoke.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "NormalizeName")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "_nodeName", "NodeName" }));
            Assert.NotNull(GetMethod(smoke, "NormalizeName"));
            AssertFieldExists(smoke, "_droppedDirectReceivedCount");
            Assert.Contains(smoke.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "dropped" && a.Right.ToString() == "_droppedDirectReceivedCount");
            Assert.Contains(smoke.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogWarning"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.DescendantNodes().OfType<IdentifierNameSyntax>()
                        .Any(id => id.Identifier.ValueText == "dropped")
                    && i.ArgumentList.Arguments[0].Expression.DescendantNodes().OfType<LiteralExpressionSyntax>()
                        .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                            && l.Token.ValueText.Contains("queued direct string message", StringComparison.Ordinal)));

            var context = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 For Unity External Adapter/Ros2ForUnityExternalContext.cs", sampleSymbols);
            var isAvail = Assert.Single(context.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "IsAvailable");
            Assert.Contains(isAvail.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.Left.ToString() == "_ros2Unity" && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            AssertInvokedMethod(isAvail, "Ok", receiver: "_ros2Unity");
            AssertNoInvokedMethod(isAvail, "TryEnsureReady");
            AssertNoInvokedMethod(isAvail, "AddComponent");
            var tryEnsureReady = GetMethod(context, "TryEnsureReady");
            Assert.True(tryEnsureReady.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Equal("bool", tryEnsureReady.ReturnType.ToString());
            AssertInvokedMethod(GetMethod(smoke, "Update"), "TryEnsureReady", receiver: "_context");
            Assert.Contains(context.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "_initializationFailed"
                     && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                         .Any(r => r.Expression?.ToString() == "Unity2FoxgloveRos2Status.Error"));
            Assert.Contains(context.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_nodes.RemoveAll"
                     && i.ArgumentList.Arguments.Single().ToString().Contains("node.IsDisposed", StringComparison.Ordinal));
            var adapterNode = Assert.Single(context.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "ExternalRos2ForUnityNode");
            var adapterCreatePub = GetMethod(adapterNode, "CreatePublisher");
            var adapterCreateSub = GetMethod(adapterNode, "CreateSubscription");
            AssertLocalInitializedByCall(adapterCreatePub, "normalizedTopic", "NormalizeTopic", "topic");
            AssertLocalInitializedByCall(adapterCreateSub, "normalizedTopic", "NormalizeTopic", "topic");
            Assert.Contains(adapterCreatePub.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_ros2Node.CreatePublisher<std_msgs.msg.String>"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "normalizedTopic");
            Assert.Contains(adapterCreateSub.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_ros2Node.CreateSubscription<std_msgs.msg.String>"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "normalizedTopic");
            Assert.Contains(context.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "StringPublisher"
                      && oc.ArgumentList?.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "_ros2Node", "normalizedTopic", "publisher" }) == true);
            AssertFieldExists(context, "_warnedDroppedCallbacks");
            Assert.Contains(context.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "dropped" && v.Initializer?.Value.ToString() == "DroppedCallbacks");
            Assert.Contains(context.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogWarning"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.DescendantNodes().OfType<IdentifierNameSyntax>()
                        .Any(id => id.Identifier.ValueText == "dropped")
                    && i.ArgumentList.Arguments[0].Expression.DescendantNodes().OfType<LiteralExpressionSyntax>()
                        .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                            && l.Token.ValueText.Contains("queued string callback", StringComparison.Ordinal)));

            var p128 = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Samples~/RViz2 Standard Visualization Acceptance/Rviz2TfLaserScanSample.cs", sampleSymbols);
            var postReady = GetMethod(p128, "TryEnsurePostReadySetup");
            AssertInvokedMethod(postReady, "EnsureExecutorStarted");
            AssertInvokedMethod(postReady, "EnsureEndpoints");
            AssertHasStringLiteralContaining(postReady, "ROS2 For Unity endpoint setup failed");
            AssertAssignment(postReady, "_postReadyInitializationBlocked", "true");
            AssertHasStringLiteralContaining(p128, "StartExecutor reflection hook was not found");
            AssertHasStringLiteralContaining(p128, "dev.terun.ros2.runtime.");
            AssertHasStringLiteralContaining(p128, "/runtime/ros2forunity");
            Assert.DoesNotContain(p128.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains("runtime.jazzy.win64/runtime/ros2forunity", StringComparison.Ordinal));
            AssertInvokedMethod(GetMethod(p128, "OnEnable"), "Acquire", receiver: "RunInBackgroundLease");
            AssertInvokedMethod(GetMethod(p128, "OnDisable"), "Release", receiver: "_runInBackgroundLease");
        }

        private const string OptionalPackage = "Packages/ros2/dev.terun.ros2.native";

        private static void R1P130AssertNoTokenOrLiteral(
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

        private static IReadOnlyList<string> R1P130AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static IReadOnlyList<PythonModuleAstSummary> R1P130InspectPythonScriptOrPackage(string facadeRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFull = RoslynNegativeContractAssert.ResolveRepositoryFile(facadeRelativePath);
            var results = new List<PythonModuleAstSummary>
            {
                StructuredConfigContract.InspectPythonModule(facadeRelativePath),
            };
            var dir = Path.GetDirectoryName(facadeFull);
            var stem = Path.GetFileNameWithoutExtension(facadeFull);
            var pkgDir = Path.Combine(dir, stem);
            if (Directory.Exists(pkgDir))
            {
                foreach (var child in Directory.GetFiles(pkgDir, "*.py", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, child).Replace('\\', '/');
                    results.Add(StructuredConfigContract.InspectPythonModule(rel));
                }
            }
            return results;
        }

        private static void R1P130AssertPhase130PythonHelperAvoidsForcedSubnetAndRos2RunRviz2(string relativeScriptPath)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "tree = ast.parse(pathlib.Path(sys.argv[1]).read_text(encoding='utf-8'), filename=sys.argv[1])\n"
                + "consts = {}\n"
                + "for n in tree.body:\n"
                + "    if isinstance(n, ast.Assign) and isinstance(n.value, ast.Constant) and isinstance(n.value.value, str):\n"
                + "        for t in n.targets:\n"
                + "            if isinstance(t, ast.Name): consts[t.id] = n.value.value\n"
                + "def resolve_str(node):\n"
                + "    if isinstance(node, ast.Constant) and isinstance(node.value, str): return node.value\n"
                + "    if isinstance(node, ast.Name): return consts.get(node.id)\n"
                + "    return None\n"
                + "for n in ast.walk(tree):\n"
                + "    if isinstance(n, (ast.List, ast.Tuple)):\n"
                + "        vals = [resolve_str(e) for e in n.elts]\n"
                + "        for i in range(len(vals) - 1):\n"
                + "            if vals[i] == 'run' and vals[i + 1] == 'rviz2':\n"
                + "                sys.exit('FORBIDDEN_ROS2_RUN_RVIZ2')\n"
                + "    elif isinstance(n, ast.Call):\n"
                + "        vals = [resolve_str(a) for a in n.args]\n"
                + "        for i in range(len(vals) - 1):\n"
                + "            if vals[i] == 'run' and vals[i + 1] == 'rviz2':\n"
                + "                sys.exit('FORBIDDEN_ROS2_RUN_RVIZ2')\n"
                + "        if isinstance(n.func, ast.Attribute) and n.func.attr in ('setdefault', 'update'):\n"
                + "            if len(n.args) >= 2 and resolve_str(n.args[0]) == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and resolve_str(n.args[1]) == 'SUBNET':\n"
                + "                sys.exit('FORBIDDEN_FORCED_SUBNET')\n"
                + "            for kw in n.keywords:\n"
                + "                if kw.arg == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and resolve_str(kw.value) == 'SUBNET':\n"
                + "                    sys.exit('FORBIDDEN_FORCED_SUBNET')\n"
                + "    elif isinstance(n, ast.Assign):\n"
                + "        if resolve_str(n.value) == 'SUBNET':\n"
                + "            for t in n.targets:\n"
                + "                if isinstance(t, ast.Subscript) and resolve_str(t.slice) == 'ROS_AUTOMATIC_DISCOVERY_RANGE':\n"
                + "                    sys.exit('FORBIDDEN_FORCED_SUBNET')\n"
                + "    elif isinstance(n, ast.Dict):\n"
                + "        for k, v in zip(n.keys, n.values):\n"
                + "            if resolve_str(k) == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and resolve_str(v) == 'SUBNET':\n"
                + "                sys.exit('FORBIDDEN_FORCED_SUBNET')\n";

            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativeScriptPath);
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
            psi.ArgumentList.Add(fullPath);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "Python AST probe timed out.");
                Assert.True(proc.ExitCode == 0, "Phase130 acceptance helper violated AST guard: " + stderr + stdout);
            }
        }

        private static string RepoFullPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] symbols)
        {
            var fullPath = RepoFullPath(relativePath);
            Assert.True(File.Exists(fullPath), "Missing C# file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static void AssertFieldExists(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertLocalInitializedByCall(SyntaxNode root, string name, string callName, string singleArg = null)
            => Assert.Contains(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == name
                     && v.Initializer?.Value is InvocationExpressionSyntax inv
                     && IsInvokedMethodName(inv.Expression, callName)
                     && (singleArg == null
                         || (inv.ArgumentList.Arguments.Count == 1
                             && inv.ArgumentList.Arguments[0].Expression.ToString() == singleArg)));

        private static void AssertAssignment(SyntaxNode root, string left, string right)
            => Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == left && a.Right.ToString() == right);

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName));

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };
    }
}
