// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SourceMutationGuardTests
    {
        /// <summary>
        /// Verifies RED/GREEN mutation detection for PublishDispatchEmitter Decomposed shards,
        /// qualified Unity.Profiling/UnityEngine references, qualified TypeNameHandling.Auto,
        /// and R2FU PublishPayload _backend.Register regression guards.
        /// </summary>
        [Fact]
        public void DecomposedEmitterQualifiedNamespaceTypeHandlingAndBindingMutationsAreCaught()
        {
            var tempRepo = Path.Combine(Path.GetTempPath(), "r5pfe_mut_" + Guid.NewGuid().ToString("N"));
            try
            {
                const string primaryRel = CoreRoot + "/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs";
                var primaryFull = Path.Combine(tempRepo, primaryRel.Replace('/', Path.DirectorySeparatorChar));
                var decDir = Path.Combine(Path.GetDirectoryName(primaryFull), "Decomposed", "PublishDispatchEmitter");
                Directory.CreateDirectory(decDir);

                File.WriteAllText(
                    primaryFull,
                    "/// <remarks>Phase192 source sections: PublishDispatchEmitter.Dispatch.cs, PublishDispatchEmitter.Json.cs, PublishDispatchEmitter.JsonValues.cs</remarks>\n"
                    + "internal static partial class PublishDispatchEmitter { }\n");
                var dispatchPath = Path.Combine(decDir, "PublishDispatchEmitter.Dispatch.cs");
                const string cleanDispatch =
                    "internal static partial class PublishDispatchEmitter {\n"
                    + "    static string Emit() => \"router.PublishCompatible(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0));\";\n"
                    + "}\n";
                File.WriteAllText(dispatchPath, cleanDispatch);
                File.WriteAllText(Path.Combine(decDir, "PublishDispatchEmitter.Json.cs"), "internal static partial class PublishDispatchEmitter { }\n");
                File.WriteAllText(Path.Combine(decDir, "PublishDispatchEmitter.JsonValues.cs"), "internal static partial class PublishDispatchEmitter { }\n");

                R5PfeAssertPublishDispatchEmitterContracts(
                    RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(tempRepo, primaryRel));

                File.WriteAllText(
                    dispatchPath,
                    "internal static partial class PublishDispatchEmitter {\n"
                    + "    static string Emit() => \"router.Publish(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(0));\";\n"
                    + "}\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5PfeAssertPublishDispatchEmitterContracts(
                        RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(tempRepo, primaryRel)));

                File.WriteAllText(dispatchPath, cleanDispatch);
                R5PfeAssertPublishDispatchEmitterContracts(
                    RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(tempRepo, primaryRel));
            }
            finally
            {
                if (Directory.Exists(tempRepo))
                    Directory.Delete(tempRepo, recursive: true);
            }

            foreach (var badProfiler in new[]
            {
                "public interface IFoxgloveProfiler { Unity.Profiling.ProfilerMarker Marker { get; } }",
                "public interface IFoxgloveProfiler { global::Unity.Profiling.ProfilerMarker Marker { get; } }",
                "using M = Unity.Profiling.ProfilerMarker;\npublic interface IFoxgloveProfiler { }",
                "public interface IFoxgloveProfiler { void Log() { global::UnityEngine.Debug.Log(\"x\"); } }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5PfeAssertUnityNeutralProfilerContracts(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badProfiler)));
            }
            R5PfeAssertUnityNeutralProfilerContracts(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles("public interface IFoxgloveProfiler { System.IDisposable Sample(string name); }"));

            foreach (var badInboundJson in new[]
            {
                "class C { object x = TypeNameHandling.Auto; }",
                "class C { object x = Newtonsoft.Json.TypeNameHandling.Auto; }",
                "class C { object x = global::Newtonsoft.Json.TypeNameHandling.Auto; }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5PfeAssertInboundJsonTypeHandlingContracts(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badInboundJson)));
            }
            R5PfeAssertInboundJsonTypeHandlingContracts(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles("class C { object x = Newtonsoft.Json.TypeNameHandling.None; }"));

            foreach (var badBinding in new[]
            {
                "class B { private bool PublishPayload(int x) { _backend.Register(x); return true; } }",
                "class B { private bool PublishPayload(int x) { this._backend.Register(x); return true; } }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5PfeAssertCustomPublisherBindingContracts(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badBinding)));
            }
            R5PfeAssertCustomPublisherBindingContracts(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles("class B { private bool PublishPayload(int x) { return _token.Publish(x); } }"));

            foreach (var badFactoryCreate in new[]
            {
                "class P { void Init() { Unity2FoxgloveRos2ContextFactory.Create(); } }",
                "class P { void Init() { Unity2Foxglove.Ros2ForUnity.Unity2FoxgloveRos2ContextFactory.Create(); } }",
                "class P { void Init() { global::Unity2Foxglove.Ros2ForUnity.Unity2FoxgloveRos2ContextFactory.Create(); } }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5PfeAssertNoRos2ContextFactoryCreate(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badFactoryCreate)));
            }
            R5PfeAssertNoRos2ContextFactoryCreate(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles("class P { void Init() { OtherFactory.Create(); } }"));

            foreach (var badCleanup in new[]
            {
                "class P { static void RunTests() { TempMcapHelper.Cleanup(); } }",
                "class P { static void RunTests() { Unity.FoxgloveSDK.Tests.TempMcapHelper.Cleanup(); } }",
                "class P { static void RunTests() { global::Unity.FoxgloveSDK.Tests.TempMcapHelper.Cleanup(); } }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5PfeAssertNoTempMcapHelperCleanup(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badCleanup)));
            }
            R5PfeAssertNoTempMcapHelperCleanup(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles("class P { static void RunTests() { OtherHelper.Cleanup(); } }"));

            foreach (var badGetType in new[]
            {
                "class V { object T(string n) => Type.GetType(n + \", FoxgloveSdk.Tests\"); }",
                "class V { object T(string n) => System.Type.GetType(n + \", FoxgloveSdk.Tests\"); }",
                "class V { object T(string n) => global::System.Type.GetType(n + \", FoxgloveSdk.Tests\"); }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R5PfeAssertNoHardcodedTestAssemblyTypeGetType(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badGetType)));
            }
            R5PfeAssertNoHardcodedTestAssemblyTypeGetType(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles("class V { object T(string n) => System.Type.GetType(n); }"));
        }

        /// <summary>
        /// Verifies that SceneCube rejects uncalled retired PublishRos2SceneUpdate declarations and that
        /// the C++ sidecar contract scans all manifest-included .inl sections and fails closed on manifest drift.
        /// </summary>
        [Fact]
        public void SceneCubeDeclarationAndCppInlManifestContractsCatchMutations()
        {
            var cleanCube = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "public class FoxgloveSceneCubePublisher { private void PublishSceneUpdate() {} }",
                "SyntheticCleanCube.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(cleanCube, "PublishRos2SceneUpdate");

            var badUncalledDecl = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "public class FoxgloveSceneCubePublisher { private void PublishRos2SceneUpdate() {} }",
                "SyntheticBadCubeDecl.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(badUncalledDecl, "PublishRos2SceneUpdate"));

            var tempSrc = Path.Combine(Path.GetTempPath(), "r3psi_cpp_inl_" + Guid.NewGuid().ToString("N"));
            var fragDir = Path.Combine(tempSrc, "unity2foxglove_ros2_bridge");
            Directory.CreateDirectory(fragDir);
            try
            {
                var expectedInls = new[]
                {
                    "SocketPlatform.inl",
                    "BridgeModels.inl",
                    "PublisherContract.inl",
                    "BridgeOptions.inl",
                    "WireFraming.inl",
                    "PublisherRuntime.inl",
                    "SessionWriter.inl",
                    "ProtocolDispatch.inl",
                    "SessionWorkers.inl",
                };
                var facadePath = Path.Combine(tempSrc, "unity2foxglove_ros2_bridge.cpp");
                File.WriteAllText(
                    facadePath,
                    string.Join("\n", expectedInls.Select(n => "#include \"unity2foxglove_ros2_bridge/" + n + "\"")) + "\n");
                foreach (var inl in expectedInls)
                    File.WriteAllText(Path.Combine(fragDir, inl), "void ok_" + Path.GetFileNameWithoutExtension(inl) + "() {}\n");

                R3PsiAssertCppSidecarContractsFromFullPath(facadePath);

                File.WriteAllText(
                    Path.Combine(fragDir, "BridgeOptions.inl"),
                    "const char* msg = \"Phase 94 accepts only IPv4 loopback hosts\";\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3PsiAssertCppSidecarContractsFromFullPath(facadePath));

                File.WriteAllText(Path.Combine(fragDir, "BridgeOptions.inl"), "void ok_BridgeOptions() {}\n");
                File.WriteAllText(
                    Path.Combine(fragDir, "WireFraming.inl"),
                    "const char* err = \"socket read timed out\";\n");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3PsiAssertCppSidecarContractsFromFullPath(facadePath));

                File.WriteAllText(Path.Combine(fragDir, "WireFraming.inl"), "void ok_WireFraming() {}\n");
                File.WriteAllText(Path.Combine(fragDir, "Unexpected.inl"), "void extra() {}\n");
                Assert.Throws<InvalidDataException>(() => R3PsiAssertCppSidecarContractsFromFullPath(facadePath));
            }
            finally
            {
                if (Directory.Exists(tempSrc))
                    Directory.Delete(tempSrc, recursive: true);
            }
        }

        /// <summary>
        /// Verifies RED/GREEN mutation detection for split generate_ros2_cdr_serializers modules,
        /// all five SampleScene MonoBehaviour manager/topic bindings (163-36B-5), and exact
        /// path+value projectName exemption with plain, quoted, and inline-comment YAML scalars.
        /// </summary>
        [Fact]
        public void CdrSplitPackageSampleSceneBindingsAndYamlExemptionMutationsAreCaught()
        {
            var tempRepo = Path.Combine(Path.GetTempPath(), "r6sel_mut_" + Guid.NewGuid().ToString("N"));
            try
            {
                var schemaDir = Path.Combine(tempRepo, "Scripts", "schema");
                var pkgDir = Path.Combine(schemaDir, "generate_ros2_cdr_serializers");
                Directory.CreateDirectory(pkgDir);
                File.WriteAllText(Path.Combine(schemaDir, "generate_ros2_cdr_serializers.py"), "from .generate_ros2_cdr_serializers import *\n");
                File.WriteAllText(Path.Combine(pkgDir, "__init__.py"), "from . import serialization as _s0\nfrom . import cli as _s1\n");
                var serPath = Path.Combine(pkgDir, "serialization.py");
                const string cleanSer = "def emit_quat():\n    return 'value.W'\n";
                File.WriteAllText(serPath, cleanSer);
                File.WriteAllText(Path.Combine(pkgDir, "cli.py"), "def main():\n    return 0\n");

                R6SelAssertCdrGeneratorContracts(tempRepo);

                File.WriteAllText(serPath, "def emit_quat():\n    return 'value?.W ?? 1.0'\n");
                var litEx = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R6SelAssertCdrGeneratorContracts(tempRepo));
                Assert.Contains("FORBIDDEN_CDR_QUATERNION_FALLBACK", litEx.Message, StringComparison.Ordinal);

                File.Delete(serPath);
                var missingEx = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R6SelAssertCdrGeneratorContracts(tempRepo));
                Assert.Contains("MISSING_PKG_SECTION", missingEx.Message, StringComparison.Ordinal);
                File.WriteAllText(serPath, cleanSer);
                R6SelAssertCdrGeneratorContracts(tempRepo);
            }
            finally
            {
                if (Directory.Exists(tempRepo))
                    Directory.Delete(tempRepo, recursive: true);
            }

            const string cleanSceneYaml =
                "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n"
                + "--- !u!114 &1\nMonoBehaviour:\n  m_EditorClassIdentifier: Unity.FoxgloveSDK.Proto::Unity.FoxgloveSDK.Components.FoxgloveCameraPublisher\n  _manager: {fileID: 346350281}\n  _topic: /unity/camera\n"
                + "--- !u!114 &2\nMonoBehaviour:\n  m_EditorClassIdentifier: Unity.FoxgloveSDK.Proto::Unity.FoxgloveSDK.Components.FoxglovePointCloudPublisher\n  _manager: {fileID: 346350281}\n  _topic: /unity/point_cloud\n"
                + "--- !u!114 &3\nMonoBehaviour:\n  m_EditorClassIdentifier: Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveSceneCubePublisher\n  _manager: {fileID: 346350281}\n  _topic: /scene\n"
                + "--- !u!114 &4\nMonoBehaviour:\n  m_EditorClassIdentifier: Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveTransformPublisher\n  _manager: {fileID: 346350281}\n  _topic: /tf\n"
                + "--- !u!114 &5\nMonoBehaviour:\n  m_EditorClassIdentifier: Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveReplayObjectAdapter\n  _manager: {fileID: 346350281}\n";
            R6SelAssertSampleSceneComponentBindings(StructuredYamlContract.ParseUnityYamlLines(cleanSceneYaml.Split('\n')));

            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R6SelAssertSampleSceneComponentBindings(
                    StructuredYamlContract.ParseUnityYamlLines(
                        cleanSceneYaml.Replace("_topic: /unity/camera", "_topic: /wrong/camera").Split('\n'))));
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R6SelAssertSampleSceneComponentBindings(
                    StructuredYamlContract.ParseUnityYamlLines(
                        cleanSceneYaml.Replace("_manager: {fileID: 346350281}\n  _topic: /tf", "_manager: {fileID: 0}\n  _topic: /tf").Split('\n'))));

            const string baseProjectYaml =
                "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n"
                + "--- !u!129 &1\nPlayerSettings:\n"
                + "  companyName: CFLab\n"
                + "  productName: Unity2Foxglove\n"
                + "  metroPackageName: Unity2Foxglove\n"
                + "  metroApplicationDescription: Unity2Foxglove\n"
                + "  metroTileShortName: Unity2Foxglove\n"
                + "  projectName: Untiy2Foxglove\n";
            R6SelAssertProjectSettingsIdentityContracts(StructuredYamlContract.ParseUnityYamlLines(baseProjectYaml.Split('\n')));

            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R6SelAssertProjectSettingsIdentityContracts(
                    StructuredYamlContract.ParseUnityYamlLines(
                        (baseProjectYaml + "--- !u!129 &2\nOtherSettings:\n  projectName: Untiy2Foxglove\n").Split('\n'))));
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R6SelAssertProjectSettingsIdentityContracts(
                    StructuredYamlContract.ParseUnityYamlLines(
                        baseProjectYaml.Replace("projectName: Untiy2Foxglove", "projectName: Untiy2Foxglove_extra").Split('\n'))));
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R6SelAssertProjectSettingsIdentityContracts(
                    StructuredYamlContract.ParseUnityYamlLines(
                        baseProjectYaml.Replace("productName: Unity2Foxglove", "productName: Untiy2Foxglove").Split('\n'))));

            foreach (var yamlVariant in new[]
            {
                "projectName: Untiy2Foxglove",
                "projectName: 'Untiy2Foxglove'",
                "projectName: \"Untiy2Foxglove\"",
                "projectName: Untiy2Foxglove # Unity Cloud",
            })
            {
                var docs = StructuredYamlContract.ParseUnityYamlLines(
                    baseProjectYaml.Replace("projectName: Untiy2Foxglove", yamlVariant).Split('\n'));
                var ps = docs.Select(d => d.Root.GetMapping("PlayerSettings")).FirstOrDefault(m => m != null);
                Assert.NotNull(ps);
                Assert.Equal("Untiy2Foxglove", ps.GetScalar("projectName"));
            }
        }

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private static void R5PfeAssertUnityNeutralProfilerContracts(IEnumerable<CompilationUnitSyntax> profilerRoots)
        {
            RoslynNegativeContractAssert.AssertNoUsingDirective(profilerRoots, "UnityEngine");
            RoslynNegativeContractAssert.AssertNoUsingDirective(profilerRoots, "Unity.Profiling");
            R5PfeAssertNoTokenOrLiteral(profilerRoots, "UnityEngine", StringComparison.Ordinal);
            R5PfeAssertNoTokenOrLiteral(profilerRoots, "Unity.Profiling", StringComparison.Ordinal);
            R5PfeAssertNoNamespaceReference(profilerRoots, "UnityEngine");
            R5PfeAssertNoNamespaceReference(profilerRoots, "Unity.Profiling");
        }

        private static void R5PfeAssertPublishDispatchEmitterContracts(IEnumerable<CompilationUnitSyntax> emitterRoots)
        {
            R5PfeAssertNoTokenOrLiteral(emitterRoots, "JsonConvert.SerializeObject", StringComparison.Ordinal);
            R5PfeAssertNoTokenOrLiteral(
                emitterRoots,
                "router.Publish(((IFoxgloveTopicContractSource)this).FoxgloveLog_GetContract(",
                StringComparison.Ordinal);
            foreach (var root in emitterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<IfStatementSyntax>(),
                    ifs => ifs.Condition is PrefixUnaryExpressionSyntax unary
                           && unary.IsKind(SyntaxKind.LogicalNotExpression)
                           && unary.Operand is InvocationExpressionSyntax inv
                           && string.Equals(inv.Expression.ToString(), "IsAggregateTopic", StringComparison.Ordinal)
                           && (ifs.Statement is ContinueStatementSyntax
                               || (ifs.Statement is BlockSyntax blk
                                   && blk.Statements.Count == 1
                                   && blk.Statements[0] is ContinueStatementSyntax)));
            }
        }

        private static void R5PfeAssertCustomPublisherBindingContracts(IEnumerable<CompilationUnitSyntax> bindingRoots)
        {
            foreach (var root in bindingRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ParameterSyntax>(),
                    p => string.Equals(p.Identifier.ValueText, "payload", StringComparison.Ordinal)
                         && string.Equals(p.Type?.ToString(), "byte[]", StringComparison.Ordinal));
            }
            var publishPayloads = bindingRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "PublishPayload"))
                .ToArray();
            Assert.NotEmpty(publishPayloads);
            RoslynNegativeContractAssert.AssertNoInvocation(
                publishPayloads,
                "Register",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && (string.Equals(ma.Expression.ToString(), "_backend", StringComparison.Ordinal)
                           || string.Equals(ma.Expression.ToString(), "this._backend", StringComparison.Ordinal)));
        }

        private static void R5PfeAssertNoRos2ContextFactoryCreate(IEnumerable<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                roots,
                "Create",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R5PfeIsTypeReceiverNamed(ma.Expression, "Unity2FoxgloveRos2ContextFactory"));
        }

        private static void R5PfeAssertNoTempMcapHelperCleanup(IEnumerable<SyntaxNode> nodes)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                nodes,
                "Cleanup",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R5PfeIsTypeReceiverNamed(ma.Expression, "TempMcapHelper"));
        }

        private static void R5PfeAssertInboundJsonTypeHandlingContracts(IEnumerable<CompilationUnitSyntax> inboundJsonRoots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                inboundJsonRoots,
                "Auto",
                node => node is MemberAccessExpressionSyntax ma
                        && R5PfeIsTypeReceiverNamed(ma.Expression, "TypeNameHandling"));
        }

        private static bool R5PfeIsTypeReceiverNamed(ExpressionSyntax expr, string typeSimpleName)
        {
            var terminal = expr switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };
            return string.Equals(terminal, typeSimpleName, StringComparison.Ordinal);
        }

        private static void R5PfeAssertNoNamespaceReference(IEnumerable<CompilationUnitSyntax> roots, string forbiddenNamespace)
        {
            string Normalize(SyntaxNode node)
            {
                var text = string.Concat(node.DescendantTokens().Select(t => t.Text));
                if (text.StartsWith("global::", StringComparison.Ordinal))
                    text = text.Substring("global::".Length);
                return text;
            }

            bool MatchesNamespace(string normalized)
                => string.Equals(normalized, forbiddenNamespace, StringComparison.Ordinal)
                   || normalized.StartsWith(forbiddenNamespace + ".", StringComparison.Ordinal);

            foreach (var root in roots)
            {
                foreach (var u in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
                {
                    if (u.Name != null && MatchesNamespace(Normalize(u.Name)))
                        Assert.Fail("Forbidden using namespace reference '" + forbiddenNamespace + "': " + u.ToString());
                }
                foreach (var qn in root.DescendantNodes().OfType<QualifiedNameSyntax>())
                {
                    if (MatchesNamespace(Normalize(qn)))
                        Assert.Fail("Forbidden qualified namespace reference '" + forbiddenNamespace + "': " + qn.ToString());
                }
                foreach (var aq in root.DescendantNodes().OfType<AliasQualifiedNameSyntax>())
                {
                    if (MatchesNamespace(Normalize(aq)))
                        Assert.Fail("Forbidden alias-qualified namespace reference '" + forbiddenNamespace + "': " + aq.ToString());
                }
                foreach (var ma in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                {
                    if (MatchesNamespace(Normalize(ma)))
                        Assert.Fail("Forbidden member-access namespace reference '" + forbiddenNamespace + "': " + ma.ToString());
                }
            }
        }

        private static void R5PfeAssertNoHardcodedTestAssemblyTypeGetType(IEnumerable<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                roots,
                "GetType",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R5PfeIsTypeReceiverNamed(ma.Expression, "Type")
                       && inv.ArgumentList.Arguments.Any(a =>
                           a.Expression is BinaryExpressionSyntax b
                           && b.IsKind(SyntaxKind.AddExpression)
                           && b.Right is LiteralExpressionSyntax lit
                           && lit.IsKind(SyntaxKind.StringLiteralExpression)
                           && string.Equals(lit.Token.ValueText, ", FoxgloveSdk.Tests", StringComparison.Ordinal)));
        }

        private static void R5PfeAssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static void R3PsiAssertCppSidecarContractsFromFullPath(string fullPath)
        {
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing ROS2 bridge sidecar source: " + fullPath, fullPath);

            var dir = Path.GetDirectoryName(fullPath)
                      ?? throw new DirectoryNotFoundException("Missing directory for sidecar facade: " + fullPath);
            var expectedIncludes = new[]
            {
                "unity2foxglove_ros2_bridge/SocketPlatform.inl",
                "unity2foxglove_ros2_bridge/BridgeModels.inl",
                "unity2foxglove_ros2_bridge/PublisherContract.inl",
                "unity2foxglove_ros2_bridge/BridgeOptions.inl",
                "unity2foxglove_ros2_bridge/WireFraming.inl",
                "unity2foxglove_ros2_bridge/PublisherRuntime.inl",
                "unity2foxglove_ros2_bridge/SessionWriter.inl",
                "unity2foxglove_ros2_bridge/ProtocolDispatch.inl",
                "unity2foxglove_ros2_bridge/SessionWorkers.inl",
            };
            var facadeIncludes = File.ReadLines(fullPath)
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("#include \"unity2foxglove_ros2_bridge/", StringComparison.Ordinal)
                               && line.EndsWith(".inl\"", StringComparison.Ordinal))
                .Select(line => line.Substring(10, line.Length - 11))
                .ToArray();
            var fragmentDir = Path.Combine(dir, "unity2foxglove_ros2_bridge");
            if (!Directory.Exists(fragmentDir))
                throw new DirectoryNotFoundException("Missing ROS2 bridge sidecar .inl fragment directory: " + fragmentDir);

            var actualIncludes = Directory.GetFiles(fragmentDir, "*.inl", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetRelativePath(dir, p).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            if (!expectedIncludes.SequenceEqual(facadeIncludes, StringComparer.Ordinal)
                || !actualIncludes.SetEquals(expectedIncludes))
            {
                throw new InvalidDataException(
                    "ROS2 bridge sidecar .inl include manifest mismatch. Missing: "
                    + string.Join(", ", expectedIncludes.Except(actualIncludes).OrderBy(x => x, StringComparer.Ordinal))
                    + "; unexpected: "
                    + string.Join(", ", actualIncludes.Except(expectedIncludes).OrderBy(x => x, StringComparer.Ordinal)));
            }

            var cppFiles = new List<string> { fullPath };
            foreach (var inc in expectedIncludes)
                cppFiles.Add(Path.Combine(dir, inc.Replace('/', Path.DirectorySeparatorChar)));
            foreach (var extra in Directory.GetFiles(dir, "*.cpp", SearchOption.AllDirectories)
                         .Concat(Directory.GetFiles(dir, "*.hpp", SearchOption.AllDirectories))
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!cppFiles.Contains(extra, StringComparer.OrdinalIgnoreCase))
                    cppFiles.Add(extra);
            }

            const string script =
                "import pathlib, sys\n"
                + "def lex_cpp(src):\n"
                + "    out, i, n = [], 0, len(src)\n"
                + "    while i < n:\n"
                + "        c = src[i]\n"
                + "        if c == '/' and i + 1 < n and src[i + 1] == '/':\n"
                + "            j = src.find('\\n', i + 2); i = n if j < 0 else j + 1\n"
                + "        elif c == '/' and i + 1 < n and src[i + 1] == '*':\n"
                + "            j = src.find('*/', i + 2); i = n if j < 0 else j + 2\n"
                + "        elif c == 'R' and i + 1 < n and src[i + 1] == '\"':\n"
                + "            j = src.find('(', i + 2)\n"
                + "            if j < 0: i += 2; continue\n"
                + "            delim = ')' + src[i + 2:j] + '\"'\n"
                + "            k = src.find(delim, j + 1)\n"
                + "            body = src[j + 1:k] if k >= 0 else src[j + 1:]\n"
                + "            out.append(('STR', body)); i = n if k < 0 else k + len(delim)\n"
                + "        elif c == '\"':\n"
                + "            i += 1; buf = []\n"
                + "            while i < n:\n"
                + "                ch = src[i]\n"
                + "                if ch == '\\\\' and i + 1 < n: buf.append(src[i + 1]); i += 2\n"
                + "                elif ch == '\"': i += 1; break\n"
                + "                else: buf.append(ch); i += 1\n"
                + "            out.append(('STR', ''.join(buf)))\n"
                + "        elif c == \"'\":\n"
                + "            if i > 0 and (src[i - 1].isalnum() or src[i - 1] == '_'):\n"
                + "                i += 1\n"
                + "            else:\n"
                + "                i += 1\n"
                + "                while i < n:\n"
                + "                    if src[i] == '\\\\' and i + 1 < n: i += 2\n"
                + "                    elif src[i] == \"'\": i += 1; break\n"
                + "                    else: i += 1\n"
                + "        elif c.isdigit():\n"
                + "            j = i + 1\n"
                + "            while j < n and (src[j].isalnum() or src[j] in ('_', \"'\")): j += 1\n"
                + "            out.append(('NUM', src[i:j])); i = j\n"
                + "        elif c.isalpha() or c == '_':\n"
                + "            j = i + 1\n"
                + "            while j < n and (src[j].isalnum() or src[j] == '_'): j += 1\n"
                + "            out.append(('ID', src[i:j])); i = j\n"
                + "        else:\n"
                + "            if not c.isspace(): out.append(('SYM', c))\n"
                + "            i += 1\n"
                + "    return out\n"
                + "for fp in sys.argv[1:]:\n"
                + "    toks = lex_cpp(pathlib.Path(fp).read_text(encoding='utf-8'))\n"
                + "    for k, v in toks:\n"
                + "        if k == 'STR':\n"
                + "            if 'Phase 94 accepts only IPv4 loopback hosts' in v: sys.exit('FORBIDDEN_PHASE94_MSG:' + fp)\n"
                + "            if 'socket read timed out' in v: sys.exit('FORBIDDEN_SOCKET_TIMEOUT_MSG:' + fp)\n"
                + "    for i in range(len(toks) - 9):\n"
                + "        if toks[i:i+10] == [('ID','BridgeNode'),('ID','bridge'),('SYM','('),('ID','node'),('SYM',','),('ID','options'),('SYM','.'),('ID','payload_format'),('SYM',')'),('SYM',';')]:\n"
                + "            sys.exit('FORBIDDEN_SHARED_BRIDGE_NODE:' + fp)\n"
                + "    for i in range(len(toks) - 5):\n"
                + "        if toks[i:i+6] == [('ID','value'),('SYM','('),('STR','op'),('SYM',','),('STR','publish'),('SYM',')')]:\n"
                + "            sys.exit('FORBIDDEN_DEFAULT_PUBLISH_OP:' + fp)\n";

            string pythonExe = null;
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var probe = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    probe.ArgumentList.Add("--version");
                    using (var p = Process.Start(probe))
                    {
                        if (p != null && p.WaitForExit(5000) && p.ExitCode == 0)
                        {
                            pythonExe = candidate;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for C++ lexer probe.");

            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            foreach (var f in cppFiles)
                psi.ArgumentList.Add(f);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "C++ lexer probe timed out.");
                Assert.True(proc.ExitCode == 0, "C++ sidecar violated contract: " + stderr + stdout);
            }
        }

        private static readonly (string EditorClassId, string ManagerFileId, string Topic)[] R6SelExpectedSampleSceneBindings =
        {
            ("Unity.FoxgloveSDK.Proto::Unity.FoxgloveSDK.Components.FoxgloveCameraPublisher", "346350281", "/unity/camera"),
            ("Unity.FoxgloveSDK.Proto::Unity.FoxgloveSDK.Components.FoxglovePointCloudPublisher", "346350281", "/unity/point_cloud"),
            ("Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveSceneCubePublisher", "346350281", "/scene"),
            ("Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveTransformPublisher", "346350281", "/tf"),
            ("Unity.FoxgloveSDK::Unity.FoxgloveSDK.Components.FoxgloveReplayObjectAdapter", "346350281", null),
        };

        private static void R6SelAssertSampleSceneComponentBindings(IReadOnlyList<UnityYamlDocument> sampleSceneDocs)
        {
            var monoBehaviours = sampleSceneDocs
                .Where(d => string.Equals(d.ClassId, "114", StringComparison.Ordinal))
                .Select(d => d.Root.GetMapping("MonoBehaviour"))
                .Where(m => m != null)
                .ToArray();
            Assert.NotEmpty(monoBehaviours);

            foreach (var expected in R6SelExpectedSampleSceneBindings)
            {
                var match = monoBehaviours.FirstOrDefault(mb =>
                    string.Equals(mb.GetScalar("m_EditorClassIdentifier"), expected.EditorClassId, StringComparison.Ordinal)
                    && string.Equals(mb.GetMapping("_manager")?.GetScalar("fileID"), expected.ManagerFileId, StringComparison.Ordinal)
                    && (expected.Topic == null
                        || string.Equals(mb.GetScalar("_topic"), expected.Topic, StringComparison.Ordinal)));
                Assert.True(
                    match != null,
                    "Missing SampleScene MonoBehaviour binding for " + expected.EditorClassId
                    + " (_manager.fileID=" + expected.ManagerFileId
                    + (expected.Topic != null ? ", _topic=" + expected.Topic : string.Empty) + ").");
            }
        }

        private static void R6SelAssertProjectSettingsIdentityContracts(IReadOnlyList<UnityYamlDocument> projectDocs)
        {
            Assert.NotEmpty(projectDocs);
            foreach (var doc in projectDocs)
            {
                R6SelAssertYamlContainsNoFragment(doc.Root, "DefaultCompany", StringComparison.Ordinal);
                R6SelAssertYamlContainsNoFragment(doc.Root, "com.Unity-Technologies.com.unity.template", StringComparison.Ordinal);
                // Narrow exact path+value exemption ONLY for the Unity Cloud projectName, which must match the
                // name of the cloud project; every other path or value fails closed.
                R6SelAssertYamlContainsNoFragment(
                    doc.Root,
                    "Untiy2Foxglove",
                    StringComparison.Ordinal,
                    exactExemptPath: "PlayerSettings.projectName",
                    exactExemptValue: "Untiy2Foxglove");
            }

            var playerSettings = projectDocs
                .Select(d => d.Root.GetMapping("PlayerSettings"))
                .FirstOrDefault(m => m != null);
            Assert.NotNull(playerSettings);
            Assert.Equal("CFLab", playerSettings.GetScalar("companyName"));
            Assert.Equal("Unity2Foxglove", playerSettings.GetScalar("productName"));
            Assert.Equal("Unity2Foxglove", playerSettings.GetScalar("metroPackageName"));
            Assert.Equal("Unity2Foxglove", playerSettings.GetScalar("metroApplicationDescription"));
            Assert.Equal("Unity2Foxglove", playerSettings.GetScalar("metroTileShortName"));
        }

        private static void R6SelAssertCdrGeneratorContracts(string repoRoot)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "repo = pathlib.Path(sys.argv[1])\n"
                + "rel = 'Scripts/schema/generate_ros2_cdr_serializers.py'\n"
                + "p = repo / rel\n"
                + "if not p.is_file(): sys.exit('MISSING_PY_FILE:' + rel)\n"
                + "pkg = p.parent / p.stem\n"
                + "if not pkg.is_dir(): sys.exit('MISSING_PKG_DIR:' + rel)\n"
                + "init_py = pkg / '__init__.py'\n"
                + "if not init_py.is_file(): sys.exit('MISSING_PKG_INIT:' + rel)\n"
                + "init_tree = ast.parse(init_py.read_text(encoding='utf-8'), filename=str(init_py))\n"
                + "declared, seen = [], set()\n"
                + "for stmt in init_tree.body:\n"
                + "    if isinstance(stmt, ast.ImportFrom) and stmt.level == 1:\n"
                + "        if stmt.module:\n"
                + "            m = stmt.module.split('.')[0]\n"
                + "            if m != '__init__':\n"
                + "                if m in seen: sys.exit('DUPLICATE_PKG_SECTION:' + m)\n"
                + "                seen.add(m); declared.append(m)\n"
                + "        else:\n"
                + "            for al in stmt.names:\n"
                + "                if al.name == '*': sys.exit('STAR_PKG_SECTION')\n"
                + "                if al.name == '__init__': continue\n"
                + "                if al.name in seen: sys.exit('DUPLICATE_PKG_SECTION:' + al.name)\n"
                + "                seen.add(al.name); declared.append(al.name)\n"
                + "if not declared: sys.exit('EMPTY_PKG_SECTIONS')\n"
                + "files = [p, init_py]\n"
                + "declared_rel = set()\n"
                + "for name in declared:\n"
                + "    sec = pkg / (name + '.py')\n"
                + "    if not sec.is_file(): sys.exit('MISSING_PKG_SECTION:' + name)\n"
                + "    declared_rel.add(name + '.py')\n"
                + "    files.append(sec)\n"
                + "main_py = pkg / '__main__.py'\n"
                + "if main_py.is_file(): files.append(main_py)\n"
                + "actual_rel = {x.relative_to(pkg).as_posix() for x in pkg.rglob('*.py') if x.relative_to(pkg).as_posix() not in ('__init__.py', '__main__.py')}\n"
                + "if actual_rel != declared_rel: sys.exit('PKG_SECTION_MISMATCH')\n"
                + "for f in files:\n"
                + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
                + "    for n in ast.walk(tree):\n"
                + "        if isinstance(n, ast.Constant) and isinstance(n.value, str) and 'value?.W ?? 1.0' in n.value:\n"
                + "            sys.exit('FORBIDDEN_CDR_QUATERNION_FALLBACK:' + f.name)\n";

            R6SelRunPythonScript(script, repoRoot);
        }

        private static void R6SelRunPythonScript(string script, string repoRoot)
        {
            string pythonExe = null;
            foreach (var candidate in OperatingSystem.IsWindows() ? new[] { "python", "python3" } : new[] { "python3", "python" })
            {
                try
                {
                    var probe = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    probe.ArgumentList.Add("--version");
                    using (var p = Process.Start(probe))
                    {
                        if (p == null)
                            continue;
                        var pOut = p.StandardOutput.ReadToEndAsync();
                        var pErr = p.StandardError.ReadToEndAsync();
                        if (!p.WaitForExit(5000))
                        {
                            try { p.Kill(entireProcessTree: true); } catch { }
                            continue;
                        }
                        _ = pOut.GetAwaiter().GetResult();
                        _ = pErr.GetAwaiter().GetResult();
                        if (p.ExitCode == 0)
                        {
                            pythonExe = candidate;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for split-module AST check.");

            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    Assert.Fail("Python split-module AST check timed out after 30000 ms.");
                }
                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Split Python CDR generator AST check failed: " + stderr + stdout);
            }
        }

        private static void R6SelAssertYamlContainsNoFragment(
            StructuredYamlNode node,
            string fragment,
            StringComparison comparison,
            string exactExemptPath = null,
            string exactExemptValue = null,
            string currentPath = "")
        {
            if (node is StructuredYamlScalar scalar)
            {
                if (exactExemptPath != null
                    && string.Equals(currentPath, exactExemptPath, StringComparison.Ordinal)
                    && string.Equals(scalar.Value, exactExemptValue, StringComparison.Ordinal))
                {
                    return;
                }
                Assert.False(
                    scalar.Value.IndexOf(fragment, comparison) >= 0,
                    "Forbidden YAML scalar fragment '" + fragment + "' at '" + currentPath + "': " + scalar.Value);
            }
            else if (node is StructuredYamlSequence seq)
            {
                for (var i = 0; i < seq.Items.Count; i++)
                    R6SelAssertYamlContainsNoFragment(
                        seq.Items[i],
                        fragment,
                        comparison,
                        exactExemptPath,
                        exactExemptValue,
                        currentPath + "[" + i + "]");
            }
            else if (node is StructuredYamlMapping map)
            {
                foreach (var kv in map.Entries)
                {
                    var childPath = string.IsNullOrEmpty(currentPath) ? kv.Key : currentPath + "." + kv.Key;
                    Assert.False(
                        kv.Key.IndexOf(fragment, comparison) >= 0,
                        "Forbidden YAML key fragment '" + fragment + "' at '" + childPath + "': " + kv.Key);
                    R6SelAssertYamlContainsNoFragment(
                        kv.Value,
                        fragment,
                        comparison,
                        exactExemptPath,
                        exactExemptValue,
                        childPath);
                }
            }
        }
    }
}
