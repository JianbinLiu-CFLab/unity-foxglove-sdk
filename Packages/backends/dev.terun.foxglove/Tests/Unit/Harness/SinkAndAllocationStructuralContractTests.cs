// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST structural contracts covering additive sink routing, publisher cadence/warning caches, generation model ordering/hashing, and allocation-free registry/asset paths.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class SinkAndAllocationStructuralContractTests
    {
        [Fact]
        public void Phase155SinkBoundaryHubOwnershipAndEmitterContracts()
        {
            var sinkRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/ITerunTopicSink.cs");
            var sinkIface = Assert.Single(sinkRoot.DescendantNodes().OfType<InterfaceDeclarationSyntax>(), i => i.Identifier.ValueText == "ITerunTopicSink");
            Assert.True(sinkIface.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Contains(sinkIface.BaseList?.Types ?? default, t => t.Type.ToString() == "IDisposable");
            Assert.Contains(sinkIface.Members.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Register"
                     && m.ReturnType.ToString() == "void"
                     && m.ParameterList.Parameters.Count == 1
                     && m.ParameterList.Parameters[0].Type?.ToString() == "TerunTopicContract");
            Assert.Contains(sinkRoot.DescendantNodes().OfType<EnumDeclarationSyntax>(), e => e.Identifier.ValueText == "TerunTopicSinkCapabilities");

            var routerRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunTopicSinkRouter.cs");
            var routerClass = Assert.Single(routerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "TerunTopicSinkRouter");
            Assert.True(routerClass.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.True(routerClass.Modifiers.Any(SyntaxKind.SealedKeyword));
            Assert.Contains(routerClass.BaseList?.Types ?? default, t => t.Type.ToString() == "IDisposable");
            var unregister = Assert.Single(routerClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Unregister");
            Assert.True(unregister.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Equal("bool", unregister.ReturnType.ToString());
            var unregisterParam = Assert.Single(unregister.ParameterList.Parameters);
            Assert.Equal("string", unregisterParam.Type?.ToString());
            Assert.Contains(unregister.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_contracts.Remove" && i.ArgumentList.Arguments[0].ToString() == "topic");

            var hubRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub.cs");
            Assert.Contains(hubRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "TopicSinkRouter"
                     && p.Modifiers.Any(SyntaxKind.PublicKeyword)
                     && p.ExpressionBody?.Expression.ToString() == "_sinkRouter");

            var hubLifecycle = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/LifecycleAndRegistration.cs");
            Assert.Contains(hubLifecycle.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryGetTopicSinkRouter"
                     && m.Modifiers.Any(SyntaxKind.PublicKeyword)
                     && m.Modifiers.Any(SyntaxKind.StaticKeyword)
                     && m.ParameterList.Parameters.Any(p => p.Modifiers.Any(SyntaxKind.OutKeyword) && p.Type?.ToString() == "TerunTopicSinkRouter"));
            Assert.Contains(hubLifecycle.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression) && a.Left.ToString() == "_sinkRouter.SinkFaulted" && a.Right.ToString() == "OnSinkFaulted");
            Assert.Contains(hubLifecycle.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_sinkRouter.Dispose");

            var hubScan = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/ScanningAndDiagnostics.cs");
            Assert.Contains(hubScan.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_sinkRouter.Unregister" && i.ArgumentList.Arguments[0].ToString() == "contract.Topic");
            var onSinkFaulted = Assert.Single(hubScan.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnSinkFaulted");
            Assert.Contains(onSinkFaulted.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogException" && i.ArgumentList.Arguments[0].ToString() == "fault.Exception");

            var frameEmitter = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/ClassFrameEmitter.cs");
            Assert.Contains(frameEmitter.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "interfaces.Add"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                     && lit.IsKind(SyntaxKind.StringLiteralExpression)
                     && lit.Token.ValueText == "IFoxgloveTopicSinkSource");
            var pubEmitter = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/PublishDispatchEmitter/PublishDispatchEmitter.Dispatch.cs");
            var pubEmitterTexts = pubEmitter.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>().Select(s => s.ToString()).ToArray();
            Assert.Contains(pubEmitterTexts, s => s.Contains("IFoxgloveTopicSinkSource.FoxgloveLog_PublishToSinks(int topicIndex, TerunTopicSinkRouter router, ulong nowNs)", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("if (router == null || !router.HasSinks)", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("router.PublishCompatible(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(", StringComparison.Ordinal));
            Assert.DoesNotContain(pubEmitterTexts, s => s.Contains("router.Publish(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("TerunEncoding.JSON", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("TerunEncoding.MessagePack", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("__terunLastJson_", StringComparison.Ordinal));
            Assert.Contains(pubEmitterTexts, s => s.Contains("var __sink_", StringComparison.Ordinal));
        }

        [Fact]
        public void Phase164_14PublisherRateCacheWarningKeysAndHubMetadataContracts()
        {
            var pubBase = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var pubBaseConfiguration = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs");
            var effectiveProp = Assert.Single(pubBaseConfiguration.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "EffectivePublishRateHz");
            Assert.Equal("ResolvePublishRateHz()", effectiveProp.ExpressionBody?.Expression.ToString());
            foreach (var cadenceName in new[] { "ShouldPublishNow", "ShouldPublishNowFixed" })
            {
                var method = Assert.Single(pubBase.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == cadenceName);
                Assert.Contains(method.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => StructuralInvokedName(i) == "ResolveCachedPublishRateHz");
            }
            var cachedMethod = Assert.Single(pubBaseConfiguration.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ResolveCachedPublishRateHz");
            var notEqualsChecks = cachedMethod.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Where(b => b.IsKind(SyntaxKind.NotEqualsExpression))
                .ToArray();
            AssertHasNotEqualsComparison(notEqualsChecks, "_cachedManagerPublishRateHz", "managerRateHz");
            AssertHasNotEqualsComparison(notEqualsChecks, "_cachedLocalPublishRateHz", "_publishRateHz");
            AssertHasNotEqualsComparison(notEqualsChecks, "_cachedPublishRateSource", "_publishRateSource");
            Assert.Contains(cachedMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherRatePolicy.Resolve");

            var onValidate = Assert.Single(pubBase.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnValidate");
            Assert.Contains(onValidate.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => StructuralInvokedName(i) == "InvalidatePublishRateCache");

            var fields = pubBase.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
            Assert.Contains(fields, f => f.Modifiers.Any(SyntaxKind.PrivateKeyword) && f.Declaration.Type.ToString() == "int" && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_lastEncodingFallbackWarningKey"));
            Assert.Contains(fields, f => f.Modifiers.Any(SyntaxKind.PrivateKeyword) && f.Declaration.Type.ToString() == "int" && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_lastEncodingMismatchWarningKey"));
            var warnFallback = Assert.Single(pubBase.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "WarnIfEncodingFallback");
            Assert.Contains(warnFallback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => StructuralInvokedName(i) == "EncodingWarningKey"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "resolution.Requested"
                     && i.ArgumentList.Arguments[1].ToString() == "resolution.Effective");
            var warnMismatch = Assert.Single(pubBase.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "WarnEncodingMismatch");
            Assert.Contains(warnMismatch.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => StructuralInvokedName(i) == "AttemptedEncodingWarningKey"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "attemptedEncoding");

            var hubRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub.cs");
            Assert.Contains(hubRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => NormalizeWs(f.Declaration.Type.ToString()) == "Dictionary<IFoxgloveLogSource, SourceState>");
            var hubScan = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/ScanningAndDiagnostics.cs");
            Assert.Contains(hubScan.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "Topics" && p.Type.ToString() == "FoxgloveLogTopicInfo[]");
            Assert.Contains(hubScan.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "Timers" && p.Type.ToString() == "FixedRatePublishState[]");

            var hubAdd = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/DeferredSourceChanges.cs");
            var addSourceNow = Assert.Single(hubAdd.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "AddSourceNow");
            var arrayCreates = addSourceNow.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Select(a => NormalizeWs(a.Type.ToString())).ToArray();
            Assert.Contains("FoxgloveLogTopicInfo[count]", arrayCreates);
            Assert.Contains("bool[count]", arrayCreates);
            Assert.Contains("FixedRatePublishState[count]", arrayCreates);

            var hubLifecycle = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/LifecycleAndRegistration.cs");
            var update = Assert.Single(hubLifecycle.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Update");
            var monoChecks = update.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Count(b => b.IsKind(SyntaxKind.IsExpression) && b.Right.ToString() == "MonoBehaviour")
                + update.DescendantNodes().OfType<IsPatternExpressionSyntax>()
                    .Count(p => p.Pattern.ToString().StartsWith("MonoBehaviour", StringComparison.Ordinal));
            Assert.True(monoChecks <= 1, "FoxgloveLogHub.Update must perform at most one direct MonoBehaviour type-test.");

            var hubPub = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/PublishingAndEncoding.cs");
            var tryScheduled = Assert.Single(hubPub.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryPublishScheduled");
            Assert.Contains(tryScheduled.ParameterList.Parameters,
                p => p.Type?.ToString() == "FoxgloveLogTopicInfo" && p.Identifier.ValueText == "info");
            Assert.Contains(tryScheduled.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "explicitTrigger" && a.Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(tryScheduled.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => StructuralInvokedName(i) == "FoxgloveLog_MarkPublished");
        }

        [Fact]
        public void Phase164_22HasherReuseCanonicalTypeAndLengthFirstWriteContracts()
        {
            var metaRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/TopicMetadataEmitter.cs");
            var metaFields = metaRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
            var gateField = AssertPrivateStaticReadOnlyField(metaFields, "Sha256Gate", "object");
            Assert.True(
                gateField.Initializer?.Value is ImplicitObjectCreationExpressionSyntax
                || (gateField.Initializer?.Value is ObjectCreationExpressionSyntax gateCreate
                    && gateCreate.Type.ToString() == "object"
                    && (gateCreate.ArgumentList?.Arguments.Count ?? 0) == 0),
                "Sha256Gate must be initialized with a new object().");
            var sharedShaField = AssertPrivateStaticReadOnlyField(metaFields, "SharedSha256", "SHA256");
            Assert.True(
                sharedShaField.Initializer?.Value is InvocationExpressionSyntax shaInit
                && shaInit.Expression.ToString() == "SHA256.Create"
                && shaInit.ArgumentList.Arguments.Count == 0,
                "SharedSha256 must be initialized via SHA256.Create().");
            var shaMethod = Assert.Single(metaRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Sha256Hex");
            var lockStmt = Assert.Single(shaMethod.DescendantNodes().OfType<LockStatementSyntax>(), l => l.Expression.ToString() == "Sha256Gate");
            Assert.Contains(lockStmt.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "SharedSha256.ComputeHash");
            var canonicalShape = Assert.Single(metaRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CanonicalTopicShape");
            Assert.Contains(canonicalShape.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "field.CanonicalType");

            var modelRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/Decomposed/TerunGenerationModel/GenerationModel.cs");
            var modelCtor = Assert.Single(modelRoot.DescendantNodes().OfType<ConstructorDeclarationSyntax>(), c => c.Identifier.ValueText == "TerunGenerationModel");
            Assert.Contains(modelCtor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Types" && a.Right.ToString() == "CopyTypes(types)");
            var fromMembers = Assert.Single(modelRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "FromMembers");
            Assert.Contains(fromMembers.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => StructuralInvokedName(i) == "GroupBy");
            Assert.Contains(fromMembers.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => StructuralInvokedName(i) == "OrderBy");
            Assert.Contains(fromMembers.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "TerunGenerationType");
            Assert.Contains(fromMembers.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "new TerunGenerationModel(types)");
            var copyTypes = Assert.Single(modelRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CopyTypes");
            Assert.Contains(copyTypes.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsOrderedMemberSelectorCall(i, "OrderBy", "DeclaringType", "StringComparer.Ordinal"));
            Assert.Contains(copyTypes.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "TerunGenerationType");
            Assert.Contains(copyTypes.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => StructuralInvokedName(i) == "AsReadOnly");

            var typeRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/Decomposed/TerunGenerationModel/GenerationType.cs");
            var typeCtor = Assert.Single(typeRoot.DescendantNodes().OfType<ConstructorDeclarationSyntax>(), c => c.Identifier.ValueText == "TerunGenerationType");
            var membersAssign = Assert.Single(typeCtor.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => a.Left.ToString() == "Members");
            var asReadOnlyCall = Assert.IsType<InvocationExpressionSyntax>(membersAssign.Right);
            Assert.Equal("AsReadOnly", StructuralInvokedName(asReadOnlyCall));
            var toListCall = Assert.IsType<InvocationExpressionSyntax>(Assert.IsType<MemberAccessExpressionSyntax>(asReadOnlyCall.Expression).Expression);
            Assert.Equal("ToList", StructuralInvokedName(toListCall));
            var thenByCanonical = Assert.IsType<InvocationExpressionSyntax>(Assert.IsType<MemberAccessExpressionSyntax>(toListCall.Expression).Expression);
            Assert.True(IsOrderedMemberSelectorCall(thenByCanonical, "ThenBy", "CanonicalType", "StringComparer.Ordinal"));
            var thenBySchema = Assert.IsType<InvocationExpressionSyntax>(Assert.IsType<MemberAccessExpressionSyntax>(thenByCanonical.Expression).Expression);
            Assert.True(IsOrderedMemberSelectorCall(thenBySchema, "ThenBy", "SchemaName", "StringComparer.Ordinal"));
            var thenByMember = Assert.IsType<InvocationExpressionSyntax>(Assert.IsType<MemberAccessExpressionSyntax>(thenBySchema.Expression).Expression);
            Assert.True(IsOrderedMemberSelectorCall(thenByMember, "ThenBy", "MemberName", "StringComparer.Ordinal"));
            var orderByTopic = Assert.IsType<InvocationExpressionSyntax>(Assert.IsType<MemberAccessExpressionSyntax>(thenByMember.Expression).Expression);
            Assert.True(IsOrderedMemberSelectorCall(orderByTopic, "OrderBy", "Topic", "StringComparer.Ordinal"));

            var memberRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/Decomposed/TerunGenerationModel/GenerationMember.cs");
            var toTopicMember = Assert.Single(memberRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ToTopicMember");
            Assert.Contains(toTopicMember.DescendantNodes().OfType<ArgumentSyntax>(), a => a.Expression.ToString() == "CanonicalType");

            var emitterRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/FoxgloveSourceEmitter.cs");
            var topicMemberClass = Assert.Single(emitterRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "TopicMember");
            var canonicalField = Assert.Single(
                topicMemberClass.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "CanonicalType"));
            Assert.Equal("string", canonicalField.Declaration.Type.ToString());
            Assert.True(canonicalField.Modifiers.Any(SyntaxKind.PublicKeyword), "TopicMember.CanonicalType must be public.");
            Assert.True(canonicalField.Modifiers.Any(SyntaxKind.ReadOnlyKeyword), "TopicMember.CanonicalType must be readonly.");
            Assert.False(canonicalField.Modifiers.Any(SyntaxKind.StaticKeyword), "TopicMember.CanonicalType must be an instance field.");

            var codegenRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            var writeIfChanged = Assert.Single(codegenRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "WriteSourceFileIfChanged");
            Assert.Contains(writeIfChanged.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "existing"
                     && v.Initializer?.Value is ObjectCreationExpressionSyntax fileInfoCreate
                     && fileInfoCreate.Type.ToString() == "FileInfo"
                     && fileInfoCreate.ArgumentList?.Arguments.Count == 1
                     && fileInfoCreate.ArgumentList.Arguments[0].Expression.ToString() == "path");
            var lenAndEq = Assert.Single(writeIfChanged.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition is BinaryExpressionSyntax b
                       && b.IsKind(SyntaxKind.LogicalAndExpression)
                       && b.Left.ToString() == "existing.Length == bytes.Length"
                       && b.Right.ToString() == "FileContentEquals(path, bytes)");
            Assert.NotNull(lenAndEq);
        }

        [Fact]
        public void Phase164_4AssetPoolParameterScratchAndServiceDrainContracts()
        {
            var assetRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            var tryResolve = Assert.Single(assetRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryResolve" && m.ParameterList.Parameters.Count == 5);
            Assert.Contains(tryResolve.ParameterList.Parameters,
                p => p.Modifiers.Any(SyntaxKind.OutKeyword) && p.Type?.ToString() == "string" && p.Identifier.ValueText == "registeredRoot");
            Assert.Contains(tryResolve.DescendantNodes().OfType<VariableDeclaratorSyntax>(), v => v.Identifier.ValueText == "bestPrefixLength");
            var tryRead = Assert.Single(assetRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryReadResolvedFile");
            Assert.Contains(tryRead.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Rent");
            Assert.Contains(tryRead.DescendantNodes().OfType<FinallyClauseSyntax>(),
                fin => fin.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Return"));

            var storeRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/FoxgloveParameterStore.cs");
            var normalize = Assert.Single(storeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryNormalizeValueForType");
            Assert.Contains(normalize.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "value.DeepClone");
            Assert.Contains(normalize.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "item.DeepClone");
            var getWireList = Assert.Single(storeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GetWireParameters"
                     && m.ParameterList.Parameters.Count == 1
                     && m.ParameterList.Parameters[0].Type?.ToString() == "IReadOnlyList<string>");
            Assert.DoesNotContain(getWireList.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "requestedNames");

            var sessionRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.cs");
            var sessionFields = sessionRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
            Assert.Contains(sessionFields, f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_parameterBroadcastSeen"));
            Assert.Contains(sessionFields, f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_parameterBroadcastNames"));

            var paramRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Parameters.cs");
            var setParams = Assert.Single(paramRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "HandleSetParameters");
            Assert.Contains(setParams.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "requestedNames");
            var broadcastParams = Assert.Single(paramRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BroadcastParameterValues");
            Assert.Contains(broadcastParams.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_parameterBroadcastSeen.Clear");

            var graphRoot = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/ConnectionGraphRegistry.cs");
            var copySubs = Assert.Single(graphRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CopySubscribersTo"
                     && m.Modifiers.Any(SyntaxKind.PublicKeyword)
                     && m.ReturnType.ToString() == "void"
                     && m.ParameterList.Parameters.Count == 1
                     && m.ParameterList.Parameters[0].Type?.ToString() == "List<uint>");
            Assert.Contains(copySubs.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "destination.Clear");
            var graphHandler = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionGraphHandler.cs");
            Assert.Contains(graphHandler.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_subscriberScratch"));
            var graphBroadcast = Assert.Single(graphHandler.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BroadcastUpdate");
            Assert.Contains(graphBroadcast.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_graph.CopySubscribersTo" && i.ArgumentList.Arguments[0].ToString() == "_subscriberScratch");

            var svcRegistry = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Services/FoxgloveServiceRegistry.cs");
            Assert.Contains(svcRegistry.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CopyPendingCallsTo"
                     && m.Modifiers.Any(SyntaxKind.PublicKeyword)
                     && m.ReturnType.ToString() == "void"
                     && m.ParameterList.Parameters.Count == 1
                     && m.ParameterList.Parameters[0].Type?.ToString() == "List<FoxgloveServiceCall>");
            Assert.Contains(svcRegistry.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "DrainCompletedTo"
                     && m.Modifiers.Any(SyntaxKind.PublicKeyword)
                     && m.ReturnType.ToString() == "void"
                     && m.ParameterList.Parameters.Count == 1
                     && m.ParameterList.Parameters[0].Type?.ToString() == "List<FoxgloveServiceCall>");
            var svcSession = ParseStructuralCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Services.cs");
            Assert.Contains(svcSession.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_services.CopyPendingCallsToInternal" && i.ArgumentList.Arguments[0].ToString() == "_pendingServiceCallsScratch");
            Assert.Contains(svcSession.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_services.DrainCompletedToInternal" && i.ArgumentList.Arguments[0].ToString() == "_completedServiceCallsScratch");
        }

        private static CompilationUnitSyntax ParseStructuralCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static VariableDeclaratorSyntax AssertPrivateStaticReadOnlyField(
            FieldDeclarationSyntax[] fields,
            string fieldName,
            string expectedType)
        {
            var field = Assert.Single(
                fields,
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
            Assert.True(field.Modifiers.Any(SyntaxKind.PrivateKeyword), fieldName + " must be private.");
            Assert.True(field.Modifiers.Any(SyntaxKind.StaticKeyword), fieldName + " must be static.");
            Assert.True(field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword), fieldName + " must be readonly.");
            Assert.Equal(expectedType, field.Declaration.Type.ToString());
            return Assert.Single(field.Declaration.Variables, v => v.Identifier.ValueText == fieldName);
        }

        private static void AssertHasNotEqualsComparison(
            BinaryExpressionSyntax[] expressions,
            string expectedLeft,
            string expectedRight)
        {
            Assert.Contains(
                expressions,
                b => b.Left.ToString() == expectedLeft && b.Right.ToString() == expectedRight);
        }

        private static bool IsOrderedMemberSelectorCall(
            InvocationExpressionSyntax call,
            string expectedMethod,
            string expectedMember,
            string expectedComparer)
        {
            return StructuralInvokedName(call) == expectedMethod
                   && call.ArgumentList.Arguments.Count == 2
                   && call.ArgumentList.Arguments[0].Expression is SimpleLambdaExpressionSyntax lambda
                   && lambda.ExpressionBody is MemberAccessExpressionSyntax access
                   && access.Expression is IdentifierNameSyntax target
                   && target.Identifier.ValueText == lambda.Parameter.Identifier.ValueText
                   && access.Name.Identifier.ValueText == expectedMember
                   && call.ArgumentList.Arguments[1].Expression.ToString() == expectedComparer;
        }

        private static string StructuralInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }

        private static string NormalizeWs(string value)
            => Regex.Replace(value ?? string.Empty, @"\s+", " ").Trim();
    }
}
