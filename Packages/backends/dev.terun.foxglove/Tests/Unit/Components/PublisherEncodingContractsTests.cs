// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Components
// Purpose: Consolidated Components contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Components
{
    [Trait("Domain", "Components")]
    public sealed class PublisherEncodingContractsTests
    {
        [Fact]
        public void MsgPackChannelAndCompileSurfaceContracts()
        {
            var managerPub = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            Assert.Contains(managerPub.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && f.Declaration.Type.ToString() == "string"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MsgPackEncoding"
                        && IsStringLiteral(v.Initializer?.Value, "msgpack")));
            Assert.Contains(managerPub.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryPrepareMsgPackPublish");

            var publishCore = GetMethod(managerPub, "PublishMsgPackCore");
            Assert.Contains(publishCore.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "GetOrRegisterChannel"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "topic"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "MsgPackEncoding");
            Assert.Contains(publishCore.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_runtime.Publish"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "channelId"
                    && inv.ArgumentList.Arguments[1].Expression is BinaryExpressionSyntax coalesce
                    && coalesce.Kind() == SyntaxKind.CoalesceExpression
                    && coalesce.Left.ToString() == "payload"
                    && coalesce.Right.ToString() == "System.Array.Empty<byte>()"
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "logTimeNs");
            Assert.Contains(publishCore.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RecordPublishCadence"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "topic"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "MsgPackEncoding");

            var managerCh = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Channels.cs");
            Assert.Contains(managerCh.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && m.ReturnType.ToString() == "FoxgloveMsgPackChannel"
                    && m.Identifier.ValueText == "CreateMsgPackChannel"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "string"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "topic");
            var pubCh = GetMethod(managerCh, "PublishMsgPackChannel");
            Assert.Contains(pubCh.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RecordPublishCadence"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "topic"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "MsgPackEncoding");

            var msgPackCh = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/MsgPack/FoxgloveMsgPackChannel.cs");
            Assert.Contains(msgPackCh.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && c.Modifiers.Any(SyntaxKind.SealedKeyword)
                    && c.Identifier.ValueText == "FoxgloveMsgPackChannel");
            Assert.Contains(msgPackCh.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && m.ReturnType.ToString() == "void"
                    && m.Identifier.ValueText == "Log"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "FoxgloveMsgPackWriter"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "writer");

            var pubBase = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var pubBaseConfiguration = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs");
            Assert.Contains(pubBaseConfiguration.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && p.Modifiers.Any(SyntaxKind.VirtualKeyword)
                    && p.Type.ToString() == "bool"
                    && p.Identifier.ValueText == "SupportsMsgPackEncoding"
                    && p.ExpressionBody?.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(pubBase.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.ProtectedKeyword)
                    && m.ReturnType.ToString() == "void"
                    && m.Identifier.ValueText == "PublishMsgPack"
                    && m.ParameterList.Parameters.Count >= 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "byte[]");
            Assert.Contains(pubBase.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_manager.TryPrepareMsgPackPublish"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "this"
                    && inv.ArgumentList.Arguments[1].ToString() == "out channelId"
                    && inv.ArgumentList.Arguments[2].NameColon?.Name.Identifier.ValueText == "requireDemand"
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "true");

            var pubGeneric = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisher.cs");
            Assert.Contains(pubGeneric.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.ProtectedKeyword)
                    && m.Modifiers.Any(SyntaxKind.VirtualKeyword)
                    && m.ReturnType.ToString() == "byte[]"
                    && m.Identifier.ValueText == "CreateMsgPackPayload"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "TMessage"
                    && m.ExpressionBody?.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(pubGeneric.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                    && b.Kind() == SyntaxKind.EqualsExpression
                    && b.Left.ToString() == "resolution.Effective"
                    && b.Right.ToString() == "PublisherEffectiveEncoding.MsgPack"
                    && s.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.Expression.ToString() == "PublishMsgPack"
                            && inv.ArgumentList.Arguments.Count == 3
                            && inv.ArgumentList.Arguments[0].Expression.ToString() == "payload"
                            && inv.ArgumentList.Arguments[1].Expression.ToString() == "unixNs"
                            && inv.ArgumentList.Arguments[2].Expression.ToString() == "resolution"));

            var pubEncoding = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherEncoding.cs");

            var labels = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Shared/PublisherEncodingEditorLabels.cs");
            var labelStrings = GetStringLiterals(labels).ToList();
            Assert.Contains(labelStrings, s => s == "MsgPack");
            Assert.Contains(labelStrings, s => s.Contains("schemaless raw channel for custom clients", StringComparison.Ordinal));
            Assert.Contains(labelStrings, s => s.Contains("Foxglove Desktop does not currently parse or render live MsgPack panels", StringComparison.Ordinal));
            Assert.Contains(labels.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is GenericNameSyntax g
                    && g.Identifier.ValueText == "AssertLabelCount"
                    && g.TypeArgumentList.Arguments.Count == 1
                    && g.TypeArgumentList.Arguments[0].ToString() == "GlobalEncoding");
            Assert.Contains(labels.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is GenericNameSyntax g
                    && g.Identifier.ValueText == "AssertLabelCount"
                    && g.TypeArgumentList.Arguments.Count == 1
                    && g.TypeArgumentList.Arguments[0].ToString() == "PublisherEncodingOverride");

            AssertXmlCompileInclude(
                "Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props",
                "$(MSBuildThisFileDirectory)../Runtime/Schemas/MsgPack/FoxgloveMsgPackWriter.cs");

            var smoke = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/SchemalessMsgPackSmoke.cs");
            Assert.Contains(smoke.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "bool"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_publishContinuously"
                        && v.Initializer?.Value is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.FalseLiteralExpression)));
            Assert.Contains(smoke.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_allowUnsupportedLiveWebSocketPublish"));
            var smokeStrings = GetStringLiterals(smoke).ToList();
            Assert.Contains(smokeStrings, s => s.Contains("Foxglove Desktop does not currently parse MsgPack live WebSocket channels", StringComparison.Ordinal));
            Assert.Contains(smokeStrings, s => s.Contains("Enable unsupported live WebSocket publish", StringComparison.Ordinal));
        }

        private static void AssertXmlCompileInclude(string relativePath, string expectedInclude)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var doc = XDocument.Load(fullPath);
            Assert.Contains(doc.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), expectedInclude, StringComparison.Ordinal));
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
        }

        private static IEnumerable<string> GetStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

        private static bool IsStringLiteral(ExpressionSyntax expression, string expected)
            => expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static SyntaxNode ParseCSharp(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }
    }
}
