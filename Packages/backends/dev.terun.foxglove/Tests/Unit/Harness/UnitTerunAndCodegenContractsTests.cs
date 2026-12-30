// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class UnitTerunAndCodegenContractsTests
    {
        private static readonly string UfcRepoRoot = UfcFindRepoRoot();

        [Fact]
        public void TerunCodegenDecompositionAndSharedTraversalContractsHold()
        {
            var codegenRoot = UfcParse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            var codegenCls = codegenRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "TerunCodeGenerator");
            Assert.True(UfcHasExactMods(codegenCls, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword, SyntaxKind.PartialKeyword));

            var memberDataRoot = UfcParse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunMemberData.cs");
            var memberDataCls = memberDataRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "MemberData");
            Assert.True(UfcHasExactMods(memberDataCls, SyntaxKind.PublicKeyword, SyntaxKind.SealedKeyword));

            var scannerRoot = UfcParse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunAssemblyScanner.cs");
            var combinedScan = UfcSingleMethod(scannerRoot, "ScanTerunMembersAndServices");
            Assert.True(UfcHasExactMods(combinedScan, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("TerunAndServiceScanResult", combinedScan.ReturnType.ToString());
            Assert.True(UfcCallsSharedTraversal(combinedScan));
            Assert.False(UfcHasGetAssembliesCall(combinedScan));

            var memberScan = UfcSingleMethod(scannerRoot, "ScanTerunMembers");
            Assert.True(UfcHasExactMods(memberScan, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("TerunScanResult", memberScan.ReturnType.ToString());
            Assert.True(UfcCallsSharedTraversal(memberScan));
            Assert.False(UfcHasGetAssembliesCall(memberScan));

            var sharedTraversal = UfcSingleMethod(scannerRoot, "VisitLoadedTerunComponentTypes");
            Assert.True(UfcHasExactMods(sharedTraversal, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("void", sharedTraversal.ReturnType.ToString());
            Assert.True(UfcHasGetAssembliesCall(sharedTraversal));
            Assert.True(sharedTraversal.DescendantNodes().OfType<CatchClauseSyntax>()
                .Any(cc => cc.Declaration?.Type.ToString() == "ReflectionTypeLoadException"));

            var loadedTypes = UfcSingleMethod(scannerRoot, "LoadedTerunComponentTypes");
            Assert.True(loadedTypes.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "typeof(MonoBehaviour).IsAssignableFrom"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "type"));

            var validatorRoot = UfcParse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunServiceValidator.cs");
            var scanService = UfcSingleMethod(validatorRoot, "ScanServiceType");
            Assert.True(UfcHasExactMods(scanService, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("List<TerunServiceSourceEmitter.ServiceMethod>", scanService.ReturnType.ToString());
            var validateService = UfcSingleMethod(validatorRoot, "ValidateServiceMethod");
            Assert.True(UfcHasExactMods(validateService, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("void", validateService.ReturnType.ToString());
        }

        [Fact]
        public void InputHubSessionRebindContractHolds()
        {
            var hubRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveInputHub.cs");
            var setManager = UfcSingleMethod(hubRoot, "SetManager");
            var unsub = setManager.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "_manager.TerunSubscriptionSessionChanged"
                    && a.Right.ToString() == "OnTerunSubscriptionSessionChanged");
            var assign = setManager.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_manager"
                    && a.Right.ToString() == "manager");
            var sub = setManager.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "_manager.TerunSubscriptionSessionChanged"
                    && a.Right.ToString() == "OnTerunSubscriptionSessionChanged");
            var apply = setManager.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ApplyManagerPolicy"
                    && inv.ArgumentList.Arguments.Count == 0);
            Assert.True(unsub.SpanStart < assign.SpanStart);
            Assert.True(assign.SpanStart < sub.SpanStart);
            Assert.True(sub.SpanStart < apply.SpanStart);

            foreach (var lifecycleName in new[] { "OnDisable", "OnDestroy" })
            {
                var method = UfcSingleMethod(hubRoot, lifecycleName);
                Assert.True(method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression.ToString() == "SetManager"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "null"), lifecycleName);
            }
        }

        [Fact]
        public void InputHubDispatchAuthorizationContractHolds()
        {
            var hubRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveInputHub.cs");
            var dispatch = UfcSingleMethod(hubRoot, "OnClientMessage");
            var refreshCall = dispatch.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ApplyManagerPolicy"
                    && inv.ArgumentList.Arguments.Count == 0);
            var enabledGate = dispatch.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifs => ifs.Condition.ToString() == "!_subscriptionsEnabled");
            Assert.True(refreshCall.SpanStart < enabledGate.SpanStart);
            Assert.True(dispatch.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "_manager.IsTerunInboundAuthorized"));
        }

        [Fact]
        public void InputHubRouterTransportAndManifestContractsHold()
        {
            var hubRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveInputHub.cs");
            var dispatch = UfcSingleMethod(hubRoot, "OnClientMessage");
            var diagIf = dispatch.DescendantNodes().OfType<IfStatementSyntax>().Single(ifs =>
                ifs.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                    b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left.ToString() == "result.Status"
                    && b.Right.ToString() == "TerunInputDispatchStatus.UnknownTopic"));
            var stagedExpr = diagIf.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>().Single(b =>
                b.IsKind(SyntaxKind.NotEqualsExpression)
                && b.Left.ToString() == "result.Status"
                && b.Right.ToString() == "TerunInputDispatchStatus.Staged");
            var diagCheck = diagIf.Condition.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>().Single(u =>
                u.IsKind(SyntaxKind.LogicalNotExpression)
                && u.Operand is InvocationExpressionSyntax inv
                && inv.Expression.ToString() == "string.IsNullOrEmpty"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "result.Diagnostic");
            Assert.True(stagedExpr.SpanStart < diagCheck.SpanStart);

            var routerRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunInputRouter.cs");
            var snapField = routerRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_registrationSnapshots"));
            Assert.Equal("Dictionary<string, Registration[]>", snapField.Declaration.Type.ToString());

            var providerRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            var resolveSchema = UfcSingleMethod(providerRoot, "TryResolveTransportSchema");
            Assert.True(resolveSchema.DescendantNodes().OfType<TryStatementSyntax>().Any(ts =>
                ts.Block.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression.ToString() == "string.IsNullOrWhiteSpace"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "contribution.StableSchemaId")
                && ts.Catches.Any(cc => cc.Declaration?.Type.ToString() == "Exception")));

            var manifestRoot = UfcParse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestWriter.cs");
            Assert.True(manifestRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                UfcHasExactMods(f, SyntaxKind.PublicKeyword, SyntaxKind.ConstKeyword)
                && f.Declaration.Type.ToString() == "int"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "CurrentManifestVersion"
                    && v.Initializer?.Value.ToString() == "4")));
            Assert.True(manifestRoot.DescendantNodes().OfType<ArgumentSyntax>().Any(arg =>
                arg.NameColon?.Name.Identifier.ValueText == "manifestVersion"
                && arg.Expression.ToString() == "CurrentManifestVersion"));
        }

        [Fact]
        public void RuntimeStopCleanupContractHolds()
        {
            var runtimeLifecycle = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Lifecycle.cs");
            var runStop = UfcSingleMethod(runtimeLifecycle, "RunStopCleanup");
            var detachAccess = Assert.Single(runStop.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Where(ma => ma.ToString() == "_recording.DetachFromSession"));
            var detachCall = runStop.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_stopCleanup.TryCleanup"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[1].ToString() == "_recording.DetachFromSession");
            var disposeCall = runStop.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_stopCleanup.TryCleanup"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[1].ToString() == "() => session?.Dispose()");
            var sessionDisposes = runStop.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                .Where(ca => ca.Expression.ToString() == "session"
                    && ca.WhenNotNull is InvocationExpressionSyntax inv
                    && inv.Expression is MemberBindingExpressionSyntax mb
                    && mb.Name.Identifier.ValueText == "Dispose")
                .ToArray();
            Assert.NotEmpty(sessionDisposes);
            Assert.True(detachAccess.SpanStart < sessionDisposes.Min(ca => ca.SpanStart));
            Assert.True(detachCall.SpanStart < disposeCall.SpanStart);
        }

        [Fact]
        public void ClientEventsTeardownRuntimeStopClockAndMsgPackContractsHold()
        {
            var ceRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            var evtStruct = ceRoot.DescendantNodes().OfType<StructDeclarationSyntax>()
                .Single(s => s.Identifier.ValueText == "ClientEvent");
            Assert.True(evtStruct.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                UfcHasExactMods(f, SyntaxKind.PublicKeyword, SyntaxKind.ReadOnlyKeyword)
                && f.Declaration.Type.ToString() == "ulong"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "Generation")));
            Assert.True(evtStruct.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                UfcHasExactMods(m, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword)
                && m.ReturnType.ToString() == "ClientEvent"
                && m.Identifier.ValueText == "Connect"
                && m.ParameterList.Parameters.Count == 2
                && m.ParameterList.Parameters[0].Type.ToString() == "ulong"
                && m.ParameterList.Parameters[0].Identifier.ValueText == "generation"));
            var drain = UfcSingleMethod(ceRoot, "DrainClientEventQueue");
            Assert.True(drain.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "ClientEventGenerationGate.IsCurrent"
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].ToString() == "evt.Generation"
                && inv.ArgumentList.Arguments[1].ToString() == "generation"));

            var mgrRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            var onDestroy = UfcSingleMethod(mgrRoot, "OnDestroy");
            var retryCall = onDestroy.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "FoxgloveManagerTeardownState.RunRuntimeDisposeWithRetry");
            Assert.True(retryCall.ArgumentList.Arguments.Count >= 2);
            Assert.True(retryCall.ArgumentList.Arguments[0].Expression is ParenthesizedLambdaExpressionSyntax l0
                && l0.ParameterList.Parameters.Count == 0
                && l0.Body.ToString() == "_runtime?.Dispose()");
            Assert.True(retryCall.ArgumentList.Arguments[1].Expression is ParenthesizedLambdaExpressionSyntax l1
                && l1.ParameterList.Parameters.Count == 0
                && l1.Body.ToString() == "_runtime = null");

            var pubBaseRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var validateTopic = UfcSingleMethod(pubBaseRoot, "ValidateConfiguredTopic");
            Assert.True(validateTopic.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "key" && v.Initializer?.Value.ToString() == "\"invalid-topic\""));

            var serverRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var enableEnc = serverRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_runtime.EnableMessageEncoding"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "MsgPackEncoding");
            var startSession = serverRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_runtime.StartWithSessionSetup");
            Assert.Equal(enableEnc.Ancestors().OfType<MethodDeclarationSyntax>().First(),
                startSession.Ancestors().OfType<MethodDeclarationSyntax>().First());
            Assert.True(enableEnc.SpanStart < startSession.SpanStart);

            var clockRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveSharedSensorClock.cs");
            Assert.True(clockRoot.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                b.IsKind(SyntaxKind.GreaterThanExpression)
                && b.Left.ToString() == "deltaNs"
                && b.Right.ToString() == "ulong.MaxValue"));

            var writerRoot = UfcParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/MsgPack/FoxgloveMsgPackWriter.cs");
            var writeString = UfcSingleMethod(writerRoot, "WriteString");
            var getCount = writeString.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "StrictUtf8.GetByteCount"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "value");
            var rent = writeString.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ArrayPool<byte>.Shared.Rent");
            var getBytes = writeString.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "StrictUtf8.GetBytes"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].ToString() == "value");
            Assert.True(getCount.SpanStart < rent.SpanStart);
            Assert.True(rent.SpanStart < getBytes.SpanStart);
        }

        private static bool UfcCallsSharedTraversal(MethodDeclarationSyntax method)
            => method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "VisitLoadedTerunComponentTypes"
                && inv.ArgumentList.Arguments.Count >= 1
                && inv.ArgumentList.Arguments[0].ToString() == "ignoreReflectionTypeLoadExceptions");

        private static bool UfcHasGetAssembliesCall(SyntaxNode scope)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "AppDomain.CurrentDomain.GetAssemblies");

        private static MethodDeclarationSyntax UfcSingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool UfcHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            var wanted = expected.OrderBy(k => k).ToArray();
            return actual.SequenceEqual(wanted);
        }

        private static SyntaxNode UfcParse(string relativePath)
        {
            var full = Path.Combine(UfcRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }

        private static string UfcFindRepoRoot()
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
