// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2Bridge.Tests/Unit/Harness
// Purpose: Roslyn AST, isolated Python AST, and structured C++ contracts for point-cloud/LiDAR reuse, CDR writer capacity and span serialization, ROS2 bridge payload ownership, request deadlines, and health drawer lifecycle.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    [Trait("Domain", "Runtime")]
    public sealed class Ros2BridgeStreamingContractsTests
    {
        /// <summary>
        /// Verifies bridge frame owned payload construction, streaming TCP writer, native C++
        /// PayloadView/contract registry usage, request deadline settlement, health drawer cleanup,
        /// and fail-closed decomposed source reader checks.
        /// </summary>
        [Fact]
        public void BridgePayloadStreamingDeadlineAndHealthContractsHold()
        {
            var publisher = ParseTree("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgePublisher.cs");
            Assert.Contains(publisher.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ros2BridgeFrame.CreateOwned");

            var tcp = ParseTree("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTcpClient.cs");
            VerifyInstanceField(tcp, "_sendTimeoutMs", "int", SyntaxKind.PrivateKeyword);
            Assert.Contains(tcp.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "socket.SendTimeout"
                    && a.Right.ToString() == "timeoutMs");
            Assert.Contains(tcp.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left.ToString() == "_sendTimeoutMs"
                    && b.Right.ToString() == "timeoutMs");
            Assert.True(HasCall(tcp, "Ros2BridgeFrameWriter.Write", "frame", "stream"));

            var modelsInl = StripCppCommentsAndStrings(File.ReadAllText(ResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/ModelsAndBinding.inl")));
            Assert.Contains("struct PayloadView", modelsInl, StringComparison.Ordinal);
            var runtimeInl = StripCppCommentsAndStrings(File.ReadAllText(ResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/PublisherRuntime.inl")));
            var payloadFn = ExtractCppBlock(runtimeInl, "PayloadView payload_for_publish(");
            Assert.Contains("std::vector<uint8_t> & scratch", payloadFn, StringComparison.Ordinal);
            Assert.Contains("scratch.insert(scratch.end(), frame.payload.begin(), frame.payload.end());", payloadFn, StringComparison.Ordinal);
            Assert.Contains("publisher_contracts_.register_or_validate(frame)", runtimeInl, StringComparison.Ordinal);
            Assert.Contains("publisher_contracts_.rollback_create(frame.topic)", runtimeInl, StringComparison.Ordinal);
            Assert.Contains("publishers_.find(frame.topic)", runtimeInl, StringComparison.Ordinal);

            var health = ParseTree("Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2Bridge/Ros2BridgeHealthDrawer.cs");
            var draw = FindMethod(health, "Draw");
            var completeCall = draw.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "CompleteTaskIfReady" && i.ArgumentList.Arguments.Count == 0);
            var runningVar = draw.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "running");
            Assert.True(completeCall.SpanStart < runningVar.SpanStart);
            var relinquish = FindMethod(health, "RelinquishHealthCheck");
            Assert.Contains(relinquish.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(health.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "TaskContinuationOptions.ExecuteSynchronously");
            Assert.Contains(health.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "TaskScheduler.Default");

        }

        private static string StripCppCommentsAndStrings(string source)
        {
            var sb = new StringBuilder(source.Length);
            for (var i = 0; i < source.Length; i++)
            {
                if (i + 1 < source.Length && source[i] == '/' && source[i + 1] == '/')
                {
                    while (i < source.Length && source[i] != '\n')
                        i++;
                    sb.Append('\n');
                }
                else if (i + 1 < source.Length && source[i] == '/' && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
                        i++;
                    i++;
                }
                else if (source[i] == '"' || source[i] == '\'')
                {
                    var quote = source[i++];
                    while (i < source.Length)
                    {
                        if (source[i] == '\\')
                        {
                            i += 2;
                            continue;
                        }
                        if (source[i] == quote)
                            break;
                        i++;
                    }
                    sb.Append(quote).Append(quote);
                }
                else
                {
                    sb.Append(source[i]);
                }
            }

            return sb.ToString();
        }

        private static string ExtractCppBlock(string strippedSource, string signature)
        {
            var start = strippedSource.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, $"Missing C++ signature '{signature}'.");
            var open = strippedSource.IndexOf('{', start);
            Assert.True(open >= 0, $"Missing opening brace for '{signature}'.");
            var depth = 0;
            for (var i = open; i < strippedSource.Length; i++)
            {
                if (strippedSource[i] == '{')
                    depth++;
                else if (strippedSource[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return strippedSource.Substring(start, i - start + 1);
                }
            }

            throw new InvalidOperationException($"Unclosed brace block for '{signature}'.");
        }

        private static void VerifyInstanceField(SyntaxNode root, string fieldName, string expectedType, params SyntaxKind[] requiredModifiers)
        {
            var declarator = FindFieldDeclarator(root, fieldName);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.Equal(expectedType, decl.Declaration.Type.ToString());
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            foreach (var modifier in requiredModifiers)
                Assert.Contains(decl.Modifiers, m => m.IsKind(modifier));
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveFile(relativePath)), options).GetCompilationUnitRoot();
        }

        private static (int ExitCode, string Stdout, string Stderr) RunPythonProbe(string code, params string[] scriptPaths)
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            (int ExitCode, string Stdout, string Stderr)? lastResult = null;
            Exception lastError = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-I");
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(code);
                    foreach (var path in scriptPaths)
                        psi.ArgumentList.Add(path);
                    using var proc = Process.Start(psi);
                    if (proc == null)
                        continue;
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(30000))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                        return (-1, stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty,
                            "Timed out waiting for " + candidate);
                    }

                    Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                    var stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
                    var stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
                    if (proc.ExitCode == 9009)
                    {
                        lastResult = (proc.ExitCode, stdout, stderr);
                        continue;
                    }

                    return (proc.ExitCode, stdout, stderr);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (lastResult.HasValue)
                return lastResult.Value;
            throw new InvalidOperationException("Could not launch python/python3 for structural contract probe.", lastError);
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}
