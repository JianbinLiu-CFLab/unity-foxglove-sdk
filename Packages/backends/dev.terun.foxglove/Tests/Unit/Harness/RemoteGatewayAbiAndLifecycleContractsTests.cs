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
    public sealed class RemoteGatewayAbiAndLifecycleContractsTests
    {
        private const string RgRoot = "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime";
        private static readonly string RgAbiRepoRoot = RgAbiFindRepoRoot();

        [Fact]
        public void NativeMethodsHandleCallbacksQueueAndLifecycleGateContractsHold()
        {
            var nativeRoot = RgAbiParse(RgRoot + "/Native/RemoteGatewayNativeMethods.cs");
            var libConst = nativeRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "LibraryName"));
            Assert.True(libConst.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && libConst.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword)));
            Assert.Equal("string", libConst.Declaration.Type.ToString());
            Assert.Equal("\"foxglove\"", libConst.Declaration.Variables.Single().Initializer.Value.ToString());

            var entryPoints = nativeRoot.DescendantNodes().OfType<AttributeSyntax>()
                .Where(a => a.Name.ToString() == "DllImport" && a.ArgumentList != null)
                .SelectMany(a => a.ArgumentList.Arguments)
                .Where(arg => arg.NameEquals != null && arg.NameEquals.Name.Identifier.ValueText == "EntryPoint")
                .Select(arg => arg.Expression is LiteralExpressionSyntax lit ? lit.Token.ValueText : string.Empty)
                .ToArray();
            foreach (var expected in new[]
            {
                "foxglove_gateway_start",
                "foxglove_gateway_stop",
                "foxglove_gateway_connection_status",
                "foxglove_gateway_sink_id",
                "foxglove_context_new",
                "foxglove_context_free",
                "foxglove_raw_channel_create",
                "foxglove_channel_log",
                "foxglove_channel_close",
                "foxglove_channel_free"
            })
            {
                Assert.Contains(expected, entryPoints);
            }

            foreach (var structName in new[] { "FoxgloveGatewayOptions", "FoxgloveGatewayCallbacks", "FoxgloveQosProfile" })
            {
                var st = nativeRoot.DescendantNodes().OfType<StructDeclarationSyntax>()
                    .Single(s => s.Identifier.ValueText == structName);
                Assert.True(st.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)));
                Assert.True(st.AttributeLists.SelectMany(al => al.Attributes).Any(a =>
                    a.Name.ToString() == "StructLayout"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Any(arg => arg.ToString() == "LayoutKind.Sequential")));
            }

            Assert.True(nativeRoot.DescendantNodes().OfType<EnumDeclarationSyntax>()
                .Any(e => e.Identifier.ValueText == "FoxgloveConnectionStatus"
                    && e.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))));
            Assert.True(nativeRoot.DescendantNodes().OfType<EnumDeclarationSyntax>()
                .Any(e => e.Identifier.ValueText == "FoxgloveError"
                    && e.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))));
            var relEnum = nativeRoot.DescendantNodes().OfType<EnumDeclarationSyntax>()
                .Single(e => e.Identifier.ValueText == "FoxgloveReliability");
            Assert.True(relEnum.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)));
            Assert.Equal("byte", relEnum.BaseList.Types.Single().Type.ToString());

            foreach (var methodName in new[] { "GatewayConnectionStatus", "GatewaySinkId" })
            {
                var m = nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(x => x.Identifier.ValueText == methodName
                        && x.Modifiers.Any(mod => mod.IsKind(SyntaxKind.ExternKeyword)));
                Assert.Single(m.ParameterList.Parameters);
                Assert.Equal("RemoteGatewayHandle", m.ParameterList.Parameters[0].Type.ToString());
                Assert.Equal("gateway", m.ParameterList.Parameters[0].Identifier.ValueText);
            }

            var handleRoot = RgAbiParse(RgRoot + "/Native/RemoteGatewayHandle.cs");
            var handleCls = handleRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "RemoteGatewayHandle");
            Assert.True(handleCls.BaseList.Types.Any(t => t.Type.ToString() == "SafeHandleZeroOrMinusOneIsInvalid"));
            var release = RgAbiFindMethod(handleCls, "ReleaseHandle");
            Assert.True(release.Modifiers.Any(m => m.IsKind(SyntaxKind.ProtectedKeyword))
                && release.Modifiers.Any(m => m.IsKind(SyntaxKind.OverrideKeyword)));
            Assert.Equal("bool", release.ReturnType.ToString());
            Assert.True(release.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_stop"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "handle"));
            Assert.True(release.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "handle"
                    && a.Right.ToString() == "IntPtr.Zero"));
            Assert.True(handleCls.DescendantNodes().OfType<QualifiedNameSyntax>()
                .Any(q => q.ToString() == "RemoteGatewayNativeMethods.FoxgloveConnectionStatus"));
            Assert.True(handleCls.DescendantNodes().OfType<QualifiedNameSyntax>()
                .Any(q => q.ToString() == "RemoteGatewayNativeMethods.FoxgloveError"));
            Assert.True(handleCls.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_connectionStatus"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "this"));
            Assert.True(handleCls.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_sinkId"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "this"));
            Assert.True(handleCls.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => b.IsKind(SyntaxKind.LogicalOrExpression)
                    && b.Left.ToString() == "IsClosed"
                    && b.Right.ToString() == "IsInvalid"));
            Assert.True(handleCls.DescendantNodes().OfType<CatchClauseSyntax>()
                .Any(c => c.Declaration != null && c.Declaration.Type.ToString() == "ObjectDisposedException"));

            var cbRoot = RgAbiParse(RgRoot + "/Native/RemoteGatewayCallbacks.cs");
            Assert.True(cbRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "GCHandle.Alloc"));
            Assert.True(cbRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "GCHandle.FromIntPtr"));
            Assert.True(cbRoot.DescendantNodes().OfType<AttributeSyntax>()
                .Any(a => a.Name.ToString() == "MonoPInvokeCallback"));
            Assert.True(cbRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "RemoteGatewayEventQueue"));
            Assert.True(cbRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_queue.TryEnqueue"));
            Assert.NotNull(RgAbiFindMethod(cbRoot, "OnConnectionStatusChanged"));
            Assert.NotNull(RgAbiFindMethod(cbRoot, "OnMessageData"));

            var queueRoot = RgAbiParse(RgRoot + "/RemoteGatewayEventQueue.cs");
            Assert.True(queueRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_capacity")));
            Assert.NotNull(RgAbiFindMethod(queueRoot, "TryEnqueue"));
            var statusFactory = RgAbiFindMethod(queueRoot, "ConnectionStatusChanged");
            Assert.True(statusFactory.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                && statusFactory.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.Equal("RemoteGatewayEvent", statusFactory.ReturnType.ToString());

            var gateRoot = RgAbiParse(RgRoot + "/RemoteGatewayLifecycleGate.cs");
            Assert.True(gateRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "Application.quitting"));
            Assert.True(gateRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "AssemblyReloadEvents.beforeAssemblyReload"));
            Assert.True(gateRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "EditorApplication.isCompiling"));
            Assert.NotNull(RgAbiFindMethod(gateRoot, "CanStartNativeGateway"));
            Assert.NotNull(RgAbiFindMethod(gateRoot, "CanStopNativeGateway"));
        }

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
