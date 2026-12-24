// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class RuntimeGuardsAndToolingContractsTests
    {
        private static readonly string RuntimeGuardRepoRoot = RuntimeGuardFindRepoRoot();

        [Fact]
        public void ReplayCacheCoordinateCameraCleanupAdapterAndInboundContractsHold()
        {
            var replayCacheRoot = RuntimeGuardParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayPropertyCache.cs",
                "UNITY_5_3_OR_NEWER");
            var resetMethod = RuntimeGuardFindMethod(replayCacheRoot, "ResetForSubsystemRegistration");
            Assert.True(resetMethod.AttributeLists.SelectMany(a => a.Attributes).Any(a =>
                a.ArgumentList != null
                && a.ArgumentList.Arguments.Any(arg =>
                    arg.ToString() == "UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration")));
            Assert.True(RuntimeGuardHasInvocation(resetMethod, "Cache.Clear"));

            var coordRoot = RuntimeGuardParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/CoordinateConverterFloat3.cs",
                "UNITY_5_3_OR_NEWER");
            var rigid = coordRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m =>
                m.Identifier.ValueText == "RigidWorldToLocal"
                && m.ParameterList.Parameters.Count == 1
                && m.ParameterList.Parameters[0].Type.ToString() == "Transform");
            Assert.True(rigid.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            Assert.True(rigid.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.Equal("float4x4", rigid.ReturnType.ToString());
            Assert.True(rigid.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "UnityEngine.Debug.Assert"
                && inv.ArgumentList.Arguments.Any(arg =>
                    arg.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                        .Any(ma => ma.ToString() == "transform.lossyScale"))));

            var camBaseRoot = RuntimeGuardParse(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraBindingBase.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.True(camBaseRoot.DescendantNodes().OfType<CatchClauseSyntax>().Any(cc =>
                cc.Declaration != null
                && cc.Declaration.Type.ToString() == "Exception"
                && cc.Declaration.Identifier.ValueText == "ex"
                && cc.Block.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                    lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText.Contains("ROS2 Camera node cleanup failed", StringComparison.Ordinal))));

            var adapterTestsRoot = RuntimeGuardParse("Packages/dev.unity2foxglove.sdk/Tests/Unit/Replay/ReplayObjectAdapterProtobufTests.cs");
            Assert.True(adapterTestsRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "TestSources.Text"));

            var authRoot = RuntimeGuardParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunInboundAuthorization.cs");
            Assert.True(authRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                m.Identifier.ValueText == "IsRemoteInboundPolicyMet"
                && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))));
            Assert.True(RuntimeGuardHasInvocation(authRoot, "ManagedWebSocketOptions.FixedTimeEqualsUtf8", "sharedToken", "incomingToken"));

            var inboundRoot = RuntimeGuardParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            Assert.True(inboundRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax ma
                && ma.Expression is IdentifierNameSyntax id
                && id.Identifier.ValueText == "FoxRunInboundAuthorization"
                && ma.Name.Identifier.ValueText == "IsRemoteInboundPolicyMet"));
        }

        [Fact]
        public void JazzyTimeGuardsReadbackPointCloudAndPythonLoaderContractsHold()
        {
            var timeSourceRoot = RuntimeGuardParse("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2TimeSource.cs");
            var mutexField = timeSourceRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "clockMutex"));
            Assert.True(mutexField.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.True(mutexField.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)));
            Assert.DoesNotContain(mutexField.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("object", mutexField.Declaration.Type.ToString());
            var mutexInit = mutexField.Declaration.Variables.Single(v => v.Identifier.ValueText == "clockMutex").Initializer;
            Assert.NotNull(mutexInit);
            Assert.True(mutexInit.Value is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "object"
                || mutexInit.Value is ImplicitObjectCreationExpressionSyntax);
            Assert.True(timeSourceRoot.DescendantNodes().OfType<LockStatementSyntax>()
                .Any(ls => ls.Expression.ToString() == "clockMutex"));

            var timeUtilsRoot = RuntimeGuardParse("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Time/TimeUtils.cs");
            Assert.True(timeUtilsRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => RuntimeGuardHasInvocation(ifs.Condition, "Double.IsNaN", "secondsIn")));
            Assert.True(timeUtilsRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(ma => ma.ToString() == "Int32.MaxValue")));

            var probe = @"
import ast
from pathlib import Path

def fail(msg):
    raise AssertionError(msg)

v_tree = ast.parse(Path('Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks_runtime.py').read_text(encoding='utf-8'))
if not any(
    isinstance(n, ast.Call)
    and isinstance(n.func, ast.Name) and n.func.id == 'add'
    and len(n.args) >= 2
    and isinstance(n.args[1], ast.JoinedStr)
    and any(isinstance(v, ast.Constant) and 'locks lazy ROS clock access' in str(v.value) for v in n.args[1].values)
    for n in ast.walk(v_tree)
):
    fail('missing locks lazy ROS clock access check')

b_tree = ast.parse(Path('Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/03_runtime_extraction_and_patching.py').read_text(encoding='utf-8'))
if not any(
    isinstance(n, ast.Raise)
    and isinstance(n.exc, ast.Call)
    and isinstance(n.exc.func, ast.Name) and n.exc.func.id == 'ValueError'
    and any(isinstance(a, ast.Constant) and 'hardened seconds validation guards' in str(a.value) for a in n.exc.args)
    for n in ast.walk(b_tree)
):
    fail('missing hardened seconds validation guards raise')

