// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Behavioral and Roslyn AST contract tests for FoxRun R2FU native subscription and publisher teardown.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class FoxRunNativeSubscriptionContractTests
    {
        private const string FoxRunNativeRoot =
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun";

        [Fact]
        public void StopAllBindingsReportsRecoverableTeardownFailureWithoutInterruptingRemainingBindings()
        {
            var cleanupPath = Path.Combine(TestSources.RepoRoot,
                FoxRunNativeRoot, "Decomposed/FoxRunRos2CustomPublisherHub/FoxRunRos2CustomPublisherHub.Cleanup.cs");
            var policyPath = Path.Combine(TestSources.RepoRoot,
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/FoxRunRos2NativeExceptionPolicy.cs");
            var parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var cleanupRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(cleanupPath), parseOptions, cleanupPath).GetCompilationUnitRoot();
            var stopAllMethod = cleanupRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "StopAllBindings");
            var stopBindingsMethod = cleanupRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "StopBindings");

            // Verify StopBindings formats the diagnostic using exception type name rather than raw message.
            var warnCall = Assert.Single(stopBindingsMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => call.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "WarnOnce");
            var messageExpr = warnCall.ArgumentList.Arguments[1].Expression;
            Assert.True(SyntaxFactory.AreEquivalent(messageExpr, SyntaxFactory.ParseExpression(
                "\"Custom native ROS2 publisher teardown failed: \" + exception.GetType().Name")));

            // Compile and execute the real StopAllBindings + FoxRunRos2NativeExceptionPolicy.IsRecoverable.
            var hostUnit = SyntaxFactory.ParseCompilationUnit(TeardownProbeHost);
            var hostClass = hostUnit.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "FoxRunRos2CustomPublisherHub");
            var programUnit = hostUnit.ReplaceNode(hostClass, hostClass.AddMembers(stopAllMethod));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Where(path => !Path.GetFileName(path).StartsWith("Foxglove", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(path).StartsWith("Unity", StringComparison.OrdinalIgnoreCase))
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create(
                "FoxRunTeardownProbe_" + Guid.NewGuid().ToString("N"),
                new[]
                {
                    programUnit.SyntaxTree,
                    CSharpSyntaxTree.ParseText(File.ReadAllText(policyPath), parseOptions, policyPath)
                },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var buffer = new MemoryStream();
            var emitted = compilation.Emit(buffer);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));

            var exercise = Assembly.Load(buffer.ToArray())
                .GetType("Unity2Foxglove.Ros2ForUnity.Native.TeardownProbeRunner", true)
                .GetMethod("RunTeardownProbe")
                .CreateDelegate<Func<string>>();
            Assert.Equal("ok", exercise());
        }

        [Fact]
        public void SubscriptionBindingAcceptanceAdmissionAndDiagnosticsContractsHold()
        {
            var bindingFiles = new[]
            {
                FoxRunNativeRoot + "/FoxRunRos2SubscriptionBinding.cs",
                FoxRunNativeRoot + "/Decomposed/FoxRunRos2SubscriptionBinding/FoxRunRos2SubscriptionBinding.Acceptance.cs",
                FoxRunNativeRoot + "/Decomposed/FoxRunRos2SubscriptionBinding/FoxRunRos2SubscriptionBinding.Application.cs",
                FoxRunNativeRoot + "/Decomposed/FoxRunRos2SubscriptionBinding/FoxRunRos2SubscriptionBinding.Cleanup.cs",
                FoxRunNativeRoot + "/Decomposed/FoxRunRos2SubscriptionBinding/FoxRunRos2SubscriptionBinding.Lifecycle.cs",
                FoxRunNativeRoot + "/Decomposed/FoxRunRos2SubscriptionBinding/FoxRunRos2SubscriptionBinding.Registration.cs"
            };
            var parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var trees = bindingFiles
                .Select(rel => CSharpSyntaxTree.ParseText(
                    File.ReadAllText(Path.Combine(TestSources.RepoRoot, rel)),
                    parseOptions,
                    rel))
                .ToArray();
            var allNodes = trees.SelectMany(tree => tree.GetRoot().DescendantNodes()).ToArray();
            var allTokens = trees.SelectMany(tree => tree.GetRoot().DescendantTokens()).ToArray();

            // Binding stays UnityEngine-free so callbacks execute purely on managed state.
            Assert.DoesNotContain(allTokens, token => token.ValueText == "UnityEngine");

            // Acceptance admission fields, pending/in-flight guards, completion states, and replacement counting.
            Assert.Contains(allNodes.OfType<FieldDeclarationSyntax>(), field =>
                field.Modifiers.Any(SyntaxKind.PrivateKeyword)
                && field.Declaration.Type.IsKind(SyntaxKind.PredefinedType)
                && field.Declaration.Type.GetFirstToken().IsKind(SyntaxKind.LongKeyword)
                && field.Declaration.Variables.Any(v => v.Identifier.ValueText == "_acceptanceAdmission"));

            var armMethod = Assert.Single(allNodes.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ArmAcceptanceAttemptUnderLock");
            Assert.Contains(armMethod.DescendantNodes().OfType<BinaryExpressionSyntax>(), expr =>
                SyntaxFactory.AreEquivalent(expr, SyntaxFactory.ParseExpression("_slot.PendingCount != 0")));
            Assert.Contains(armMethod.DescendantNodes().OfType<IdentifierNameSyntax>(), id =>
                id.Identifier.ValueText == "_acceptanceCallbacksInFlight");

            var completeMethod = Assert.Single(allNodes.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryCompleteAcceptanceAttempt");
            Assert.Contains(completeMethod.DescendantNodes().OfType<IdentifierNameSyntax>(), id =>
                id.Identifier.ValueText == "AcceptanceCompleting");
            Assert.Contains(completeMethod.DescendantNodes().OfType<IdentifierNameSyntax>(), id =>
                id.Identifier.ValueText == "AcceptanceCompleted");

            var onBorrowed = Assert.Single(allNodes.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "OnBorrowedMessage");
            Assert.Contains(onBorrowed.DescendantNodes().OfType<VariableDeclaratorSyntax>(), v =>
                v.Identifier.ValueText == "acceptanceEpoch"
                && v.Initializer != null
                && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("Volatile.Read(ref _acceptanceAdmission)")));
            Assert.Contains(onBorrowed.DescendantNodes().OfType<DeclarationExpressionSyntax>(), decl =>
                decl.Designation is SingleVariableDesignationSyntax name && name.Identifier.ValueText == "replacedPending");
            Assert.Contains(onBorrowed.DescendantNodes().OfType<InvocationExpressionSyntax>(), call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("Interlocked.Increment(ref _acceptanceReplaced)")));

            // Executor callback must never touch Unity/R2FU service acquisition or logging APIs.
            var forbiddenCallbackIdentifiers = new HashSet<string>(StringComparer.Ordinal)
            {
                "FindObject",
                "FindObjectOfType",
                "FindObjectsOfType",
                "FindFirstObjectByType",
                "FindObjectsByType",
                "GetComponent",
                "AddComponent",
                "CreateNode",
                "CreateSubscription",
                "SceneManager"
            };
            Assert.DoesNotContain(onBorrowed.DescendantNodes().OfType<SimpleNameSyntax>(), name =>
                forbiddenCallbackIdentifiers.Contains(name.Identifier.ValueText));
            Assert.DoesNotContain(onBorrowed.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), access =>
                SyntaxFactory.AreEquivalent(access, SyntaxFactory.ParseExpression("Debug.Log"))
                || SyntaxFactory.AreEquivalent(access, SyntaxFactory.ParseExpression("ROS2UnityComponent.Ok")));

            // Diagnostics use managed Stopwatch timestamps + Interlocked.Exchange + public error descriptions.
            Assert.Contains(allNodes.OfType<InvocationExpressionSyntax>(), call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression(
                    "Interlocked.Exchange(ref _lastReceiveStopwatchTimestamp, Stopwatch.GetTimestamp())")));
            Assert.Contains(allNodes.OfType<InvocationExpressionSyntax>(), call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression(
                    "Interlocked.Exchange(ref _lastApplyStopwatchTimestamp, Stopwatch.GetTimestamp())")));
            Assert.Contains(allNodes.OfType<AssignmentExpressionSyntax>(), assign =>
                SyntaxFactory.AreEquivalent(assign, SyntaxFactory.ParseExpression(
                    "Diagnostic = FoxRunRos2PublicDiagnostic.Describe(error)")));
        }

        [Fact]
        public void Phase179ScriptMetadataFilesKeepUniqueGuidsAndMonoImporterBlocks()
        {
            var metaPaths = new[]
            {
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179Ros2OwnershipProbe.cs.meta",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunRos2NativeSubscriptionValidation.cs.meta"
            };
            foreach (var rel in metaPaths)
            {
                var lines = File.ReadAllLines(Path.Combine(TestSources.RepoRoot, rel));
                var guidLine = Assert.Single(lines, line => line.StartsWith("guid: ", StringComparison.Ordinal));
                var guid = guidLine.Substring("guid: ".Length).Trim();
                Assert.Equal(32, guid.Length);
                Assert.All(guid, ch => Assert.True(Uri.IsHexDigit(ch)));
                Assert.Contains(lines, line => string.Equals(line.Trim(), "MonoImporter:", StringComparison.Ordinal));
            }
        }

        private const string TeardownProbeHost = @"
            using System;
            using System.Collections.Generic;
            using System.Runtime.ExceptionServices;

            namespace Unity2Foxglove.Ros2ForUnity.Native
            {
                internal interface IFoxRunRos2CustomPublisherHostedBinding
                {
                    void Stop();
                }

                internal sealed partial class FoxRunRos2CustomPublisherHub
                {
                }

                public static class TeardownProbeRunner
                {
                    private sealed class FakeBinding : IFoxRunRos2CustomPublisherHostedBinding
                    {
                        private readonly Action _onStop;
                        public bool Stopped { get; private set; }
                        public FakeBinding(Action onStop) { _onStop = onStop; }
                        public void Stop() { Stopped = true; _onStop?.Invoke(); }
                    }

                    public static string RunTeardownProbe()
                    {
                        var reported = new List<string>();
                        var b1 = new FakeBinding(() => throw new InvalidOperationException(""boom1""));
                        var b2 = new FakeBinding(() => throw new ArgumentException(""boom2""));
                        var b3 = new FakeBinding(null);
                        FoxRunRos2CustomPublisherHub.StopAllBindings(
                            new IFoxRunRos2CustomPublisherHostedBinding[] { b1, b2, b3 },
                            ex =>
                            {
                                reported.Add(ex.GetType().Name);
                                if (ex is ArgumentException)
                                    throw new InvalidOperationException(""reporter failed"");
                            });
                        if (!b1.Stopped || !b2.Stopped || !b3.Stopped)
                            return ""remaining binding skipped"";
                        if (reported.Count != 2 || reported[0] != ""InvalidOperationException"" || reported[1] != ""ArgumentException"")
                            return ""unexpected reports: "" + string.Join("","", reported);
                        return ""ok"";
                    }
                }
            }
            ";
    }
}
