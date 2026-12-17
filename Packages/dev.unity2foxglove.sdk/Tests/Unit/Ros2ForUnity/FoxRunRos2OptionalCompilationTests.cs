// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Pins the focused Phase179 optional compilation lanes and source-only R2FU stubs.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Phase", "179-B")]
    [Trait("Domain", "OptionalCompilation")]
    public sealed partial class FoxRunRos2OptionalCompilationTests
    {
        private const string StubPath =
            "Packages/dev.unity2foxglove.sdk/Tests/NativeCompileStubs/Ros2ForUnityNativeCompileStubs.cs";

        [Fact]
        public void NativeLaneIsFocusedDefinedAndNonVacuous()
        {
            var props = Text("Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props");
            var unitProject = Text("Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj");
            var runtimeProject = Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");

            foreach (var project in new[] { unitProject, runtimeProject })
            {
                Assert.Contains("IncludeRos2ForUnityNative", project, StringComparison.Ordinal);
                Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", project, StringComparison.Ordinal);
                Assert.Contains("Ros2ForUnityNativeCompileStubs.cs", project, StringComparison.Ordinal);
                Assert.Contains("ValidatePhase179NativeCompileSurface", project, StringComparison.Ordinal);
                Assert.Contains("Phase179OptionalCompilationLane", project, StringComparison.Ordinal);
                Assert.Contains("<OutputPath>", project, StringComparison.Ordinal);
                Assert.Contains("<IntermediateOutputPath>", project, StringComparison.Ordinal);
                Assert.Contains("Unity2Foxglove.Ros2ForUnity.Native</AssemblyName>", project, StringComparison.Ordinal);
            }

            Assert.Contains("Compile Remove=", props, StringComparison.Ordinal);
            Assert.Contains("/Runtime/Native/**/*.cs", props.Replace('\\', '/'), StringComparison.Ordinal);
            Assert.Contains("/Runtime/Native/FoxRun/**/*.cs", props.Replace('\\', '/'), StringComparison.Ordinal);
            Assert.Contains("Ros2ForUnityNativeBridgeLifecycleGate.cs", props, StringComparison.Ordinal);
            Assert.Contains("IFoxRun*.cs", props, StringComparison.Ordinal);
            Assert.Contains("IFoxRun*.cs", runtimeProject, StringComparison.Ordinal);
            Assert.DoesNotContain(
                "<Compile Include=\"../NativeCompileStubs/**/*.cs\"",
                unitProject,
                StringComparison.Ordinal);
        }

        [Fact]
        public void AdapterLaneIncludesR2fuGenerationModelsWithoutNativeRuntime()
        {
            var props = Text("Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props")
                .Replace('\\', '/');
            const string editorModels =
                "../../dev.unity2foxglove.ros2forunity/Editor/Native/FoxRun/**/*.cs";
            var include = props.IndexOf(editorModels, StringComparison.Ordinal);

            Assert.True(include >= 0);
            var elementEnd = props.IndexOf("/>", include, StringComparison.Ordinal);
            Assert.True(elementEnd > include);
            var element = props.Substring(include, elementEnd - include);
            Assert.Contains("IncludeRos2ForUnityAdapter", element, StringComparison.Ordinal);
            Assert.Contains("IncludeRos2ForUnityNative", element, StringComparison.Ordinal);
        }

        [Fact]
        public void CompileOnlyR2fuStubsMatchAllPackagedSourceSignatures()
        {
            var expected = RelevantSignatures(Text(StubPath));
            Assert.NotEmpty(expected);
            Assert.Contains(
                "ROS2Node.ctor[internal](ROS2ForUnity.ContextGeneration:generation,string:unityROS2NodeName=DefaultNodeName)",
                expected);
            Assert.DoesNotContain(
                expected,
                signature => string.Equals(
                    signature,
                    "ROS2Node.ctor[public]()",
                    StringComparison.Ordinal));

            foreach (var distro in new[] { "humble", "jazzy", "lyrical" })
            {
                var scripts = "Packages/dev.unity2foxglove.ros2forunity.runtime."
                              + distro + ".win64/Runtime/Ros2ForUnity/Scripts/";
                var actual = RelevantSignatures(
                    Text(scripts + "ROS2UnityComponent.cs")
                    + Environment.NewLine
                    + Text(scripts + "ROS2Node.cs"));
                Assert.Equal(expected, actual);
            }
        }

        [Fact]
        public void CoreProjectsDoNotReferenceConcreteRos2Assemblies()
        {
            var forbidden = new[]
            {
                "ros2cs_common",
                "ros2cs_core",
                "_msgs_assembly",
                "Unity2Foxglove.Ros2ForUnity"
            };
            foreach (var path in new[]
                     {
                         "Packages/dev.unity2foxglove.sdk/Runtime/Unity.FoxgloveSDK.asmdef",
                         "Packages/dev.unity2foxglove.sdk/Editor/Unity.FoxgloveSDK.Editor.asmdef",
                         "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj"
                     })
            {
                var values = path.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase)
                    ? CollectJsonStringValues(Text(path))
                    : CollectXmlTextAndAttributeValues(Text(path));
                foreach (var value in values)
                {
                    foreach (var token in forbidden)
                    {
                        Assert.False(HasSubstringOrdinalIgnoreCase(value, token),
                            $"Core project {path} must not reference '{token}' (found in '{value}').");
                    }
                }
            }
        }

        [Fact]
        public void CustomInterfaceDefineRequiresTheVerified181CSelectionAndSettledReload()
        {
            var defineInstaller = Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeDefineInstaller.cs");
            var preflight = Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityCustomTypesupportPreflight.cs");

            Assert.Contains("GetActiveCustomTypesupportSelection", defineInstaller, StringComparison.Ordinal);
            Assert.Contains("if (customTypesupport?.IsReady == true)", defineInstaller, StringComparison.Ordinal);
            Assert.Contains(
                "EnsureSymbol(parts, Ros2ForUnityRuntimeSelection.CustomTypesupportCompileSymbol)",
                defineInstaller,
                StringComparison.Ordinal);
            Assert.Contains(
                "RemoveSymbol(parts, Ros2ForUnityRuntimeSelection.CustomTypesupportCompileSymbol)",
                defineInstaller,
                StringComparison.Ordinal);
            Assert.Contains(
                "input.Selection == null || !input.Selection.IsReady",
                preflight,
                StringComparison.Ordinal);
            Assert.Contains(
                "!input.EditorReloadSettled || !input.CustomCompileSymbolDefined",
                preflight,
                StringComparison.Ordinal);
        }

        [Fact]
        public void PlayModeGuardDoesNotLockAfterAnEarlierEntryHandlerCancelsPlay()
        {
            var root = ParseR2fuEditorCSharp(Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/"
                + "Ros2ForUnityRuntimePlayModeGuard.cs"));
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "OnExitingEditMode");
            var canceledGuard = method.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(branch => SyntaxFactory.AreEquivalent(
                    branch.Condition,
                    SyntaxFactory.ParseExpression("!EditorApplication.isPlayingOrWillChangePlaymode")));
            var nativeDemandScan = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(call => SyntaxFactory.AreEquivalent(
                    call,
                    SyntaxFactory.ParseExpression("InvalidateNativeDemandCache()")));
            var unlockCall = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(call => SyntaxFactory.AreEquivalent(
                    call,
                    SyntaxFactory.ParseExpression("ScheduleReloadAssembliesUnlock()")));

            Assert.NotNull(canceledGuard);
            Assert.NotNull(nativeDemandScan);
            Assert.True(canceledGuard.SpanStart < nativeDemandScan.SpanStart);
            Assert.NotNull(unlockCall);
        }

        [Fact]
        public void PlayModeGuardStopsFoxRunEndpointsBeforeSharedRosShutdown()
        {
            var root = ParseR2fuEditorCSharp(Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/"
                + "Ros2ForUnityRuntimePlayModeGuard.cs"));
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "RequestNativeRuntimeShutdownBeforeReload");
            var identifiers = method.DescendantNodes().OfType<IdentifierNameSyntax>().ToArray();
            var literals = method.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                .ToArray();

            var subscriptionStop = identifiers.FirstOrDefault(id => id.Identifier.ValueText == "FoxRunRos2SubscriptionHubTypeName");
            var publisherStop = identifiers.FirstOrDefault(id => id.Identifier.ValueText == "FoxRunRos2CustomPublisherHubTypeName");
            var executorStop = literals.FirstOrDefault(lit => lit.Token.ValueText == "StopAllExecutorsForRosShutdown");
            var sharedShutdown = literals.FirstOrDefault(lit => lit.Token.ValueText == "ShutdownShared");

            Assert.NotNull(subscriptionStop);
            Assert.NotNull(publisherStop);
            Assert.NotNull(executorStop);
            Assert.NotNull(sharedShutdown);
            Assert.True(publisherStop.SpanStart > subscriptionStop.SpanStart);
            Assert.True(executorStop.SpanStart > publisherStop.SpanStart);
            Assert.True(sharedShutdown.SpanStart > executorStop.SpanStart);
            Assert.True(literals.Any(lit => lit.Token.ValueText == "StopForNativeRuntimeShutdown"));
        }

        [Fact]
        public void CustomPublisherHubStopsOnSynchronousPublishSessionEnd()
        {
            var root = ParseR2fuEditorCSharp(PhaseValidationSourceHelpers.ReadFoxRunRos2CustomPublisherHubSources());
            var update = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update" && m.ParameterList.Parameters.Count == 0);
            var updateInvocations = update.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();

            var lifecycleRead = updateInvocations.FirstOrDefault(c => GetOptionalCompileInvokedName(c) == "IsShuttingDownForBridge");
            var lifecycleRefresh = updateInvocations.FirstOrDefault(c =>
                lifecycleRead != null && c.SpanStart > lifecycleRead.SpanStart && GetOptionalCompileInvokedName(c) == "CanInitializeNativeRuntimeForBridge");
            var publishStop = updateInvocations.FirstOrDefault(c =>
                lifecycleRead != null && c.SpanStart > lifecycleRead.SpanStart && GetOptionalCompileInvokedName(c) == "ShouldStopFoxRunPublishing");

            var assignments = root.DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();
            Assert.True(assignments.Any(a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("_manager.FoxRunPublishSessionChanged"))
                && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("OnPublishSessionChanged"))));
            Assert.True(assignments.Any(a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("_manager.FoxRunPublishSessionChanged"))
                && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("OnPublishSessionChanged"))));
            Assert.True(root.DescendantNodes().OfType<ArrowExpressionClauseSyntax>()
                .Any(arrow => SyntaxFactory.AreEquivalent(arrow.Expression, SyntaxFactory.ParseExpression("ApplyPublishSessionPolicy(policy)"))));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => GetOptionalCompileInvokedName(c) == "ShouldStopFoxRunPublishing"));
            Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("_publishSessionTracker.AllowsPublishing"))));
            Assert.True(
                lifecycleRead != null
                && lifecycleRefresh != null
                && publishStop != null
                && lifecycleRefresh.SpanStart > lifecycleRead.SpanStart
                && publishStop.SpanStart > lifecycleRefresh.SpanStart,
                "The custom publisher Hub must refresh a dirty lifecycle cache before treating its cached shutdown state as permanent.");
        }

        [Fact]
        public void FoxRunAddOnDiscoveryDelegatesNativePathRegistrationToR2fu()
        {
            var bootstrapRoot = ParseR2fuEditorCSharp(Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/"
                + "FoxRunRos2CustomTypesupportNativePluginBootstrap.cs"));

            Assert.True(bootstrapRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => c.Expression.ToString().EndsWith("PackageInfo.FindForAssembly", StringComparison.Ordinal)));
            Assert.True(bootstrapRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => c.Expression.ToString().EndsWith("Ros2ForUnityNativePluginBootstrap.RegisterEditorPackagePluginDirectory", StringComparison.Ordinal)
                    && c.ArgumentList.Arguments.Count == 1
                    && SyntaxFactory.AreEquivalent(
                        c.ArgumentList.Arguments[0].Expression,
                        SyntaxFactory.ParseExpression("package.resolvedPath"))));
            Assert.False(bootstrapRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("GlobalVariables.RegisterNativeLibraryDirectory"))));
            Assert.False(bootstrapRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "NativePluginRelativeDirectory"));

            foreach (var distro in new[] { "humble", "jazzy", "lyrical" })
            {
                var runtimeRoot = ParseR2fuEditorCSharp(Text(
                    "Packages/dev.unity2foxglove.ros2forunity.runtime."
                    + distro
                    + ".win64/Runtime/Ros2ForUnity/Scripts/Ros2ForUnityNativePluginBootstrap.cs"));
                Assert.True(runtimeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == "RegisterEditorPackagePluginDirectory"));
            }
        }

        [Fact]
        public void FoxRunAddOnDiscoveryAlsoMakesSiblingNativeDependenciesDiscoverable()
        {
            var bootstrapRoot = ParseR2fuEditorCSharp(Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/"
                + "FoxRunRos2CustomTypesupportNativePluginBootstrap.cs"));

            Assert.True(bootstrapRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => c.Expression.ToString().EndsWith("Ros2ForUnityNativePluginBootstrap.RegisterEditorPackagePluginDirectory", StringComparison.Ordinal)
                    && c.ArgumentList.Arguments.Count == 1
                    && SyntaxFactory.AreEquivalent(
                        c.ArgumentList.Arguments[0].Expression,
                        SyntaxFactory.ParseExpression("package.resolvedPath"))));
            Assert.False(bootstrapRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("GlobalVariables.RegisterNativeLibraryDirectory"))));
        }

        private static SyntaxNode ParseR2fuEditorCSharp(string source)
            => CSharpSyntaxTree.ParseText(
                source,
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY_EDITOR",
                    "UNITY_EDITOR_WIN",
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetRoot();

        private static string GetOptionalCompileInvokedName(InvocationExpressionSyntax call)
            => call.Expression switch
            {
                SimpleNameSyntax simple => simple.Identifier.ValueText,
                MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
                _ => string.Empty
            };

        private static List<string> CollectJsonStringValues(string json)
        {
            var results = new List<string>();
            using var doc = JsonDocument.Parse(json);
            WalkJsonElement(doc.RootElement, results);
            return results;
        }

        private static void WalkJsonElement(JsonElement element, List<string> results)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    results.Add(element.GetString() ?? string.Empty);
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        WalkJsonElement(item, results);
                    break;
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        results.Add(prop.Name);
                        WalkJsonElement(prop.Value, results);
                    }
                    break;
            }
        }

        private static List<string> CollectXmlTextAndAttributeValues(string xml)
        {
            var doc = XDocument.Parse(xml);
            var results = new List<string>();
            foreach (var elem in doc.Descendants())
            {
                if (!elem.HasElements && !string.IsNullOrEmpty(elem.Value))
                    results.Add(elem.Value);
                foreach (var attr in elem.Attributes())
                    results.Add(attr.Value);
            }
            return results;
        }

        private static bool HasSubstringOrdinalIgnoreCase(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(needle) || haystack.Length < needle.Length)
                return false;
            for (var i = 0; i <= haystack.Length - needle.Length; i++)
            {
                if (string.Compare(haystack, i, needle, 0, needle.Length, StringComparison.OrdinalIgnoreCase) == 0)
                    return true;
            }
            return false;
        }

        [Fact]
        public void ZenohRouterConfigurationIsAnOptionalR2fuSessionSetting()
        {
            var runtimeSelection = Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            var zenohRouterSettings = Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityZenohRouterSettings.cs");
            var customInspector = Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/FoxRunRos2CustomTypesupportInspector.cs");
            var playModeGuard = Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimePlayModeGuard.cs");

            Assert.Contains("SessionZenohRouterEndpointKey", runtimeSelection, StringComparison.Ordinal);
            Assert.Contains("GetZenohRouterEndpointRequiringEditorRestart", runtimeSelection, StringComparison.Ordinal);
            Assert.Contains("Ros2ForUnityZenohRouterSettings", runtimeSelection, StringComparison.Ordinal);

            Assert.Contains("DefaultZenohRouterPort = 8778", zenohRouterSettings, StringComparison.Ordinal);
            Assert.Contains("ZenohRouterAddressEditorUserSettingsKey", zenohRouterSettings, StringComparison.Ordinal);
            Assert.Contains("ZenohRouterPortEditorUserSettingsKey", zenohRouterSettings, StringComparison.Ordinal);
            Assert.Contains("R2fuZenohRouterSettings.json", zenohRouterSettings, StringComparison.Ordinal);
            Assert.Contains("ZENOH_SESSION_CONFIG_URI", zenohRouterSettings, StringComparison.Ordinal);
            Assert.Contains("ReadAllTextForVerification(templatePath)", zenohRouterSettings, StringComparison.Ordinal);
            Assert.DoesNotContain("File.ReadAllText(templatePath)", zenohRouterSettings, StringComparison.Ordinal);
            Assert.Contains("SetProcessEnvironmentVariable(ZenohSessionConfigEnvironmentVariable", zenohRouterSettings, StringComparison.Ordinal);
            Assert.Contains("Ros2ForUnityEditorEnvironmentLease.Set", zenohRouterSettings, StringComparison.Ordinal);
            Assert.Contains("Ros2ForUnityEditorEnvironmentLease", runtimeSelection, StringComparison.Ordinal);
            Assert.Contains("_wputenv_s", runtimeSelection, StringComparison.Ordinal);
            Assert.Contains("if (!pair.Value.HasApplied", runtimeSelection, StringComparison.Ordinal);
            Assert.Contains("string.Equals(current, pair.Value.Applied", runtimeSelection, StringComparison.Ordinal);
            Assert.Contains("string.IsNullOrWhiteSpace(rmwImplementation) ? null", runtimeSelection, StringComparison.Ordinal);
            Assert.Contains("RestoreEditorProcessEnvironment", playModeGuard, StringComparison.Ordinal);
            Assert.Contains("GetZenohRouterEndpointRequiringEditorRestart", playModeGuard, StringComparison.Ordinal);

            var customInterfaceIndex = customInspector.IndexOf(
                "Custom FoxRun ROS 2 Interface",
                StringComparison.Ordinal);
            var routerIndex = customInspector.IndexOf("DrawZenohRouterSettings", StringComparison.Ordinal);
            var contractsIndex = customInspector.IndexOf("DrawContracts(result.Contracts)", StringComparison.Ordinal);
            Assert.True(
                customInterfaceIndex >= 0 && routerIndex > customInterfaceIndex && contractsIndex > routerIndex,
                "The conditional Zenoh Router controls must be between Custom FoxRun ROS 2 Interface and Generated Contracts.");
            Assert.Contains("Router Address", customInspector, StringComparison.Ordinal);
            Assert.Contains("Router Port", customInspector, StringComparison.Ordinal);
        }

    }
}
