// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Domain", "Architecture")]
    public sealed class RemoteGatewayRuntimeContractsTests
    {
        [Fact]
        public void MirrorSinkRegistryControllerAndCapabilityContractsHold()
        {
            var sinkRoot = RgAbiParse(RgRoot + "/RemoteGatewayMirrorSink.cs");
            var sinkCls = sinkRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "RemoteGatewayMirrorSink");
            Assert.True(sinkCls.BaseList.Types.Any(t => t.Type.ToString() == "IFoxgloveMirrorSink"));
            Assert.True(sinkCls.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "RemoteGatewayChannelRegistry"));
            Assert.NotNull(RgAbiFindMethod(sinkCls, "HasChannelDemand"));
            Assert.NotNull(RgAbiFindMethod(sinkCls, "RegisterChannel"));
            Assert.NotNull(RgAbiFindMethod(sinkCls, "Publish"));
            Assert.True(sinkCls.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Any(p => p.Identifier.ValueText == "MirroredMessageCount"));
            Assert.True(sinkCls.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Any(p => p.Identifier.ValueText == "DroppedMessageCount"));

            var mgrPubRoot = RgAbiParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            Assert.True(mgrPubRoot.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Any(u => u.Name.ToString() == "Unity.FoxgloveSDK.Core"));
            var setSink = RgAbiFindMethod(mgrPubRoot, "SetMirrorSink");
            Assert.True(setSink.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            Assert.Equal("void", setSink.ReturnType.ToString());
            Assert.Single(setSink.ParameterList.Parameters);
            Assert.Equal("IFoxgloveMirrorSink", setSink.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("sink", setSink.ParameterList.Parameters[0].Identifier.ValueText);
            var getSink = RgAbiFindMethod(mgrPubRoot, "GetMirrorSink");
            Assert.True(getSink.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            Assert.Equal("IFoxgloveMirrorSink", getSink.ReturnType.ToString());
            Assert.Empty(getSink.ParameterList.Parameters);

            var regRoot = RgAbiParse(RgRoot + "/RemoteGatewayChannelRegistry.cs");
            foreach (var call in new[]
            {
                "RemoteGatewayNativeMethods.RawChannelCreate",
                "RemoteGatewayNativeMethods.ChannelLog",
                "RemoteGatewayNativeMethods.ChannelClose",
                "RemoteGatewayNativeMethods.ChannelFree",
                "Convert.FromBase64String",
                "GCHandle.Alloc"
            })
            {
                Assert.True(regRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == call), "Missing call: " + call);
            }
            Assert.True(regRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Any(p => p.Identifier.ValueText == "GatewaySinkId"));
            Assert.True(regRoot.DescendantNodes().OfType<QualifiedNameSyntax>()
                .Any(q => q.ToString() == "RemoteGatewayNativeMethods.FoxgloveSchema"));

            var ctrlRoot = RgAbiParse(RgRoot + "/FoxgloveRemoteGatewayController.cs");
            var enableField = ctrlRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_enableRemoteGateway"));
            Assert.True(enableField.AttributeLists.SelectMany(al => al.Attributes)
                .Any(a => a.Name.ToString() == "SerializeField"));
            Assert.True(enableField.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(enableField.Modifiers, m =>
                m.IsKind(SyntaxKind.ReadOnlyKeyword)
                || m.IsKind(SyntaxKind.ConstKeyword)
                || m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("bool", enableField.Declaration.Type.ToString());
            var enableVar = enableField.Declaration.Variables
                .Single(v => v.Identifier.ValueText == "_enableRemoteGateway");
            Assert.True(enableVar.Initializer == null
                || enableVar.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression),
                "Remote Gateway must be disabled by default.");
            Assert.True(ctrlRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText == "FOXGLOVE_DEVICE_TOKEN"));
            Assert.True(ctrlRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("Foxglove Cloud", StringComparison.Ordinal)));
            Assert.True(ctrlRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "EditorUserSettings"));
            Assert.True(ctrlRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "SetMirrorSink"));
            Assert.True(ctrlRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "RemoteGatewayLifecycleGate.CanStartNativeGateway"));
            Assert.True(ctrlRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "RemoteGatewayLifecycleGate.CanStopNativeGateway"));
            var stopGw = RgAbiFindMethod(ctrlRoot, "StopGateway");
            Assert.True(stopGw.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_connectionStatus"
                    && a.Right.ToString() == "\"ShuttingDown\""));
            Assert.True(stopGw.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_connectionStatus"
                    && a.Right.ToString() == "\"Shutdown\""));

            var capRoot = RgAbiParse(RgRoot + "/RemoteGatewayCapabilityPolicy.cs");
            var v1Flag = capRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "V1CapabilityFlags"));
            Assert.Equal("0", v1Flag.Declaration.Variables.Single().Initializer.Value.ToString());
            var createCaps = RgAbiFindMethod(capRoot, "CreateOutboundOnlyCapabilities");
            Assert.True(createCaps.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.Left.ToString() == "Flags" && a.Right.ToString() == "V1CapabilityFlags"));
        }

        private const string RgRoot = "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime";
        private static readonly string RgAbiRepoRoot = RgAbiFindRepoRoot();

        private static MethodDeclarationSyntax RgAbiFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode RgAbiParse(string relativePath)
        {
            var full = Path.Combine(RgAbiRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            var opts = CSharpParseOptions.Default
                .WithLanguageVersion(LanguageVersion.CSharp9)
                .WithPreprocessorSymbols("UNITY_EDITOR");
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full), opts).GetRoot();
        }

        private static string RgAbiFindRepoRoot()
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
