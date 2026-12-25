// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class DeclarativeRpcAndCoreRuntimeContractsTests
    {
        private static readonly string P41RpcRepoRoot = P41RpcFindRepoRoot();

        [Fact]
        public void DeclarativeFoxServiceRegistrationFallbackAndDemoContractsHold()
        {
            var managerServices = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Services.cs");
            var registerWithHandler = managerServices.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "RegisterService"
                    && m.ParameterList.Parameters.Count == 2);
            Assert.True(P41RpcHasExactMods(registerWithHandler, SyntaxKind.PublicKeyword));
            Assert.Equal("uint", registerWithHandler.ReturnType.ToString());
            Assert.Equal(
                "Unity.FoxgloveSDK.Protocol.ServiceDescriptor",
                registerWithHandler.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal(
                "System.Func<Newtonsoft.Json.Linq.JToken,Newtonsoft.Json.Linq.JToken>",
                registerWithHandler.ParameterList.Parameters[1].Type?.ToString().Replace(" ", string.Empty));
            Assert.Contains(
                registerWithHandler.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "_runtime?.RegisterService(descriptor, handler) ?? 0");

            var csproj = XDocument.Load(P41RpcPath(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "FoxServiceDeclarativeRpcValidation.cs", StringComparison.Ordinal));

            var serviceValidator = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunServiceValidator.cs");
            var scanMethod = P41RpcSingleMethod(serviceValidator, "ScanFoxServiceMethods");
            Assert.True(P41RpcHasExactMods(scanMethod, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("FoxServiceScanResult", scanMethod.ReturnType.ToString());
            Assert.Single(scanMethod.ParameterList.Parameters);
            Assert.Equal("bool", scanMethod.ParameterList.Parameters[0].Type?.ToString());

            Assert.Contains(
                serviceValidator.DescendantNodes().OfType<LocalDeclarationStatementSyntax>(),
                ld => ld.Declaration.Variables.Any(v => v.Identifier.ValueText == "duplicateNames"
                    && (v.Initializer?.Value.ToString().Contains("HashSet<string>", StringComparison.Ordinal) ?? false)));
            var logErrorCall = serviceValidator.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "Debug.LogError"
                    && inv.ArgumentList.Arguments.Any(a => a.ToString().Contains("FOXSERVICE005", StringComparison.Ordinal)));
            var logErrorText = logErrorCall.ArgumentList.Arguments[0].ToString();
            Assert.Contains("duplicate service name", logErrorText, StringComparison.Ordinal);
            Assert.Contains("skipping duplicate generated service wrappers", logErrorText, StringComparison.Ordinal);
            Assert.Contains(
                serviceValidator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString().EndsWith(".Where", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a => a.ToString().Contains("!duplicateNames.Contains(", StringComparison.Ordinal)));

            var codeGenerator = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            Assert.Contains(
                codeGenerator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxServiceSourceEmitter.GeneratedSourceName");
            var emitService = P41RpcSingleMethod(codeGenerator, "EmitServiceSourceFile");
            Assert.True(P41RpcHasExactMods(emitService, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("string", emitService.ReturnType.ToString());
            var sentinelAppend = emitService.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "sb.AppendLine"
                    && inv.ArgumentList.Arguments.Any(a => a.ToString().Contains("FoxRunGeneratedSourceReconciler.GeneratedSourceSentinel", StringComparison.Ordinal)));
            var playerGuardAppend = emitService.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "sb.AppendLine"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText == "#if !UNITY_EDITOR");
            Assert.True(sentinelAppend.SpanStart < playerGuardAppend.SpanStart);

            var reconciler = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGeneratedSourceReconciler.cs");
            var patternField = reconciler.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "GeneratedServiceSourcePattern"));
            Assert.True(P41RpcHasExactMods(patternField, SyntaxKind.PublicKeyword, SyntaxKind.ConstKeyword));
            Assert.Equal("string", patternField.Declaration.Type.ToString());
            var patternInit = patternField.Declaration.Variables
                .Single(v => v.Identifier.ValueText == "GeneratedServiceSourcePattern").Initializer?.Value as LiteralExpressionSyntax;
            Assert.NotNull(patternInit);
            Assert.Equal("*_FoxService.g.cs", patternInit.Token.ValueText);
            Assert.Contains(
                reconciler.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Directory.GetFiles"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[1].ToString() == "GeneratedServiceSourcePattern");

            foreach (var demoPath in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs",
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs"
            })
            {
                var demoRoot = P41RpcParse(demoPath);
                var demoClass = demoRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                    .Single(c => c.Identifier.ValueText == "FoxgloveDemoSetup");
                Assert.True(P41RpcHasExactMods(demoClass, SyntaxKind.PublicKeyword, SyntaxKind.PartialKeyword), demoPath);
                var resetPose = demoClass.Members.OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "ResetPose");
                Assert.True(P41RpcHasExactMods(resetPose, SyntaxKind.PrivateKeyword), demoPath);
                Assert.Equal("ResetPoseResponse", resetPose.ReturnType.ToString());
                Assert.Single(resetPose.ParameterList.Parameters);
                Assert.Equal("ResetPoseRequest", resetPose.ParameterList.Parameters[0].Type?.ToString());
                Assert.Equal("request", resetPose.ParameterList.Parameters[0].Identifier.ValueText);
                Assert.Contains(
                    resetPose.AttributeLists.SelectMany(al => al.Attributes),
                    attr => attr.Name.ToString() == "FoxService");
            }
        }

        [Fact]
        public void CoreTickWebSocketSessionGeneratedAndResetContractsHold()
        {
            var tickRoot = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/TickCoordinator.cs");
            var clockTick = tickRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "playbackClock.Tick"
                    && inv.ArgumentList.Arguments.Count == 0);
            var replayTick = tickRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "replay.Tick");
            var clockOwner = clockTick.Ancestors().OfType<MethodDeclarationSyntax>().First();
            var replayOwner = replayTick.Ancestors().OfType<MethodDeclarationSyntax>().First();
            Assert.Same(clockOwner, replayOwner);
            Assert.True(clockTick.SpanStart < replayTick.SpanStart);

            var wsConn = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsConnection.cs");
            foreach (var waitName in new[] { "WaitForLivenessMonitor", "WaitForSendLoop" })
            {
                Assert.Contains(
                    wsConn.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == waitName
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].ToString() == "TimeSpan.FromMilliseconds(DisposeWaitTimeoutMs)");
            }
            Assert.Contains(
                wsConn.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "WsFrameCodec.ReadFrameAfterFirstHeaderByte"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].ToString() == "frameStream");

            var wsOpts = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/ManagedWebSocketOptions.cs");
            Assert.Contains(
                wsOpts.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "EstablishedIdleTimeoutMs" && p.Type.ToString() == "int");
            var wsAdmission = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/Decomposed/ManagedWsBackend/ManagedWsBackend.AdmissionAndHandshake.cs");
            Assert.Contains(
                wsAdmission.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ManagedWebSocketOptions.NormalizeEstablishedIdleTimeoutMs"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "_options.EstablishedIdleTimeoutMs");
            Assert.Contains(
                wsAdmission.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ConfigureStreamTimeouts"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].ToString() == "stream"
                    && inv.ArgumentList.Arguments[1].ToString() == "Timeout.Infinite"
                    && inv.ArgumentList.Arguments[2].ToString() == "Timeout.Infinite");

            var declaredTopics = P41RpcDeclaredFoxRunTopics(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.cs",
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.MessagePack.cs");
            Assert.NotEmpty(declaredTopics);
            var generatedRoot = P41RpcParse(
                "Unity2Foxglove/Assets/Scripts/Generated/TestLog_FoxRun.g.cs");
            var generatedClass = generatedRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "TestLog");
            Assert.Contains(
                generatedClass.BaseList?.Types ?? default,
                bt => bt.Type.ToString() == "IFoxgloveLogPolicySource");
            var topicCountProp = generatedClass.Members.OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "FoxgloveLog_TopicCount");
            Assert.Equal(declaredTopics.Count.ToString(), topicCountProp.ExpressionBody?.Expression.ToString());
            var contractTopics = generatedClass.DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Where(oc => oc.Type.ToString() == "FoxTopicContract"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count > 0
                    && oc.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(oc => ((LiteralExpressionSyntax)oc.ArgumentList.Arguments[0].Expression).Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var topic in declaredTopics)
                Assert.Contains(topic, contractTopics);
            var position2Info = generatedClass.DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Single(oc => oc.Type.ToString() == "FoxgloveLogTopicInfo"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count >= 4
                    && oc.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText == "/debug/position2");
            Assert.Equal("1f", position2Info.ArgumentList.Arguments[1].Expression.ToString());
            Assert.Equal("FoxRunPolicy.Change", position2Info.ArgumentList.Arguments[2].Expression.ToString());
            Assert.Equal("0.01f", position2Info.ArgumentList.Arguments[3].Expression.ToString());

            var sessionRoot = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.cs");
            foreach (var fieldRef in new[] { "ref _runtime", "ref _recorder" })
            {
                Assert.Contains(
                    sessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "Volatile.Write"
                        && inv.ArgumentList.Arguments.Count >= 1
                        && inv.ArgumentList.Arguments[0].ToString() == fieldRef);
                Assert.Contains(
                    sessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "Volatile.Read"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].ToString() == fieldRef);
            }

            var logHubLifecycle = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/Decomposed/FoxgloveLogHub/LifecycleAndRegistration.cs");
            var resetStatic = P41RpcSingleMethod(logHubLifecycle, "ResetStaticState");
            Assert.Contains(
                resetStatic.AttributeLists.SelectMany(al => al.Attributes),
                attr => attr.Name.ToString() == "RuntimeInitializeOnLoadMethod"
                    && attr.ArgumentList != null
                    && attr.ArgumentList.Arguments.Count == 1
                    && attr.ArgumentList.Arguments[0].ToString() == "RuntimeInitializeLoadType.SubsystemRegistration");

            var recordingRoot = P41RpcParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Recording/RecordingController.cs");
            var attachMethod = P41RpcSingleMethod(recordingRoot, "AttachToSessionLocked");
            var unsub = attachMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "parameters.OnParameterChanged"
                    && a.Right.ToString() == "OnParameterChanged");
            var sub = attachMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "parameters.OnParameterChanged"
                    && a.Right.ToString() == "OnParameterChanged");
            Assert.True(unsub.SpanStart < sub.SpanStart);
        }

        private static HashSet<string> P41RpcDeclaredFoxRunTopics(params string[] relativePaths)
        {
            var trees = relativePaths
                .Select(path => CSharpSyntaxTree.ParseText(
                    File.ReadAllText(P41RpcPath(path)),
                    path: path))
                .ToArray();
            foreach (var tree in trees)
                Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);

            var compilation = CSharpCompilation.Create(
                "DeclarativeRpcTopicResolution",
                trees,
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var topics = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                var root = tree.GetCompilationUnitRoot();
                foreach (var attr in root.DescendantNodes().OfType<AttributeSyntax>())
                {
                    var name = attr.Name.ToString();
                    if (name != "FoxRun"
                        && name != "FoxRunAttribute"
                        && !name.EndsWith(".FoxRun", StringComparison.Ordinal)
                        && !name.EndsWith(".FoxRunAttribute", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Assert.True(
                        attr.ArgumentList != null && attr.ArgumentList.Arguments.Count > 0,
                        $"Missing [FoxRun] topic argument in {tree.FilePath}.");
                    var first = attr.ArgumentList.Arguments[0].Expression;
                    var constant = model.GetConstantValue(first);
                    Assert.True(
                        constant.HasValue && constant.Value is string resolved && !string.IsNullOrEmpty(resolved),
                        $"Could not resolve constant [FoxRun] topic expression '{first}' in {tree.FilePath}.");
                    topics.Add((string)constant.Value);
                }
            }

            return topics;
        }

        private static CompilationUnitSyntax P41RpcParse(string relativePath)
        {
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(P41RpcPath(relativePath)));
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            return tree.GetCompilationUnitRoot();
        }

        private static MethodDeclarationSyntax P41RpcSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);

        private static bool P41RpcHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
            => member.Modifiers.Select(m => m.Kind()).OrderBy(k => k)
                .SequenceEqual(expected.OrderBy(k => k));

        private static string P41RpcPath(string relativePath)
            => Path.Combine(P41RpcRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string P41RpcFindRepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir.FullName;
            }

            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
