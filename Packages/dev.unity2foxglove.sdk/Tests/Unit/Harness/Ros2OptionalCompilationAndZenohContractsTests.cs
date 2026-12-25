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

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class Ros2OptionalCompilationAndZenohContractsTests
    {
        private static readonly string R2OptRepoRoot = R2OptFindRepoRoot();

        [Fact]
        public void OptionalNativeAndAdapterLanePropsContractsHold()
        {
            var unitPath = "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj";
            var runtimePath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

            foreach (var rel in new[] { unitPath, runtimePath })
            {
                var doc = XDocument.Load(R2OptFullPath(rel));
                var raw = R2OptReadText(rel);
                Assert.True(doc.Descendants().Any(e => e.Name.LocalName == "IncludeRos2ForUnityNative"), rel);
                Assert.True(doc.Descendants().Any(e => e.Name.LocalName == "Phase179OptionalCompilationLane"), rel);
                Assert.True(doc.Descendants().Any(e => e.Name.LocalName == "OutputPath"), rel);
                Assert.True(doc.Descendants().Any(e => e.Name.LocalName == "IntermediateOutputPath"), rel);
                Assert.True(doc.Descendants().Any(e => e.Name.LocalName == "AssemblyName"
                    && string.Equals(e.Value, "Unity2Foxglove.Ros2ForUnity.Native", StringComparison.Ordinal)), rel);
                Assert.True(doc.Descendants().Any(e => e.Name.LocalName == "Target"
                    && string.Equals((string)e.Attribute("Name"), "ValidatePhase179NativeCompileSurface", StringComparison.Ordinal)), rel);
                Assert.True(doc.Descendants().Any(e => e.Name.LocalName == "DefineConstants"
                    && e.Value.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal)), rel);
                Assert.True(doc.Descendants().Any(e => e.Name.LocalName == "Compile"
                    && ((string)e.Attribute("Include") ?? string.Empty).Replace('\\', '/')
                        .EndsWith("Ros2ForUnityNativeCompileStubs.cs", StringComparison.Ordinal)), rel);
                Assert.True(raw.Length > 0);
            }

            var runtimeDoc = XDocument.Load(R2OptFullPath(runtimePath));
            Assert.True(runtimeDoc.Descendants().Any(e => e.Name.LocalName == "Compile"
                && ((string)e.Attribute("Include") ?? string.Empty).Contains("IFoxRun*.cs", StringComparison.Ordinal)));

            var propsDoc = XDocument.Load(R2OptFullPath("Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props"));
            var compileEls = propsDoc.Descendants().Where(e => e.Name.LocalName == "Compile").ToArray();
            Assert.True(compileEls.Any(e => ((string)e.Attribute("Remove") ?? string.Empty).Replace('\\', '/')
                .EndsWith("/Runtime/Native/**/*.cs", StringComparison.Ordinal)));
            Assert.True(compileEls.Any(e => ((string)e.Attribute("Include") ?? string.Empty).Replace('\\', '/')
                .EndsWith("/Runtime/Native/FoxRun/**/*.cs", StringComparison.Ordinal)));
            Assert.True(compileEls.Any(e => ((string)e.Attribute("Include") ?? string.Empty).Replace('\\', '/')
                .EndsWith("Ros2ForUnityNativeBridgeLifecycleGate.cs", StringComparison.Ordinal)));
            Assert.True(compileEls.Any(e => ((string)e.Attribute("Include") ?? string.Empty)
                .Contains("IFoxRun*.cs", StringComparison.Ordinal)));

            var editorModelsEl = compileEls.Single(e => ((string)e.Attribute("Include") ?? string.Empty).Replace('\\', '/')
                .EndsWith("dev.unity2foxglove.ros2forunity/Editor/Native/FoxRun/**/*.cs", StringComparison.Ordinal));
            var cond = (string)editorModelsEl.Attribute("Condition") ?? string.Empty;
            Assert.True(cond.Contains("IncludeRos2ForUnityAdapter", StringComparison.Ordinal)
                && cond.Contains("IncludeRos2ForUnityNative", StringComparison.Ordinal));

            var stubRoot = R2OptParse("Packages/dev.unity2foxglove.sdk/Tests/NativeCompileStubs/Ros2ForUnityNativeCompileStubs.cs");
            var nodeCls = stubRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "ROS2Node");
            var internalCtor = nodeCls.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .Single(c => c.Modifiers.Count == 1
                    && c.Modifiers[0].IsKind(SyntaxKind.InternalKeyword)
                    && c.ParameterList.Parameters.Count == 2);
            Assert.Equal("ROS2ForUnity.ContextGeneration", internalCtor.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("generation", internalCtor.ParameterList.Parameters[0].Identifier.ValueText);
            Assert.Null(internalCtor.ParameterList.Parameters[0].Default);
            Assert.Equal("string", internalCtor.ParameterList.Parameters[1].Type.ToString());
            Assert.Equal("unityROS2NodeName", internalCtor.ParameterList.Parameters[1].Identifier.ValueText);
            Assert.Equal("DefaultNodeName", internalCtor.ParameterList.Parameters[1].Default.Value.ToString());
        }

        [Fact]
        public void CustomInterfaceDefineAndPreflightContractsHold()
        {
            var defineRoot = R2OptParse("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeDefineInstaller.cs");
            Assert.True(defineRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is IdentifierNameSyntax id
                    && id.Identifier.ValueText == "GetActiveCustomTypesupportSelection"
                    || inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "GetActiveCustomTypesupportSelection"));
            Assert.True(defineRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "customTypesupport?.IsReady == true"));
            Assert.True(defineRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "EnsureSymbol"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "parts"
                    && inv.ArgumentList.Arguments[1].ToString() == "Ros2ForUnityRuntimeSelection.CustomTypesupportCompileSymbol"));
            Assert.True(defineRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "RemoveSymbol"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "parts"
                    && inv.ArgumentList.Arguments[1].ToString() == "Ros2ForUnityRuntimeSelection.CustomTypesupportCompileSymbol"));

            var preflightRoot = R2OptParse("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityCustomTypesupportPreflight.cs");
            Assert.True(preflightRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString().Contains("input.Selection == null || !input.Selection.IsReady", StringComparison.Ordinal)));
            Assert.True(preflightRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString().Contains("!input.EditorReloadSettled || !input.CustomCompileSymbolDefined", StringComparison.Ordinal)));
        }

        [Fact]
        public void ZenohRouterSettingsEnvLeaseAndInspectorOrderContractsHold()
        {
            var selDir = "Packages/dev.unity2foxglove.ros2forunity/Editor/Decomposed/Ros2ForUnityRuntimeSelection/";
            var envRoot = R2OptParse(selDir + "EnvironmentLease.cs");
            var restartRoot = R2OptParse(selDir + "RestartAndEnvironment.cs");
            var sessionRoot = R2OptParse(selDir + "SessionAndCommunication.cs");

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

            var zenohRoot = R2OptParse("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityZenohRouterSettings.cs");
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

            var guardRoot = R2OptParse("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimePlayModeGuard.cs");
            Assert.True(guardRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "RestoreEditorProcessEnvironment"
                    || inv.Expression.ToString() == "RestoreEditorProcessEnvironment"));
            Assert.True(guardRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "GetZenohRouterEndpointRequiringEditorRestart"
                    || inv.Expression.ToString() == "GetZenohRouterEndpointRequiringEditorRestart"));

            var inspRoot = R2OptParse("Packages/dev.unity2foxglove.ros2forunity/Editor/FoxRunRos2CustomTypesupportInspector.cs");
            var headerLit = inspRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .First(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("Custom FoxRun ROS 2 Interface", StringComparison.Ordinal));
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
