// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class PackageMetaAndRuntimeDefineContractsTests
    {
        private static readonly string PkgMetaDefineRepoRoot = PkgMetaDefineFindRepoRoot();

        [Fact]
        public void JazzyTransformAndSupportCachesStayReusable()
        {
            var tfRoot = PkgMetaDefineParse("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Transformations.cs");
            PkgMetaDefineAssertStaticReadOnlyField(tfRoot, "Unity2RosMatrix", "Matrix4x4");
            var ros2Unity = PkgMetaDefineAssertStaticReadOnlyField(tfRoot, "Ros2UnityMatrix", "Matrix4x4");
            Assert.Equal("Unity2RosMatrix.inverse", ros2Unity.Declaration.Variables.Single(v => v.Identifier.ValueText == "Ros2UnityMatrix").Initializer?.Value.ToString());
            var unity2RosMethod = PkgMetaDefineFindMethod(tfRoot, "Unity2RosMatrix4x4");
            Assert.True(unity2RosMethod.DescendantNodes().OfType<ReturnStatementSyntax>()
                .Any(r => r.Expression?.ToString() == "Unity2RosMatrix"));

            var ros2Root = PkgMetaDefineParse("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            PkgMetaDefineAssertStaticReadOnlyField(ros2Root, "supportedVersionsOrdered", "string[]", SyntaxKind.PrivateKeyword);
            PkgMetaDefineAssertStaticReadOnlyField(ros2Root, "supportedVersions", "HashSet<string>", SyntaxKind.PrivateKeyword);
            PkgMetaDefineAssertStaticReadOnlyField(ros2Root, "supportedVersionsString", "string", SyntaxKind.PrivateKeyword);
            var checkSupport = PkgMetaDefineFindMethod(ros2Root, "CheckROSSupport");
            Assert.True(checkSupport.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "supportedVersionsString"));
            Assert.True(checkSupport.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "supportedVersions.Contains"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "ros2Codename"));
        }

        [Fact]
        public void Ros2ForUnityDefinesDocsAndContextCommentsHold()
        {
            using (var asmdef = JsonDocument.Parse(PkgMetaDefineReadText("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef")))
            {
                var defines = asmdef.RootElement.GetProperty("defineConstraints").EnumerateArray().Select(d => d.GetString()).ToArray();
                Assert.True(defines.Any(d => string.Equals(d, "UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal)));
                var refs = asmdef.RootElement.GetProperty("references").EnumerateArray().Select(r => r.GetString()).ToArray();
                Assert.True(refs.Any(r => string.Equals(r, "Unity2Foxglove.Ros2ForUnity.Runtime", StringComparison.Ordinal)));
            }

            var installerRoot = PkgMetaDefineParse("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeDefineInstaller.cs", "UNITY_EDITOR");
            Assert.True(installerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "Ros2ForUnityRuntimeSelection.GetStatus"
                    && inv.ArgumentList.Arguments.Count == 0));
            Assert.True(installerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "EnsureSymbol"
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].ToString() == "parts"
                && inv.ArgumentList.Arguments[1].ToString() == "Ros2ForUnityRuntimeSelection.BaseCompileSymbol"));

            var discoveryRoot = PkgMetaDefineParse("Packages/dev.unity2foxglove.ros2forunity/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Discovery.cs", "UNITY_EDITOR");
            Assert.NotNull(PkgMetaDefineFindMethod(discoveryRoot, "DiscoverCandidateRuntimes"));
            var selectionRoot = PkgMetaDefineParse("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs", "UNITY_EDITOR");
            Assert.NotNull(PkgMetaDefineFindMethod(selectionRoot, "SwitchActiveRuntimePackage"));

            var ifaceRoot = PkgMetaDefineParse("Packages/dev.unity2foxglove.ros2forunity/Runtime/IUnity2FoxgloveRos2Context.cs");
            Assert.Contains("Null or whitespace node names must be normalized", PkgMetaDefineGatherComments(ifaceRoot), StringComparison.Ordinal);

            var unavailableRoot = PkgMetaDefineParse("Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2FoxgloveRos2UnavailableContext.cs");
            Assert.Contains("Unavailable subscriptions preserve the topic but intentionally do not invoke callbacks", PkgMetaDefineGatherComments(unavailableRoot), StringComparison.Ordinal);
        }

        [Fact]
        public void GeneratedProtoAsmdefMetaAndEditorContractsHold()
        {
            using (var protoAsmdef = JsonDocument.Parse(PkgMetaDefineReadText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Unity.FoxgloveSDK.Proto.asmdef")))
            {
                var refs = protoAsmdef.RootElement.GetProperty("references").EnumerateArray().Select(r => r.GetString()).ToArray();
                Assert.Contains("Unity.FoxgloveSDK", refs);
                Assert.Contains("Unity.FoxgloveSDK.Proto.Generated", refs);
            }

            var ros2GenRoot = PkgMetaDefineParse("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedDeserializers.g.cs");
            Assert.True(ros2GenRoot.DescendantNodes().OfType<AliasQualifiedNameSyntax>()
                .Any(a => a.Alias.Identifier.ValueText == "global"
                    && a.Name.Identifier.ValueText == "Foxglove"
                    && a.Parent is QualifiedNameSyntax));

            foreach (var metaRel in new[]
                     {
                         "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/McapRos2CdrTypedDecoderFactory.cs.meta",
                         "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgePublisher.cs.meta"
                     })
            {
                var lines = PkgMetaDefineReadText(metaRel).Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                Assert.True(lines.Any(l => string.Equals(l, "MonoImporter:", StringComparison.Ordinal)));
            }

            var managerRoot = PkgMetaDefineParse("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var onDisable = PkgMetaDefineFindMethod(managerRoot, "OnDisable");
            Assert.True(onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_mcapReplayPreflight.Dispose"
                    && inv.ArgumentList.Arguments.Count == 0));

            using (var editorAsmdef = JsonDocument.Parse(PkgMetaDefineReadText("Packages/dev.unity2foxglove.sdk/Editor/Unity.FoxgloveSDK.Editor.asmdef")))
            {
                var refs = editorAsmdef.RootElement.GetProperty("references").EnumerateArray().Select(r => r.GetString()).ToArray();
                Assert.Contains("Unity.FoxgloveSDK.Proto.Generated", refs);
            }

            var camEditorRoot = PkgMetaDefineParse("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            Assert.True(camEditorRoot.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == "Provider Payload"));
        }

        private static FieldDeclarationSyntax PkgMetaDefineAssertStaticReadOnlyField(
            SyntaxNode root, string fieldName, string typeName, SyntaxKind? accessKind = null)
        {
            var field = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
            if (accessKind.HasValue)
                Assert.True(field.Modifiers.Any(m => m.IsKind(accessKind.Value)));
            Assert.True(field.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.True(field.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)));
            Assert.Equal(typeName, field.Declaration.Type.ToString());
            return field;
        }

        private static MethodDeclarationSyntax PkgMetaDefineFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static string PkgMetaDefineGatherComments(SyntaxNode node)
            => string.Join("\n", node.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));

        private static SyntaxNode PkgMetaDefineParse(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(PkgMetaDefineReadText(relativePath), options).GetRoot();
        }

        private static string PkgMetaDefineReadText(string relativePath)
        {
            var full = Path.Combine(PkgMetaDefineRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string PkgMetaDefineFindRepoRoot()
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
