// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Components
// Purpose: Structural contracts for Unity MonoBehaviour publishers and channels not compiled in default .NET xUnit.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Components
{
    public sealed class PublisherContractTests
    {
        private static readonly string[] UnityEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
        };

        [Fact]
        public void SystemInfoPublisherUnityComponentContractsHold()
        {
            var publisher = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs",
                UnityEditorSymbols);
            var cls = publisher.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxgloveSystemInfoPublisher");
            Assert.NotNull(cls.BaseList);
            Assert.Contains(cls.BaseList.Types, t => t.Type.ToString() == "FoxglovePublisherBase");

            var reset = LocateMethod(cls, "Reset");
            Assert.Contains(reset.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_topic" && ExtractLiteral(a.Right) == "/sysinfo");

            var supportsProto = cls.Members.OfType<PropertyDeclarationSyntax>()
                .First(p => p.Identifier.ValueText == "SupportsProtobufEncoding");
            Assert.NotNull(supportsProto.ExpressionBody);
            Assert.Equal("false", supportsProto.ExpressionBody.Expression.ToString());

            var onValidate = LocateMethod(cls, "OnValidate");
            Assert.Contains(onValidate.Modifiers, m => m.IsKind(SyntaxKind.ProtectedKeyword));
            Assert.Contains(onValidate.Modifiers, m => m.IsKind(SyntaxKind.OverrideKeyword));
            Assert.Contains(onValidate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "base.OnValidate" && i.ArgumentList.Arguments.Count == 0);

            var maxRateVar = cls.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == "MaxPublishRateHz");
            var maxRateDecl = (FieldDeclarationSyntax)maxRateVar.Parent.Parent;
            Assert.Contains(maxRateDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(maxRateDecl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("float", maxRateDecl.Declaration.Type.ToString());
            Assert.Equal("5f", maxRateVar.Initializer.Value.ToString());

            Assert.Contains(cls.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Mathf.Min"
                     && i.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "MaxPublishRateHz"));

            var dto = publisher.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxgloveSystemInfoMessage");
            Assert.Contains(dto.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "FoxgloveSchema"
                     && a.ArgumentList != null
                     && a.ArgumentList.Arguments.Count == 1
                     && ExtractLiteral(a.ArgumentList.Arguments[0].Expression) == "unity2foxglove.SystemInfo");

            var jsonPropNames = dto.Members.OfType<PropertyDeclarationSyntax>()
                .SelectMany(p => p.AttributeLists.SelectMany(al => al.Attributes))
                .Where(a => a.Name.ToString() == "JsonProperty" && a.ArgumentList != null && a.ArgumentList.Arguments.Count == 1)
                .Select(a => ExtractLiteral(a.ArgumentList.Arguments[0].Expression))
                .ToList();
            foreach (var field in new[]
                     {
                         "timestamp", "frameTimeMs", "fps", "gcMemoryMB", "monoUsedMemoryMB",
                         "totalAllocatedMemoryMB", "totalReservedMemoryMB", "systemMemorySizeMB",
                         "processorCount", "processorType", "graphicsDeviceName",
                         "graphicsMemorySizeMB", "platform", "unityVersion"
                     })
            {
                Assert.Contains(field, jsonPropNames);
            }
        }

        [Fact]
        public void PublisherBaseLifecycleRateCacheAndWarningContractsHold()
        {
            var pubBase = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs",
                UnityEditorSymbols);
            var pubBaseConfiguration = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs",
                UnityEditorSymbols);

            var onEnable = LocateMethod(pubBase, "OnEnable");
            var assigns = onEnable.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression))
                .ToList();
            Assert.Contains(assigns, a => a.Left.ToString() == "_publishRateState" && a.Right.ToString() == "default");
            Assert.Contains(assigns, a => a.Left.ToString() == "_lastEncodingFallbackWarningKey" && a.Right.ToString() == "0");
            Assert.Contains(assigns, a => a.Left.ToString() == "_lastEncodingMismatchWarningKey" && a.Right.ToString() == "0");
            Assert.Contains(assigns, a => a.Left.ToString() == "_lastPublishTopicWarningKey" && a.Right.ToString() == "null");
            Assert.Contains(assigns, a => a.Left.ToString() == "_lastOrdinaryTransportWarningKey" && a.Right.ToString() == "null");

            var effectiveProp = Assert.Single(pubBaseConfiguration.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "EffectivePublishRateHz");
            Assert.Equal("ResolvePublishRateHz()", effectiveProp.ExpressionBody?.Expression.ToString());
            foreach (var cadenceName in new[] { "ShouldPublishNow", "ShouldPublishNowFixed" })
            {
                var method = LocateMethod(pubBase, cadenceName);
                Assert.Contains(method.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => InvokedName(i) == "ResolveCachedPublishRateHz");
            }

            var cachedMethod = LocateMethod(pubBaseConfiguration, "ResolveCachedPublishRateHz");
            var notEqualsChecks = cachedMethod.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Where(b => b.IsKind(SyntaxKind.NotEqualsExpression))
                .ToArray();
            Assert.Contains(notEqualsChecks, b => b.Left.ToString() == "_cachedManagerPublishRateHz" && b.Right.ToString() == "managerRateHz");
            Assert.Contains(notEqualsChecks, b => b.Left.ToString() == "_cachedLocalPublishRateHz" && b.Right.ToString() == "_publishRateHz");
            Assert.Contains(notEqualsChecks, b => b.Left.ToString() == "_cachedPublishRateSource" && b.Right.ToString() == "_publishRateSource");
            Assert.Contains(cachedMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PublisherRatePolicy.Resolve");

            var onValidate = LocateMethod(pubBase, "OnValidate");
            Assert.Contains(onValidate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => InvokedName(i) == "InvalidatePublishRateCache");

            var warnFallback = LocateMethod(pubBase, "WarnIfEncodingFallback");
            Assert.Contains(warnFallback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => InvokedName(i) == "EncodingWarningKey"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "resolution.Requested"
                     && i.ArgumentList.Arguments[1].ToString() == "resolution.Effective");

            var warnMismatch = LocateMethod(pubBase, "WarnEncodingMismatch");
            Assert.Contains(warnMismatch.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => InvokedName(i) == "AttemptedEncodingWarningKey"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "attemptedEncoding");

            var genericPub = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisher.cs",
                UnityEditorSymbols);
            Assert.Contains(genericPub.DescendantNodes().OfType<IfStatementSyntax>(), i =>
                i.Condition.ToString() == "!_warnedMissingMsgPackPayload"
                && i.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression.ToString() == "Debug.LogWarning"
                    && inv.ArgumentList.Arguments.Any(a =>
                        a.Expression is InterpolatedStringExpressionSyntax interp
                        && interp.Contents.OfType<InterpolatedStringTextSyntax>()
                            .Any(t => t.TextToken.ValueText.IndexOf("selected MsgPack encoding but did not provide a MessagePack payload", StringComparison.Ordinal) >= 0))));

            var jsonChan = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/Channels/FoxgloveJsonChannel.cs",
                UnityEditorSymbols);
            Assert.Contains(jsonChan.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc
                     && oc.Type.ToString() == "ArgumentNullException"
                     && oc.ArgumentList != null
                     && oc.ArgumentList.Arguments.ToString() == "nameof(manager)");
        }

        private static CompilationUnitSyntax ParseWithSymbols(string relativePath, string[] symbols)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath)),
                CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)).GetCompilationUnitRoot();

        private static MethodDeclarationSyntax LocateMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);

        private static string ExtractLiteral(ExpressionSyntax expression)
        {
            var literal = Assert.IsType<LiteralExpressionSyntax>(expression);
            Assert.True(literal.IsKind(SyntaxKind.StringLiteralExpression));
            return literal.Token.ValueText;
        }

        private static string InvokedName(InvocationExpressionSyntax call)
            => call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
    }
}
