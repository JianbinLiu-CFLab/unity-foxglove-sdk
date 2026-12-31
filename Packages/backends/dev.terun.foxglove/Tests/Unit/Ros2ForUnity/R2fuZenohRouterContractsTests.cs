// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Domain", "Harness")]
        public sealed class R2fuZenohRouterContractsTests
    {
        private static readonly string R2OptRepoRoot = R2OptFindRepoRoot();
        [Fact]
        public void ZenohRouterSettingsEnvLeaseAndInspectorOrderContractsHold()
        {
            var selDir = "Packages/ros2/dev.terun.ros2.native/Editor/";
            var envRoot = R2OptParse(selDir + "Ros2ForUnityEditorEnvironmentLease.cs");
            var restartRoot = R2OptParse(selDir + "Ros2ForUnityRuntimeSelection.RestartPolicy.cs");
            var sessionRoot = R2OptParse(selDir + "Ros2ForUnityRuntimeSelection.Communication.cs");

            Assert.True(sessionRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "SessionZenohRouterEndpointKey"));
            Assert.True(restartRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "GetZenohRouterEndpointRequiringEditorRestart"));
            Assert.True(restartRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "Ros2ForUnityZenohRouterSettings"));
            Assert.True(envRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Any(c => c.Identifier.ValueText == "Ros2ForUnityEditorEnvironmentLease"));
            Assert.True(envRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "_wputenv_s"));
            Assert.True(envRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString().Contains("!pair.Value.HasApplied", StringComparison.Ordinal)));
            Assert.True(envRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "string.Equals"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && inv.ArgumentList.Arguments[0].ToString() == "current"
                    && inv.ArgumentList.Arguments[1].ToString() == "pair.Value.Applied"));
            Assert.True(restartRoot.DescendantNodes().OfType<ConditionalExpressionSyntax>()
                .Any(ce => ce.Condition.ToString() == "string.IsNullOrWhiteSpace(rmwImplementation)"
                    && ce.WhenTrue.ToString() == "null"));

            var zenohRoot = R2OptParse("Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityZenohRouterSettings.cs");
            Assert.True(zenohRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "DefaultZenohRouterPort"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "8778"));
            Assert.True(zenohRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "ZenohRouterAddressEditorUserSettingsKey"));
            Assert.True(zenohRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "ZenohRouterPortEditorUserSettingsKey"));
            Assert.True(zenohRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("R2fuZenohRouterSettings.json", StringComparison.Ordinal)));
            Assert.True(zenohRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText == "ZENOH_SESSION_CONFIG_URI"));
            Assert.True(zenohRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "ReadAllTextForVerification"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "templatePath"
                    || inv.Expression.ToString() == "ReadAllTextForVerification"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "templatePath"));
            Assert.True(zenohRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "SetProcessEnvironmentVariable"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].ToString() == "ZenohSessionConfigEnvironmentVariable"));
            Assert.True(zenohRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "Ros2ForUnityEditorEnvironmentLease.Set"));

            var guardRoot = R2OptParse("Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimePlayModeGuard.cs");
            Assert.True(guardRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "RestoreEditorProcessEnvironment"
                    || inv.Expression.ToString() == "RestoreEditorProcessEnvironment"));
            Assert.True(guardRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "GetZenohRouterEndpointRequiringEditorRestart"
                    || inv.Expression.ToString() == "GetZenohRouterEndpointRequiringEditorRestart"));

            var inspRoot = R2OptParse("Packages/ros2/dev.terun.ros2.native/Editor/TerunRos2CustomTypesupportInspector.cs");
            var headerLit = inspRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .First(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("Custom Terun ROS 2 Interface", StringComparison.Ordinal));
            var routerCall = inspRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(inv => inv.Expression.ToString() == "DrawZenohRouterSettings");
            var contractsCall = inspRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(inv => inv.Expression.ToString() == "DrawContracts"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "result.Contracts");
            Assert.True(routerCall.SpanStart > headerLit.SpanStart && contractsCall.SpanStart > routerCall.SpanStart);
            var inspLits = inspRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
            Assert.True(inspLits.Any(s => s.Contains("Router Address", StringComparison.Ordinal)));
            Assert.True(inspLits.Any(s => s.Contains("Router Port", StringComparison.Ordinal)));
        }

        private static SyntaxNode R2OptParse(string relativePath)
            => CSharpSyntaxTree.ParseText(
                R2OptReadText(relativePath),
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY_EDITOR",
                    "UNITY_EDITOR_WIN",
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetRoot();

        private static string R2OptReadText(string relativePath)
        {
            var full = R2OptFullPath(relativePath);
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string R2OptFullPath(string relativePath)
            => Path.Combine(R2OptRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string R2OptFindRepoRoot()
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
