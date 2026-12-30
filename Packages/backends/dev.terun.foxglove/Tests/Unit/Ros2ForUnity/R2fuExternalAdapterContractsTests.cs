// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and csproj XML structural contracts for Phase 110 external adapter and Phase 165 native bridge hot-path lifecycle.

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
        public sealed class R2fuExternalAdapterContractsTests
    {
        private const string OptionalPackage = "Packages/ros2/dev.terun.ros2.native";

        private const string SamplePath = OptionalPackage + "/Samples~/ROS2 For Unity External Adapter";

        private const string NativeDir = OptionalPackage + "/Runtime/Native";

        private static readonly string[] SubscriptionHubFiles =
        {
            NativeDir + "/Terun/TerunRos2SubscriptionHub.cs",
            NativeDir + "/Terun/Decomposed/TerunRos2SubscriptionHub/TerunRos2SubscriptionHub.Scanning.cs",
            NativeDir + "/Terun/Decomposed/TerunRos2SubscriptionHub/TerunRos2SubscriptionHub.Lifecycle.cs",
            NativeDir + "/Terun/Decomposed/TerunRos2SubscriptionHub/TerunRos2SubscriptionHub.Bindings.cs",
        };

        [Fact]
        public void ExternalAdapterContractsHold()
        {
            var factoryRoot = ParseCSharp(SamplePath + "/Ros2ForUnityExternalContextFactory.cs", ParseMode.WindowsEditor);
            var factoryClass = GetClass(factoryRoot, "Ros2ForUnityExternalContextFactory");
            var factoryCreate = GetMethod(factoryClass, "Create");
            Assert.Contains(factoryCreate.ParameterList.Parameters, p => p.Type?.ToString() == "GameObject" && p.Identifier.ValueText == "host");
            Assert.Contains(factoryCreate.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "Ros2ForUnityExternalContext" && oc.ArgumentList?.Arguments.Count == 1);

            var ctxRoot = ParseCSharp(SamplePath + "/Ros2ForUnityExternalContext.cs", ParseMode.WindowsEditor);
            Assert.Contains(ctxRoot.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                     && b.Left is TypeOfExpressionSyntax tl && tl.Type.ToString() == "T"
                     && b.Right is TypeOfExpressionSyntax tr && tr.Type.ToString() == "std_msgs.msg.String");
            AssertHasStringLiteralContaining(ctxRoot, "Unsupported ROS2 message type");
            AssertGenericInvocation(ctxRoot, "GetComponent", "ROS2UnityComponent");
            AssertGenericInvocation(ctxRoot, "AddComponent", "ROS2UnityComponent");
            AssertInvokedMethod(ctxRoot, "Ok");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_ros2Unity.CreateNode" && i.ArgumentList.Arguments.Single().ToString() == "normalizedName");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<WhileStatementSyntax>(),
                w => w.Condition is BinaryExpressionSyntax b
                     && b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                     && b.Left.ToString() == "_pending.Count"
                     && b.Right.ToString() == "MaxPendingCallbacks");
            AssertIdentifierToken(ctxRoot, "_droppedCallbacks");
            AssertIdentifierToken(ctxRoot, "_ownsRos2UnityComponent");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "UnityEngine.Object.Destroy" && i.ArgumentList.Arguments.Single().ToString() == "_ros2Unity");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrainPendingCallbacks");

            foreach (var sampleFile in new[]
                     {
                         SamplePath + "/Ros2ForUnityExternalContextFactory.cs",
                         SamplePath + "/Ros2ForUnityExternalContext.cs",
                         SamplePath + "/Ros2ForUnityStringPublishSample.cs",
                     })
            {
                foreach (var disabledMode in new[] { ParseMode.NoDefine, ParseMode.WindowsEditorNoRos2, ParseMode.WindowsPlayerNoRos2 })
                {
                    var disabledRoot = ParseCSharp(sampleFile, disabledMode);
                    foreach (var token in new[] { "ROS2", "ROS2UnityComponent", "ROS2Node", "IPublisher", "ISubscription", "std_msgs", "ros2cs" })
                        AssertNoIdentifierToken(disabledRoot, token);
                }
            }

            var smokeRoot = ParseCSharp(SamplePath + "/Ros2ForUnityStringPublishSample.cs", ParseMode.WindowsEditor);
            var smokePlayer = ParseCSharp(SamplePath + "/Ros2ForUnityStringPublishSample.cs", ParseMode.WindowsPlayer);
            AssertNoIdentifierToken(smokeRoot, "SpinOnce");
            AssertNoIdentifierToken(smokeRoot, "QualityOfServiceProfile");
            AssertNoIdentifierToken(smokePlayer, "SpinOnce");
            AssertNoIdentifierToken(smokePlayer, "QualityOfServiceProfile");
            var smokeClass = GetClass(smokeRoot, "Ros2ForUnityStringPublishSample");
            AssertConstString(smokeClass, "NodeName", "unity2foxglove_ros2forunity_string_smoke");
            AssertConstString(smokeClass, "OutTopic", "/unity2foxglove/ros2forunity/string/out");
            AssertConstString(smokeClass, "InTopic", "/unity2foxglove/ros2forunity/string/in");
            AssertConstString(smokeClass, "LogPrefix", "[Ros2ForUnityStringSmoke] ");
            AssertHasStringLiteralContaining(smokeClass, "unity2foxglove string tick ");
            AssertHasStringLiteralContaining(smokeClass, "received: ");
            foreach (var field in new[] { "_publishedCount", "_receivedCount", "_lastReceived", "_lastError", "_statusMessage" })
                AssertFieldExists(smokeClass, field);

            Assert.Contains(smokeClass.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString() == "InspectorName"
                     && a.ArgumentList?.Arguments.Count == 1
                     && a.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "Use Direct Runtime");
            Assert.NotNull(GetMethod(smokeClass, "QueueDirectStringReceived"));
            Assert.NotNull(GetMethod(smokeClass, "DrainDirectReceived"));
            Assert.NotNull(GetMethod(smokeClass, "RecordReceived"));
            Assert.Contains(smokeClass.DescendantNodes().OfType<GenericNameSyntax>(), g => g.Identifier.ValueText == "Queue");
            Assert.Contains(GetMethod(smokeClass, "EnsureEndpoints").DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "CreateNode")
                     && i.ArgumentList.Arguments.Single().ToString() == "NormalizeName(_nodeName, NodeName)");

            AssertSubscriptionBeforePublisher(GetMethod(smokeClass, "EnsureDirectEndpoints"), "_directRos2Node", "_directSubscription", "_directPublisher", "std_msgs.msg.String");
            AssertSubscriptionBeforePublisher(GetMethod(smokeClass, "EnsureEndpoints"), "_node", "_subscription", "_publisher", "std_msgs.msg.String");

            var installerRoot = ParseCSharp(OptionalPackage + "/Editor/Ros2ForUnityRuntimeDefineInstaller.cs", ParseMode.WindowsEditor);
            Assert.Contains(installerRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "NamedBuildTarget.Standalone");
            Assert.NotNull(Assert.Single(installerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ReconcileCompileSymbol"));
            AssertInvokedMethod(installerRoot, "RemoveStaleRuntimePackageSymbols");
            Assert.Contains(installerRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "Ros2ForUnityRuntimeSelection.BaseCompileSymbol");

            var selectionRoot = ParseCSharp(OptionalPackage + "/Editor/Ros2ForUnityRuntimeSelection.cs", ParseMode.WindowsEditor);
            var discoveryRoot = ParseCSharp(OptionalPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Discovery.cs", ParseMode.WindowsEditor);
            Assert.Contains(selectionRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "RuntimePackagePrefix"));
            Assert.Contains(discoveryRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ReadManifestRuntimePackages");
            Assert.Contains(selectionRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "SwitchActiveRuntimePackage");
            Assert.Contains(selectionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Client.Resolve");

            var facadeFactoryRoot = ParseCSharp(OptionalPackage + "/Runtime/Unity2FoxgloveRos2ContextFactory.cs", ParseMode.WindowsEditor);
            var facadeClass = GetClass(facadeFactoryRoot, "Unity2FoxgloveRos2ContextFactory");
            var facadeCreate = GetMethod(facadeClass, "Create");
            Assert.True(facadeCreate.Modifiers.Any(SyntaxKind.PublicKeyword) && facadeCreate.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Equal("IUnity2FoxgloveRos2Context", facadeCreate.ReturnType.ToString());
            Assert.Empty(facadeCreate.ParameterList.Parameters);
            var ret = Assert.Single(facadeCreate.DescendantNodes().OfType<ReturnStatementSyntax>());
            Assert.Equal("Unity2FoxgloveRos2UnavailableContext.Instance", ret.Expression?.ToString());
        }

        private enum ParseMode
        {
            NoDefine,
            WindowsEditorNoRos2,
            WindowsPlayerNoRos2,
            WindowsEditor,
            WindowsPlayer
        }

        private static CompilationUnitSyntax ParseCSharp(string relativePath, ParseMode mode)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected C# file: " + relativePath);
            var symbols = mode switch
            {
                ParseMode.WindowsEditorNoRos2 => new[] { "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
                ParseMode.WindowsPlayerNoRos2 => new[] { "UNITY_STANDALONE", "UNITY_STANDALONE_WIN" },
                ParseMode.WindowsEditor => new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
                ParseMode.WindowsPlayer => new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_STANDALONE", "UNITY_STANDALONE_WIN" },
                _ => Array.Empty<string>()
            };
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), new CSharpParseOptions(preprocessorSymbols: symbols)).GetCompilationUnitRoot();
        }

        private static void AssertSubscriptionBeforePublisher(
            MethodDeclarationSyntax method,
            string receiverName,
            string subscriptionField,
            string publisherField,
            string messageType)
        {
            var subIf = Assert.Single(method.Body.Statements.OfType<IfStatementSyntax>(),
                s => s.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && a.Left.ToString() == subscriptionField
                         && IsTypedEndpointCall(a.Right, receiverName, "CreateSubscription", messageType)));
            var pubIf = Assert.Single(method.Body.Statements.OfType<IfStatementSyntax>(),
                s => s.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && a.Left.ToString() == publisherField
                         && IsTypedEndpointCall(a.Right, receiverName, "CreatePublisher", messageType)));
            Assert.True(method.Body.Statements.IndexOf(subIf) < method.Body.Statements.IndexOf(pubIf));
        }

        private static bool IsTypedEndpointCall(ExpressionSyntax expr, string receiverName, string methodName, string messageType)
            => expr is InvocationExpressionSyntax inv
               && inv.Expression is MemberAccessExpressionSyntax ma
               && ma.Expression.ToString() == receiverName
               && ma.Name is GenericNameSyntax gen
               && gen.Identifier.ValueText == methodName
               && gen.TypeArgumentList.Arguments.Count == 1
               && gen.TypeArgumentList.Arguments[0].ToString() == messageType;

        private static ClassDeclarationSyntax GetClass(CompilationUnitSyntax root, string name)
            => Assert.Single(root.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == name);

        private static MethodDeclarationSyntax GetMethod(ClassDeclarationSyntax cls, string name)
            => Assert.Single(cls.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static FieldDeclarationSyntax GetField(ClassDeclarationSyntax cls, string name)
            => Assert.Single(cls.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertFieldExists(ClassDeclarationSyntax cls, string name)
            => _ = GetField(cls, name);

        private static void AssertConstString(ClassDeclarationSyntax cls, string name, string expected)
        {
            var field = GetField(cls, name);
            Assert.True(field.Modifiers.Any(SyntaxKind.ConstKeyword));
            var lit = Assert.IsType<LiteralExpressionSyntax>(field.Declaration.Variables.Single().Initializer?.Value);
            Assert.Equal(expected, lit.Token.ValueText);
        }

        private static void AssertGenericInvocation(SyntaxNode root, string methodName, string genericArg)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ExtractGenericName(i.Expression) is GenericNameSyntax g
                     && g.Identifier.ValueText == methodName
                     && g.TypeArgumentList.Arguments.Count == 1
                     && g.TypeArgumentList.Arguments[0].ToString() == genericArg);

        private static GenericNameSyntax ExtractGenericName(ExpressionSyntax expr) => expr switch
        {
            GenericNameSyntax gen => gen,
            MemberAccessExpressionSyntax ma => ma.Name as GenericNameSyntax,
            MemberBindingExpressionSyntax mb => mb.Name as GenericNameSyntax,
            _ => null
        };

        private static void AssertInvokedMethod(SyntaxNode root, string methodName)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, methodName));

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertNoIdentifierToken(SyntaxNode root, string name)
            => Assert.DoesNotContain(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };

    }
}
