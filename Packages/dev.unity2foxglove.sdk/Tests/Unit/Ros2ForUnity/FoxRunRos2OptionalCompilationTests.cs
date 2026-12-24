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
            var unitProject = Text("Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj");

            Assert.DoesNotContain(
                "<Compile Include=\"../NativeCompileStubs/**/*.cs\"",
                unitProject,
                StringComparison.Ordinal);
        }

        [Fact]
        public void CompileOnlyR2fuStubsMatchAllPackagedSourceSignatures()
        {
            var expected = RelevantSignatures(Text(StubPath));
            Assert.NotEmpty(expected);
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

            VerifyBootstrapDelegatesNativePathRegistration(bootstrapRoot, requirePackageDiscovery: true);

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

            VerifyBootstrapDelegatesNativePathRegistration(bootstrapRoot, requirePackageDiscovery: false);
        }

        private static void VerifyBootstrapDelegatesNativePathRegistration(SyntaxNode bootstrapRoot, bool requirePackageDiscovery)
        {
            var invocations = bootstrapRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            if (requirePackageDiscovery)
            {
                Assert.True(invocations.Any(c => SyntaxFactory.AreEquivalent(
                    c.Expression,
                    SyntaxFactory.ParseExpression("UnityEditor.PackageManager.PackageInfo.FindForAssembly"))));
            }

            Assert.True(invocations.Any(c => SyntaxFactory.AreEquivalent(
                c,
                SyntaxFactory.ParseExpression("ROS2.Ros2ForUnityNativePluginBootstrap.RegisterEditorPackagePluginDirectory(package.resolvedPath)"))));
            Assert.False(bootstrapRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "RegisterNativeLibraryDirectory"));
            if (requirePackageDiscovery)
            {
                Assert.False(bootstrapRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "NativePluginRelativeDirectory"));
            }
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
            var zenohRouterSettings = Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityZenohRouterSettings.cs");

            Assert.DoesNotContain("File.ReadAllText(templatePath)", zenohRouterSettings, StringComparison.Ordinal);
        }

    }
}
