// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Editor
{
    [Trait("Domain", "Editor")]
    public sealed class InspectorCacheContractsTests
    {
        private static readonly string EditorEmitterRepoRoot = EditorEmitterFindRepoRoot();

        [Fact]
        public void InspectorEditorsCacheSerializedStateAndTypeLookups()
        {
            var cameraRoot = EditorEmitterParse("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            EditorEmitterAssertField(cameraRoot, "_manager", "SerializedProperty", SyntaxKind.PrivateKeyword, expectStatic: false, expectReadOnly: false);
            var cameraOnEnable = EditorEmitterFindMethod(cameraRoot, "OnEnable");
            Assert.True(cameraOnEnable.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Equal("void", cameraOnEnable.ReturnType.ToString());
            Assert.Empty(cameraOnEnable.ParameterList.Parameters);

            var cameraSectionsRoot = EditorEmitterParse("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs");
            EditorEmitterAssertLabelHelper(cameraSectionsRoot);

            var baseRoot = EditorEmitterParse("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxglovePublisherBaseEditor.cs");
            EditorEmitterAssertField(baseRoot, "_defaultProperties", "System.Collections.Generic.List<SerializedProperty>", SyntaxKind.PrivateKeyword, expectStatic: false, expectReadOnly: true);
            var baseOnEnable = EditorEmitterFindMethod(baseRoot, "OnEnable");
            Assert.True(EditorEmitterHasInvocation(baseOnEnable, "CacheDefaultProperties"));
            EditorEmitterAssertLabelHelper(baseRoot);

            var managerRoot = EditorEmitterParse("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            EditorEmitterAssertField(managerRoot, "TransportModeLabels", "string[]", SyntaxKind.PrivateKeyword, expectStatic: true, expectReadOnly: true);
            EditorEmitterAssertField(managerRoot, "_cachedRootCaFingerprint", "string", SyntaxKind.PrivateKeyword, expectStatic: false, expectReadOnly: false);
            var cachedFp = EditorEmitterFindMethod(managerRoot, "GetCachedRootCaFingerprint");
            Assert.True(cachedFp.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Equal("string", cachedFp.ReturnType.ToString());
            Assert.Single(cachedFp.ParameterList.Parameters);

            var mcapRoot = EditorEmitterParse("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var replayAutoPlay = EditorEmitterFindMethod(mcapRoot, "DrawReplayAutoPlayControl");
            Assert.True(replayAutoPlay.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "remoteFileServerEnabled"
                && v.Initializer != null
                && v.Initializer.Value.ToString() == "GetBool(\"_enableRemoteMcapFileServer\")"));
            var getBoolCalls = replayAutoPlay.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(inv => inv.Expression.ToString() == "GetBool"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "\"_enableRemoteMcapFileServer\"");
            Assert.Equal(1, getBoolCalls);

            var cameraInfoRoot = EditorEmitterParse("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");
            Assert.True(cameraInfoRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "ObjectFieldTypeCache")));
            var getObjectFieldType = EditorEmitterFindMethod(cameraInfoRoot, "GetObjectFieldType");
            Assert.True(getObjectFieldType.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ObjectFieldTypeCache.TryGetValue"));
            Assert.True(getObjectFieldType.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "ObjectFieldTypeCache[typeName]"));
        }

        [Fact]
        public void McapReplayPreflightDrawerContractsHold()
        {
            var replayDrawer = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/McapReplayPreflightDrawer.cs");
            Assert.Contains(replayDrawer.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "seen"
                    && v.Initializer?.Value is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "HashSet<string>");
            var drawerResolve = GetMethod(replayDrawer, "ResolveProjectPath");
            Assert.Contains(drawerResolve.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxgloveManagerEditor.ResolveProjectPath"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "path");
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static SyntaxNode ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), path: fullPath).GetRoot();
        }

        private static void EditorEmitterAssertLabelHelper(SyntaxNode root)
        {
            var label = EditorEmitterFindMethod(root, "Label");
            Assert.True(label.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.True(label.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.Equal("GUIContent", label.ReturnType.ToString());
            var param = Assert.Single(label.ParameterList.Parameters);
            Assert.Equal("string", param.Type.ToString());
            Assert.Equal("text", param.Identifier.ValueText);
        }

        private static FieldDeclarationSyntax EditorEmitterAssertField(
            SyntaxNode root, string fieldName, string typeName, SyntaxKind accessKind, bool expectStatic, bool expectReadOnly)
        {
            var field = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
            Assert.True(field.Modifiers.Any(m => m.IsKind(accessKind)));
            Assert.Equal(expectStatic, field.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.Equal(expectReadOnly, field.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)));
            Assert.DoesNotContain(field.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal(typeName, field.Declaration.Type.ToString());
            return field;
        }

        private static MethodDeclarationSyntax EditorEmitterFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool EditorEmitterHasInvocation(SyntaxNode scope, string target, params string[] expectedArgs)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == target
                && inv.ArgumentList.Arguments.Count == expectedArgs.Length
                && expectedArgs.Select((e, i) => inv.ArgumentList.Arguments[i].ToString() == e).All(x => x));

        private static SyntaxNode EditorEmitterParse(string relativePath)
        {
            var full = Path.Combine(EditorEmitterRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }

        private static string EditorEmitterFindRepoRoot()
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
