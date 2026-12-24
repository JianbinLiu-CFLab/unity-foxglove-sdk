// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, YAML, and isolated Python AST contracts for transport, bridge, and time source guards.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for TransportStats metadata, camera topic aliasing,
    /// R2FU message builders, ROS2 Bridge frame creation/publishing, scalable time source
    /// locking, worker diagnostics scratch arrays, emitter signatures, and runtime validators.
    /// </summary>
    [Trait("Domain", "Review")]
    [Trait("Domain", "Harness")]
    public sealed class TransportBridgeAndTimeSourceContractsTests
    {
        /// <summary>
        /// Verifies TransportStats.cs.meta importer fields, camera compressed-topic alias doc/body,
        /// R2FU PointCloud2 field caching, IMU allocation comment, Ros2BridgeFrame validation bypass
        /// for pre-validated callers, provider Publish wiring, and R2FU guard sentinel literals.
        /// </summary>
        [Fact]
        public void TransportStatsMetaCameraAliasAndR2fuBuildersContractsHold()
        {
            var metaLines = File.ReadAllLines(ResolveFile(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/Common/TransportStats.cs.meta"));
            Assert.Contains("guid: ff999633f6d940a38ffcfbb1cd78dd9b", metaLines);
            Assert.Contains("MonoImporter:", metaLines);
            Assert.Contains("serializedVersion: 2", metaLines.Select(l => l.Trim()));

            var resolver = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraSensorProfileResolver.cs");
            var resolveImage = FindMethod(resolver, "ResolveImageTopic");
            var docText = string.Concat(resolveImage.GetLeadingTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToFullString()));
            Assert.Contains("Resolves the compressed image topic", docText, StringComparison.Ordinal);
            Assert.Contains("Use <see cref=\"ResolveRawImageTopic\"/>", docText, StringComparison.Ordinal);
            Assert.NotNull(resolveImage.ExpressionBody);
            Assert.True(SyntaxFactory.AreEquivalent(
                resolveImage.ExpressionBody.Expression,
                SyntaxFactory.ParseExpression("ResolveCompressedImageTopic(sensorUnitProfile, fallbackTopic)")));

            var pcBuilder = ParseTree(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPointCloud2MessageBuilder.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var cachedField = pcBuilder.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "s_cachedFields");
            var cachedDecl = Assert.IsType<FieldDeclarationSyntax>(cachedField.Parent.Parent);
            Assert.Equal("sensor_msgs.msg.PointField[]", cachedDecl.Declaration.Type.ToString());
            Assert.Contains(cachedDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(cachedDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            var createFields = FindMethod(pcBuilder, "CreateFields");
            Assert.Contains(createFields.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "FieldsMatch"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "s_cachedFields"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "packedFields"
                    && s.Statement is ReturnStatementSyntax ret
                    && ret.Expression?.ToString() == "s_cachedFields");
            Assert.Contains(createFields.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "s_cachedFields"
                    && a.Right.ToString() == "fields");
            var fieldsMatch = FindMethod(pcBuilder, "FieldsMatch");
            Assert.Contains(fieldsMatch.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "string.Equals"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "cached.Name"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "field.Name"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "StringComparison.Ordinal");

            var imuBuilder = ParseTree(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuMessageBuilder.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var imuComments = string.Join(" ", imuBuilder.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));
            Assert.Contains("allocation-visible until publisher copy/retain semantics are proven", imuComments, StringComparison.Ordinal);

            var bridgeFrame = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeFrame.cs");
            var createValidated = FindMethod(bridgeFrame, "CreateValidated");
            Assert.Contains(createValidated.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(createValidated.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("Ros2BridgeFrame", createValidated.ReturnType.ToString());
            Assert.Contains(createValidated.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "validateSchema"
                    && a.Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(bridgeFrame.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .SelectMany(c => c.DescendantNodes().OfType<IfStatementSyntax>()),
                s => s.Condition is BinaryExpressionSyntax bin
                    && bin.IsKind(SyntaxKind.LogicalAndExpression)
                    && bin.Left.ToString() == "validateSchema"
                    && bin.Right is PrefixUnaryExpressionSyntax unary
                    && unary.Operand is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "FoxgloveRos2MsgSchemaCatalog.TryGet");

            var session = ParseTree(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Decomposed/Ros2BridgeTransportProvider/Session.cs",
                "UNITY_5_3_OR_NEWER");
            var publish = FindMethod(session, "Publish");
            Assert.Equal("FoxRunTransportPublishResult", publish.ReturnType.ToString());
            Assert.Contains(publish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "runtime.PreparePublisher");
            Assert.Contains(publish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ros2BridgeFrame.CreateOwned");
            Assert.Contains(publish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "runtime.TryEnqueue"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "frame"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "reason");

            var guardHelper = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/R2fuGuardHelperOptimizationTests.cs");
            var guardLiterals = GatherStringLiterals(guardHelper);
            Assert.Contains("README.md", guardLiterals);
            Assert.Contains("Unity2Foxglove", guardLiterals);
            Assert.Contains("Packages", guardLiterals);
        }

        /// <summary>
        /// Verifies Jazzy scalable time-source locking, PointCloud worker diagnostic scratch reuse,
        /// RemoteGatewayPackageShapeTests assertions, TriggerEmitter read-only list parameters,
        /// FoxgloveStatusSmoke disable cleanup, and runtime package validator call sites.
        /// </summary>
        [Fact]
        public void TimeSourceDiagnosticsEmitterAndValidatorsContractsHold()
        {
            var jazzyTime = ParseTree(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs");
            VerifyPrivateReadOnlyObjectField(jazzyTime, "mutex");
            VerifyPrivateReadOnlyObjectField(jazzyTime, "clockMutex");
            Assert.Contains(jazzyTime.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables),
                v => v.Identifier.ValueText == "timeScaleChangeLogged"
                    && Assert.IsType<FieldDeclarationSyntax>(v.Parent.Parent).Declaration.Type.ToString() == "bool"
                    && Assert.IsType<FieldDeclarationSyntax>(v.Parent.Parent).Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Contains(jazzyTime.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("Thread.CurrentThread.ManagedThreadId")));
            var lockExprs = jazzyTime.DescendantNodes().OfType<LockStatementSyntax>()
                .Select(l => l.Expression.ToString())
                .ToArray();
            Assert.Contains("mutex", lockExprs);
            Assert.Contains("clockMutex", lockExprs);

            var pcDiag = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Diagnostics.cs");
            var scratchField = pcDiag.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "_packedPointCloudWorkerTimingArgs");
            var scratchDecl = Assert.IsType<FieldDeclarationSyntax>(scratchField.Parent.Parent);
            Assert.Equal("object[]", scratchDecl.Declaration.Type.ToString());
            Assert.Contains(scratchDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(scratchDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.NotNull(scratchField.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                scratchField.Initializer.Value,
                SyntaxFactory.ParseExpression("new object[24]")));
            var logTiming = FindMethod(pcDiag, "LogPackedPointCloudWorkerTiming");
            Assert.Contains(logTiming.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "args"
                    && v.Initializer?.Value.ToString() == "_packedPointCloudWorkerTimingArgs");

            var rgShape = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Unit/Architecture/RemoteGatewayPackageShapeTests.cs");
            Assert.Contains(rgShape.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Assert.Matches"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText == "^[0-9a-f]{64}$");
            var findRepoRoot = FindMethod(rgShape, "FindRepoRoot");
            Assert.Contains(findRepoRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Exists"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax combine
                    && combine.Expression.ToString() == "Path.Combine"
                    && combine.ArgumentList.Arguments.Count == 4
                    && combine.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax p1
                    && p1.Token.ValueText == "Packages"
                    && combine.ArgumentList.Arguments[2].Expression is LiteralExpressionSyntax p2
                    && p2.Token.ValueText == "dev.unity2foxglove.sdk"
                    && combine.ArgumentList.Arguments[3].Expression is LiteralExpressionSyntax p3
                    && p3.Token.ValueText == "package.json");

            var emitter = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/TriggerEmitter.cs");
            var emitApply = FindMethod(emitter, "EmitApplyMethods");
            var parms = emitApply.ParameterList.Parameters
                .Select(p => (Type: p.Type?.ToString(), Name: p.Identifier.ValueText))
                .ToArray();
            Assert.Contains(("IReadOnlyList<ApplyMember>", "applyMembers"), parms);
            Assert.Contains(("IReadOnlyList<FoxgloveSourceEmitter.TopicMember>", "legacyWebSocketInputMembers"), parms);
            Assert.Contains(("IReadOnlyList<FoxgloveSourceEmitter.TopicMember>", "transactionalInputMembers"), parms);

            var smoke = ParseTree("Unity2Foxglove/Assets/Scripts/ManualAcceptance/FoxgloveStatusSmoke.cs");
            var onDisable = FindMethod(smoke, "OnDisable");
            Assert.Contains(onDisable.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "StopAutoClearRoutine" && i.ArgumentList.Arguments.Count == 0);
            var stopRoutine = FindMethod(smoke, "StopAutoClearRoutine");
            Assert.Contains(stopRoutine.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "autoClearRoutine"
                    && a.Right.IsKind(SyntaxKind.NullLiteralExpression));

            const string pyProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

def parse(rel):
    return ast.parse((repo / rel).read_text(encoding='utf-8'))

def is_call(node, name):
    return isinstance(node, ast.Call) and ast.unparse(node.func) == name

def const_str(node):
    return node.value if isinstance(node, ast.Constant) and isinstance(node.value, str) else None

lv = parse('Scripts/ros2forunity/windows/lyrical/validate_r2fu_runtime_package/implementation_lyrical.py')
assert any(
    is_call(n, 'check_ros2cs_metadata_descriptions')
    and len(n.args) == 1 and isinstance(n.args[0], ast.Name) and n.args[0].id == 'results'
    for n in ast.walk(lv)
)

lb = parse('Scripts/ros2forunity/windows/lyrical/Decomposed/build_r2fu_runtime_package/04_build_pipeline.py')
assert any(
    is_call(n, 'validate_ros2cs_metadata_descriptions')
    and len(n.args) == 1 and ast.unparse(n.args[0]) == 'paths.package'
    for n in ast.walk(lb)
)

jv = parse('Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks_runtime.py')
labels = {
    const_str(n.args[1])
    for n in ast.walk(jv)
    if is_call(n, 'add') and len(n.args) >= 2 and isinstance(n.args[0], ast.Name) and n.args[0].id == 'results'
}
assert 'ROS2ScalableTimeSource locks Unity time snapshot state' in labels
assert 'ROS2ScalableTimeSource locks lazy ROS clock creation' in labels
print('OK')
";
            var repoRoot = Path.GetDirectoryName(ResolveFile("README.md"));
            var (exitCode, stdout, stderr) = RunPythonProbe(pyProbe, repoRoot);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"Runtime validator Python AST probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");
        }

        private static void VerifyPrivateReadOnlyObjectField(SyntaxNode root, string name)
        {
            var variable = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == name);
            var decl = Assert.IsType<FieldDeclarationSyntax>(variable.Parent.Parent);
            Assert.Equal("object", decl.Declaration.Type.ToString());
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.NotNull(variable.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                variable.Initializer.Value,
                SyntaxFactory.ParseExpression("new object()")));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static string[] GatherStringLiterals(SyntaxNode root)
        {
            return root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(text, options).GetCompilationUnitRoot();
        }

        private static (int ExitCode, string Stdout, string Stderr) RunPythonProbe(string script, string repoRoot)
        {
            var python = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "python" : "python3";
            var psi = new ProcessStartInfo(python)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);
            using var proc = Process.Start(psi);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            return (proc.ExitCode, stdout, stderr);
        }

        private static string ResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }
    }
}