l_tree = ast.parse(Path('Scripts/architecture/test_architecture_tooling.py').read_text(encoding='utf-8'))
if not any(
    isinstance(h, ast.ExceptHandler)
    and any(
        isinstance(c, ast.Call)
        and ast.unparse(c) == 'sys.modules.pop(spec.name, None)'
        for stmt in h.body
        for c in ast.walk(stmt)
    )
    for h in ast.walk(l_tree)
):
    fail('missing sys.modules.pop(spec.name, None) in except handler')

print('OK')
";
            RuntimeGuardRunPythonProbe(probe);

            var readbackRoot = RuntimeGuardParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraReadbackTiming.cs");
            Assert.True(readbackRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "_nextSlot"
                && a.Right.ToString() == "(_nextSlot + 1) % _requestKeys.Length"));

            var pcStateRoot = RuntimeGuardParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudPublishState.cs");
            var warnedField = pcStateRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_warnedTransformFallbackSuppressed"));
            Assert.True(warnedField.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(warnedField.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword)
                || m.IsKind(SyntaxKind.ReadOnlyKeyword)
                || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("int", warnedField.Declaration.Type.ToString());
            Assert.True(RuntimeGuardHasInvocation(pcStateRoot, "Interlocked.Exchange", "ref _warnedTransformFallbackSuppressed", "0"));
            Assert.True(pcStateRoot.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                b.IsKind(SyntaxKind.EqualsExpression)
                && b.Left is InvocationExpressionSyntax inv
                && inv.Expression.ToString() == "Interlocked.Exchange"
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].ToString() == "ref _warnedTransformFallbackSuppressed"
                && inv.ArgumentList.Arguments[1].ToString() == "1"
                && b.Right.ToString() == "0"));
        }

        [Fact]
        public void ProfilerCameraHealthBridgeAndBuilderContractsHold()
        {
            var profilerRoot = RuntimeGuardParse("Packages/dev.unity2foxglove.sdk/Runtime/Components/Profiling/UnityProfilerAdapter.cs");
            Assert.Contains("must be disposed on the same thread", RuntimeGuardGatherComments(profilerRoot), StringComparison.Ordinal);
            var threadIdField = profilerRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_threadId"));
            Assert.True(threadIdField.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(threadIdField.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword)
                || m.IsKind(SyntaxKind.ReadOnlyKeyword)
                || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("int", threadIdField.Declaration.Type.ToString());
            Assert.True(profilerRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "_threadId"
                && a.Right.ToString() == "Environment.CurrentManagedThreadId"));
            Assert.True(profilerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "Debug.Assert"
                && inv.ArgumentList.Arguments.Count >= 1
                && inv.ArgumentList.Arguments[0].Expression.ToString() == "_threadId == Environment.CurrentManagedThreadId"));

            var camHealthValRoot = RuntimeGuardParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/CameraHealthCaptureAdmissionValidation.cs");
            var findRepoRoot = RuntimeGuardFindMethod(camHealthValRoot, "FindRepoRoot");
            Assert.True(findRepoRoot.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.True(findRepoRoot.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.Equal("string", findRepoRoot.ReturnType.ToString());
            Assert.Empty(findRepoRoot.ParameterList.Parameters);
            Assert.True(findRepoRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "AppContext.BaseDirectory"));

            var bridgeRoot = RuntimeGuardParse(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraNativeBridge.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var refresh = RuntimeGuardFindMethod(bridgeRoot, "RefreshBindings");
            var refreshComments = RuntimeGuardGatherComments(refresh);
            Assert.Contains("Intentional low-frequency scan", refreshComments, StringComparison.Ordinal);
            Assert.Contains("0.5s throttle", refreshComments, StringComparison.Ordinal);
            Assert.True(refresh.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "FindObjectsByType<FoxgloveCameraPublisher>"));
        }

        private static MethodDeclarationSyntax RuntimeGuardFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool RuntimeGuardHasInvocation(SyntaxNode scope, string target, params string[] expectedArgs)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == target
                && inv.ArgumentList.Arguments.Count == expectedArgs.Length
                && expectedArgs.Select((e, i) => inv.ArgumentList.Arguments[i].ToString() == e).All(x => x));

        private static string RuntimeGuardGatherComments(SyntaxNode node)
            => string.Join("\n", node.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));

        private static SyntaxNode RuntimeGuardParse(string relativePath, params string[] preprocessorSymbols)
        {
            var full = Path.Combine(RuntimeGuardRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full), options).GetRoot();
        }

        private static void RuntimeGuardRunPythonProbe(string code)
        {
            var candidates = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            Exception lastError = null;
            foreach (var exe in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo(exe)
                    {
                        WorkingDirectory = RuntimeGuardRepoRoot,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-I");
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(code);
                    using var proc = Process.Start(psi);
                    if (proc == null) continue;
                    var outTask = proc.StandardOutput.ReadToEndAsync();
                    var errTask = proc.StandardError.ReadToEndAsync();
                    Assert.True(proc.WaitForExit(30000), "Python AST probe timed out.");
                    Task.WaitAll(new Task[] { outTask, errTask }, 5000);
                    Assert.True(proc.ExitCode == 0, $"Python AST probe failed ({proc.ExitCode}): {outTask.Result}\n{errTask.Result}");
                    Assert.Equal("OK", outTask.Result.Trim());
                    return;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }
            throw new InvalidOperationException("Could not launch python/python3 for AST probe.", lastError);
        }

        private static string RuntimeGuardFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
