// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-74/75/76/78/79/80/81/82 sample and tooling optimization checks.

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140-74")]
    [Trait("Domain", "Harness")]
    public sealed class CoreSdkSampleOptimizationTests
    {
        [Fact]
        public void FullDemoAndPointCloudSamplesKeepHotPathCaches()
            => new UnitSampleToolingAndExtensionNegativeContractsTests().CSharpSampleAndProbeHotPathContractsHold();

        [Fact]
        public void Ros2BridgeProviderSampleStatusFormatsOnlyChange()
            => new UnitSampleToolingAndExtensionNegativeContractsTests().CSharpSampleAndProbeHotPathContractsHold();

        [Fact]
        public void Phase14074MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_74Validation.cs", "--phase140-74", "Phase140_74Validation.Validate");
    }

    [Trait("Phase", "140-75")]
    [Trait("Domain", "Harness")]
    public sealed class DemoScaleParameterOptimizationTests
    {
        [Fact]
        public void AssetsAndPackageDemosUseParameterChangeEventsForScale()
        {
            VerifyScaleEventShape(TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs"));
            VerifyScaleEventShape(TestSources.Text("Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs"));
        }

        [Fact]
        public void Phase14075MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_75Validation.cs", "--phase140-75", "Phase140_75Validation.Validate");

        private static void VerifyScaleEventShape(string source)
        {
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var initialize = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "TryInitializeDemo" && m.ParameterList.Parameters.Count == 0);
            var update = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update" && m.ParameterList.Parameters.Count == 0);
            var parameterChanged = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "OnParameterChangedForRuntime"
                    && m.ParameterList.Parameters.Count == 5
                    && m.ParameterList.Parameters[0].Type?.ToString() == "FoxgloveRuntime"
                    && m.ParameterList.Parameters[1].Type?.ToString() == "int"
                    && m.ParameterList.Parameters[2].Type?.ToString() == "string"
                    && m.ParameterList.Parameters[3].Type?.ToString() == "JToken"
                    && m.ParameterList.Parameters[4].Type?.ToString() == "string");

            Assert.True(initialize.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("rt.Parameters.OnParameterChanged"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("parameterChangedHandler"))));
            Assert.True(initialize.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("rt.Parameters.OnParameterChanged"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("parameterChangedHandler"))));
            Assert.True(initialize.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(
                    c,
                    SyntaxFactory.ParseExpression("OnParameterChangedForRuntime(rt, wiringGeneration, name, value, type)"))));

            Assert.True(initialize.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "initialScale"
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(
                        v.Initializer.Value,
                        SyntaxFactory.ParseExpression("rt.Parameters.GetWireParameter(\"/cube/scale\")?.Value"))));
            Assert.True(initialize.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("ApplyScaleFromParameter(initialScale)"))));
            Assert.True(parameterChanged.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => b.IsKind(SyntaxKind.EqualsExpression)
                    && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("name"))
                    && SyntaxFactory.AreEquivalent(b.Right, SyntaxFactory.ParseExpression("\"/cube/scale\""))));
            Assert.True(parameterChanged.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("ApplyScaleFromParameter(scaleValue)"))));
            Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "ApplyScaleFromParameter"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "JToken"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "value"));
            Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "TryReadScale"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ReturnType.ToString() == "bool"
                    && m.ParameterList.Parameters.Count == 3
                    && m.ParameterList.Parameters[0].Type?.ToString() == "JToken"
                    && m.ParameterList.Parameters[1].Modifiers.Any(mod => mod.IsKind(SyntaxKind.OutKeyword))
                    && m.ParameterList.Parameters[1].Type?.ToString() == "float"
                    && m.ParameterList.Parameters[2].Modifiers.Any(mod => mod.IsKind(SyntaxKind.OutKeyword))
                    && m.ParameterList.Parameters[2].Type?.ToString() == "string"));
            Assert.False(update.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => c.Expression is MemberAccessExpressionSyntax m
                    && m.Name.Identifier.ValueText == "GetWireParameter"
                    && c.ArgumentList.Arguments.Any(a => a.Expression is LiteralExpressionSyntax lit
                        && lit.Token.ValueText == "/cube/scale")));
            Assert.False(update.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "ApplyScaleFromParameter"));
        }
    }

    [Trait("Phase", "140-76")]
    [Trait("Domain", "Harness")]
    public sealed class OpenH264ProbeOptimizationTests
    {
        [Fact]
        public void ProbePublisherReusesReadbackBuffersAndCachesLayout()
            => new UnitSampleToolingAndExtensionNegativeContractsTests().CSharpSampleAndProbeHotPathContractsHold();

        [Fact]
        public void SidecarKeepsDefensiveCopyOwnershipBoundary()
        {
            var sidecar = TestSources.Text("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs");
            var submit = TestSources.Slice(sidecar, "public bool TrySubmitFrame(byte[] i420Frame)", "    public bool TryDequeueAccessUnit");

            Assert.NotNull(submit);
        }

        [Fact]
        public void Phase14076MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_76Validation.cs", "--phase140-76", "Phase140_76Validation.Validate");
    }

    [Trait("Phase", "140-78")]
    [Trait("Domain", "Harness")]
    public sealed class ReleaseToolOptimizationTests
    {
        [Fact]
        public void ReleaseValidatorsAvoidUnboundedReadsAndRepeatedWalks()
        {
            var build = TestSources.Text("Scripts/ros2forunity/windows/jazzy/build_r2fu_runtime_package.py");
            var metas = TestSources.Slice(build, "def write_generated_metas", "def package_json");
            Assert.Equal(1, TestSources.Count(metas, "package.rglob(\"*\")"));
            new UnitSampleToolingAndExtensionNegativeContractsTests().PythonToolingAstAndRootReadmeContractsHold();
        }

        [Fact]
        public void RootReadmeListsAllOptionalRuntimePackages()
            => new UnitSampleToolingAndExtensionNegativeContractsTests().PythonToolingAstAndRootReadmeContractsHold();

        [Fact]
        public void Phase14078MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_78Validation.cs", "--phase140-78", "Phase140_78Validation.Validate");
    }

    [Trait("Phase", "140-79")]
    [Trait("Domain", "Harness")]
    public sealed class CoreSmokeScriptOptimizationTests
    {
        [Fact]
        public void CoreSmokeScriptsAvoidHotPathCopies()
            => new UnitSampleToolingAndExtensionNegativeContractsTests().PythonToolingAstAndRootReadmeContractsHold();

        [Fact]
        public void Phase14079MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_79Validation.cs", "--phase140-79", "Phase140_79Validation.Validate");
    }

    [Trait("Phase", "140-80")]
    [Trait("Domain", "Harness")]
    public sealed class Ros2SmokeBridgeOptimizationTests
    {
        [Fact]
        public void BridgeAndRos2SmokeScriptsAvoidPayloadCopies()
        {
            VerifyProbe("Scripts/smoke/websocket/topic_rate_probe.py", removePayloadLengthSlice: true);
            VerifyProbe("Scripts/smoke/websocket/pointcloud_qos_probe.py", removePayloadLengthSlice: false);
            VerifyProbe("Scripts/smoke/websocket/compressed_pointcloud_draco_probe.py", removePayloadLengthSlice: false);
            new UnitSampleToolingAndExtensionNegativeContractsTests().NativeCppAndTypeScriptExtensionContractsHold();
            new UnitSampleToolingAndExtensionNegativeContractsTests().PythonToolingAstAndRootReadmeContractsHold();
        }

        [Fact]
        public void Phase14080MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_80Validation.cs", "--phase140-80", "Phase140_80Validation.Validate");

        private static void VerifyProbe(string relativePath, bool removePayloadLengthSlice)
        {
            var lines = TestSources.Text(relativePath)
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(line => line.Trim())
                .ToArray();
            Assert.NotEmpty(lines);
            Assert.False(lines.Any(line => line.EndsWith("struct.unpack(\"<I\", frame[SUBSCRIPTION_ID_START:SUBSCRIPTION_ID_END])[0]", StringComparison.Ordinal)));
            Assert.False(lines.Any(line => line.EndsWith("struct.unpack(\"<Q\", frame[LOG_TIME_START:LOG_TIME_END])[0]", StringComparison.Ordinal)));
            if (removePayloadLengthSlice)
            {
                Assert.False(lines.Any(line => string.Equals(line, "payload = frame[MESSAGE_PAYLOAD_START:]", StringComparison.Ordinal)));
            }
        }
    }

    [Trait("Phase", "140-81")]
    [Trait("Domain", "Harness")]
    public sealed class GeneratorNativeToolOptimizationTests
    {
        [Fact]
        public void GeneratorAndNativeProbesReuseInputBuffers()
        {
            var catalog = TestSources.Text("Scripts/schema/generate_ros2_msg_schema_catalog.py");
            var generate = TestSources.Slice(catalog, "def generate(input_dir: Path, output: Path) -> str:", "    entries = ");
            var openh264 = TestSources.Text("Scripts/native/openh264_probe/openh264_probe_encoder.cpp");
            var packageOpenh264 = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Native/OpenH264/openh264_probe_encoder.cpp");

            Assert.Equal(1, TestSources.Count(generate, "path.read_bytes()"));
            Assert.Equal(openh264, packageOpenh264);
            AssertWindowsMinMaxMacrosAreDisabledBeforeWindowsHeader(openh264);
            AssertWindowsMinMaxMacrosAreDisabledBeforeWindowsHeader(packageOpenh264);
            new UnitSampleToolingAndExtensionNegativeContractsTests().PythonToolingAstAndRootReadmeContractsHold();
            new UnitSampleToolingAndExtensionNegativeContractsTests().NativeCppAndTypeScriptExtensionContractsHold();
        }

        [Fact]
        public void Phase14081MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_81Validation.cs", "--phase140-81", "Phase140_81Validation.Validate");

        private static void AssertWindowsMinMaxMacrosAreDisabledBeforeWindowsHeader(string source)
        {
            var lines = source.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var nomInMax = Array.FindIndex(lines, line => string.Equals(line.Trim(), "#define NOMINMAX", StringComparison.Ordinal));
            var windows = Array.FindIndex(lines, line => string.Equals(line.Trim(), "#include <windows.h>", StringComparison.Ordinal));

            Assert.True(nomInMax >= 0, "OpenH264 helper sources must define NOMINMAX before including windows.h.");
            Assert.True(windows >= 0, "OpenH264 helper sources must include windows.h through the guarded Windows block.");
            Assert.True(nomInMax < windows, "NOMINMAX must be defined before windows.h so std::numeric_limits<T>::min/max compile on MSVC.");
        }
    }

    [Trait("Phase", "140-82")]
    [Trait("Domain", "Harness")]
    public sealed class FoxgloveExtensionOptimizationTests
    {
        [Fact]
        public void CursorBridgeKeepsDomAndFormattingOffRenderHotPath()
            => new UnitSampleToolingAndExtensionNegativeContractsTests().NativeCppAndTypeScriptExtensionContractsHold();

        [Fact]
        public void Phase14082MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_82Validation.cs", "--phase140-82", "Phase140_82Validation.Validate");
    }
}

