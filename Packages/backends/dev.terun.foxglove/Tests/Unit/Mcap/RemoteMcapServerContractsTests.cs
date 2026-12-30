// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Roslyn AST contracts for RemoteMcapHttpServer constructor cleanup, IsListeningAsync probe, and manifest timestamp bounds.

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class RemoteMcapServerContractsTests
    {
        [Fact]
        public void RemoteMcapServerStartupCleanupAndManifestTimestampGuardContractsHold()
        {
            var httpRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpServer.cs");
            var ctor = httpRoot.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single(c =>
                c.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && c.ParameterList.Parameters.Count == 1
                && c.ParameterList.Parameters[0].Type.ToString() == "RemoteMcapHttpOptions");
            Assert.True(ctor.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "stop"
                && v.Initializer != null
                && v.Initializer.Value is ObjectCreationExpressionSyntax oc
                && oc.Type.ToString() == "CancellationTokenSource"));
            Assert.True(HasInvocation(ctor, "stop.Dispose"));
            Assert.True(ctor.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>().Any(ca =>
                ca.Expression.ToString() == "listener"
                && ca.WhenNotNull.ToString() == ".Close()"));

            var isListeningAsync = httpRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "IsListeningAsync");
            Assert.True(isListeningAsync.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            Assert.True(isListeningAsync.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.True(isListeningAsync.Modifiers.Any(m => m.IsKind(SyntaxKind.AsyncKeyword)));
            Assert.Equal("Task<bool>", isListeningAsync.ReturnType.ToString());
            Assert.True(HasInvocation(isListeningAsync, "Task.WhenAny", "connect", "timeout"));

            var manifestRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapOfficialManifestSerializer.cs");
            Assert.True(manifestRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword))
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MaxDateTimeOffsetUnixSeconds")));
            Assert.True(manifestRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "seconds > MaxDateTimeOffsetUnixSeconds"));
        }

        private static bool HasInvocation(SyntaxNode scope, string target, params string[] expectedArgs)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == target
                && inv.ArgumentList.Arguments.Count == expectedArgs.Length
                && expectedArgs.Select((e, i) => inv.ArgumentList.Arguments[i].ToString() == e).All(x => x));

        private static SyntaxNode Parse(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }
    }
}
