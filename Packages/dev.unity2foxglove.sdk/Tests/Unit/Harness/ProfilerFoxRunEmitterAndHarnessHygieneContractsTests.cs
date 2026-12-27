// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R5 (Profiler, FoxTopicBus, PublishDispatchEmitter, R2FU native boundaries, and harness self-audit/compression/test surface).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces multi-profile Roslyn AST and JSON contracts replacing source-text assertions
    /// in Phase151, Phase153-157, Phase163_44/47-52/54/55, and Phase164_55/57 validations
    /// (Wave 233-R5).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class ProfilerFoxRunEmitterAndHarnessHygieneContractsTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string BridgeRoot = "Packages/dev.unity2foxglove.ros2bridge";
        private const string R2fuRoot = "Packages/dev.unity2foxglove.ros2forunity";

        /// <summary>
        /// Verifies Phase151 profiler neutrality/endian/manual-marker guards, Phase153-155
        /// FoxTopicBus and emitter contracts, Phase156 R2FU provider isolation, and Phase157
        /// inbound JSON type-handling guard.
        /// </summary>
        [Fact]
        public void ProfilerTopicBusEmitterAndR2fuNativeContractsHold()
        {
            var profilerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Abstractions/IFoxgloveProfiler.cs");
            R5PfeAssertUnityNeutralProfilerContracts(profilerRoots);

            var nullProfilerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Profiling/NullProfiler.cs");
            var sampleMethods = nullProfilerRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Sample"))
                .ToArray();
            Assert.NotEmpty(sampleMethods);
            foreach (var sm in sampleMethods)
            {
                Assert.DoesNotContain(sm.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), _ => true);
                Assert.DoesNotContain(sm.DescendantNodes().OfType<ImplicitObjectCreationExpressionSyntax>(), _ => true);
            }

            var mgrPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            R5PfeAssertNoTokenOrLiteral(mgrPubRoots, "FoxgloveManager.PublishRos2", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoInvocation(mgrPubRoots, "PublishRos2");
            foreach (var root in mgrPubRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "PublishRos2", StringComparison.Ordinal));
            }

            var pc2Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                BridgeRoot + "/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrSensorPointCloud2Builder.cs");
            var serializeMethods = pc2Roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Serialize", StringComparison.Ordinal)
                            || string.Equals(m.Identifier.ValueText, "SerializeOwned", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(serializeMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(serializeMethods, "EnsureLittleEndianRuntime");

            var manualProfilerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase151ManualAcceptance.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                manualProfilerRoots,
                "ProfilerMarker",
                oc => oc.ArgumentList != null
                      && oc.ArgumentList.Arguments.Any(a => a.Expression is InterpolatedStringExpressionSyntax));
            RoslynNegativeContractAssert.AssertNoInvocation(
                manualProfilerRoots,
                "BeginSample",
                inv => inv.ArgumentList.Arguments.Any(a => a.Expression is InterpolatedStringExpressionSyntax));
            RoslynNegativeContractAssert.AssertNoInvocation(
                manualProfilerRoots,
                "Sample",
                inv => inv.ArgumentList.Arguments.Any(a => a.Expression is InterpolatedStringExpressionSyntax));

            var busRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/FoxRun/FoxTopicBus.cs");
            foreach (var root in busRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CastExpressionSyntax>(),
                    c => c.Type is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ObjectKeyword)
                         && string.Equals(c.Expression.ToString(), "envelope.Payload", StringComparison.Ordinal));
            }

            var goldenRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Fixtures/FoxRunGenerationModelFixture_FoxRun.golden.cs");
            R5PfeAssertNoTokenOrLiteral(goldenRoots, "topic=/debug/value\nencoding=json\nschema=", StringComparison.Ordinal);

            var emitterRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                CoreRoot + "/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            R5PfeAssertPublishDispatchEmitterContracts(emitterRoots);

            var jsonSchemaRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/FoxRun/FoxRunJsonSchemaBuilder.cs");
            foreach (var root in jsonSchemaRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<SwitchSectionSyntax>(),
                    sec => sec.Labels.OfType<DefaultSwitchLabelSyntax>().Any()
                           && sec.Statements.SelectMany(s => s.DescendantNodes().OfType<InvocationExpressionSyntax>())
                               .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                                           && string.Equals(ma.Name.Identifier.ValueText, "Append", StringComparison.Ordinal)
                                           && inv.ArgumentList.Arguments.Any(a =>
                                               a.Expression is LiteralExpressionSyntax lit
                                               && lit.IsKind(SyntaxKind.StringLiteralExpression)
                                               && string.Equals(lit.Token.ValueText, "{\"type\":\"string\"}", StringComparison.Ordinal))));
            }

            using (var coreAsmdef = StructuredConfigContract.LoadJsonDocument(CoreRoot + "/Runtime/Unity.FoxgloveSDK.asmdef"))
                R5PfeAssertJsonContainsNoFragment(coreAsmdef.RootElement, "Unity2Foxglove.Ros2ForUnity", StringComparison.Ordinal);

            var providerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Runtime/Native/FoxRun/FoxRunRos2TransportProvider.cs");
            R5PfeAssertNoRos2ContextFactoryCreate(providerRoots);

            var bindingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs");
            R5PfeAssertCustomPublisherBindingContracts(bindingRoots);

            var inboundJsonRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/FoxRun/FoxRunInboundJson.cs");
            R5PfeAssertInboundJsonTypeHandlingContracts(inboundJsonRoots);
            var settingsField = typeof(FoxRunInboundJson).GetField(
                "GeneratedObjectSettings",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(settingsField);
            var generatedSettings = Assert.IsType<JsonSerializerSettings>(settingsField.GetValue(null));
            Assert.Equal(TypeNameHandling.None, generatedSettings.TypeNameHandling);
        }

        /// <summary>
        /// Verifies RED/GREEN mutation detection for PublishDispatchEmitter Decomposed shards,
        /// qualified Unity.Profiling/UnityEngine references, qualified TypeNameHandling.Auto,
        /// and R2FU PublishPayload _backend.Register regression guards.
        /// </summary>
        [Fact]
        public void R5DecomposedEmitterQualifiedNamespaceTypeHandlingAndBindingMutationsAreCaught()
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
        /// Verifies Phase163_44/47-52/54/55 and Phase164_55/57 harness lifecycle, MCAP compression
        /// exceptions, validation self-audit hygiene, cursor endpoint pooling, and test optimization guards.
        /// </summary>
        [Fact]
        public void HarnessSelfAuditCompressionAndTestSurfaceContractsHold()
        {
            var programRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Program.cs");
            var runTestsMethods = programRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "RunTests"))
                .ToArray();
            Assert.NotEmpty(runTestsMethods);
            R5PfeAssertNoTempMcapHelperCleanup(runTestsMethods);

            var compressionRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Common/McapCompression.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                compressionRoots,
                "InvalidOperationException",
                oc => oc.ArgumentList != null
                      && oc.ArgumentList.Arguments.Any(a =>
                          a.Expression.ToString().IndexOf("LZ4 decompressed size mismatch", StringComparison.Ordinal) >= 0
                          || a.Expression.ToString().IndexOf("Zstd decompressed size mismatch", StringComparison.Ordinal) >= 0));

            var phase50Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Phase50Validation.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                phase50Roots,
                "Contains",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "source", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Any(a =>
                           a.Expression is LiteralExpressionSyntax lit
                           && lit.IsKind(SyntaxKind.StringLiteralExpression)
                           && string.Equals(lit.Token.ValueText, "len > int.MaxValue", StringComparison.Ordinal)));

            var phase75Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Phase75Validation.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                phase75Roots,
                "GetFiles",
                inv => inv.ArgumentList.Arguments.Any(a =>
                    a.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && string.Equals(lit.Token.ValueText, "FoxgloveCameraPublisher*.cs", StringComparison.Ordinal)));

            var phase77Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Phase77Validation.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                phase77Roots,
                "Exists",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && R5PfeIsTypeReceiverNamed(ma.Expression, "Directory")
                       && inv.ArgumentList.Arguments.Any(a =>
                           a.Expression is InvocationExpressionSyntax inner
                           && inner.ArgumentList.Arguments.Any(ia =>
                               ia.Expression is LiteralExpressionSyntax lit
                               && lit.IsKind(SyntaxKind.StringLiteralExpression)
                               && string.Equals(lit.Token.ValueText, ".git", StringComparison.Ordinal))));

            foreach (var pPath in new[]
            {
                CoreRoot + "/Tests/Runtime/Phase83Validation.cs",
                CoreRoot + "/Tests/Runtime/Phase84Validation.cs",
            })
            {
                var pRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(pPath);
                foreach (var root in pRoots)
                {
                    Assert.DoesNotContain(
                        root.DescendantNodes().OfType<ReturnStatementSyntax>(),
                        r => r.Expression != null
                             && string.Equals(r.Expression.ToString(), "string.Empty", StringComparison.Ordinal));
                }
            }

            var p111fRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Phase111FValidation.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(p111fRoots, "oldLifecycle");

            var p100Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Phase100Validation.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(p100Roots, "FindMethodSignature");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(p100Roots, "MethodSignatureRegexes");
            foreach (var root in p100Roots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<IfStatementSyntax>(),
                    ifs => SyntaxFactory.AreEquivalent(ifs.Condition, SyntaxFactory.ParseExpression("source[i] == '{'"))
                           && ifs.Statement.ToString().IndexOf("depth++", StringComparison.Ordinal) >= 0);
            }

            var p141fRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/FoxServiceDtoGraphWalkerConvergenceValidation.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                p141fRoots,
                "Combine",
                inv => inv.ArgumentList.Arguments.Count >= 5
                       && R5PfeIsStaticMemberAccess(inv.ArgumentList.Arguments[0].Expression, "AppContext", "BaseDirectory")
                       && inv.ArgumentList.Arguments.Skip(1).Take(4).All(a =>
                           a.Expression is LiteralExpressionSyntax lit
                           && lit.IsKind(SyntaxKind.StringLiteralExpression)
                           && string.Equals(lit.Token.ValueText, "..", StringComparison.Ordinal)));

            var p116Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Phase116Validation.cs");
            R5PfeAssertNoHardcodedTestAssemblyTypeGetType(p116Roots);
            RoslynNegativeContractAssert.AssertNoInvocation(
                p116Roots,
                "GetReferencedAssemblies",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "dto.Assembly", StringComparison.Ordinal));

            var p127Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs");
            R5PfeAssertNoTokenOrLiteral(p127Roots, "ros2forunity.runtime.jazzy.win64/runtime/ros2forunity", StringComparison.Ordinal);

            var p132CamRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Samples~/ROS2 Standard Message Expansion/Phase132StandardCameraSource.cs");
            foreach (var root in p132CamRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => R5PfeIsTypeReceiverNamed(a.Left, "D")
                         && a.Right is InvocationExpressionSyntax inv
                         && inv.Expression is MemberAccessExpressionSyntax ma
                         && R5PfeIsTypeReceiverNamed(ma.Expression, "Array")
                         && ma.Name is GenericNameSyntax g
                         && string.Equals(g.Identifier.ValueText, "Empty", StringComparison.Ordinal)
                         && g.TypeArgumentList.Arguments.Count == 1
                         && R5PfeIsDoubleType(g.TypeArgumentList.Arguments[0])
                         && inv.ArgumentList.Arguments.Count == 0);
            }

            var p138mRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Phase138MValidation.cs");
            R5PfeAssertNoHardcodedTestAssemblyTypeGetType(p138mRoots);

            var p138iRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Phase138IValidation.cs");
            R5PfeAssertNoTokenOrLiteral(p138iRoots, @"m_Layer:\s*2\s+m_Name:\s*Vehicle", StringComparison.Ordinal);

            var p139bRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/Phase139BValidation.cs");
            foreach (var root in p139bRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.GreaterThanExpression)
                         && b.Left.ToString().EndsWith("Content.Headers.ContentLength", StringComparison.Ordinal)
                         && string.Equals(b.Right.ToString(), "0", StringComparison.Ordinal));
            }

            var cursorRoots = R5PfeParseWithPartials(CoreRoot + "/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var readBodyMethods = cursorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ReadBody"))
                .ToArray();
            Assert.NotEmpty(readBodyMethods);
            foreach (var rb in readBodyMethods)
            {
                Assert.DoesNotContain(
                    rb.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                           && pt.Keyword.IsKind(SyntaxKind.CharKeyword)
                           && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                               SyntaxFactory.AreEquivalent(s, SyntaxFactory.ParseExpression("maxBodyBytes + 1")))));
            }
            var tryWriteBytesMethods = cursorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryWrite"))
                .Where(m => m.ParameterList.Parameters.Count == 4
                            && string.Equals(m.ParameterList.Parameters[2].Type?.ToString(), "byte[]", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(tryWriteBytesMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(tryWriteBytesMethods, "IsCorsOriginAllowed");

            var perfRunnerRoots = R5PfeParseWithPartials(
                CoreRoot + "/Tests/Performance/PerformanceRunner.cs");
            var timedScenarioMethods = perfRunnerRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TimedScenario"))
                .ToArray();
            Assert.NotEmpty(timedScenarioMethods);
            foreach (var ts in timedScenarioMethods)
            {
                Assert.DoesNotContain(
                    ts.DescendantTrivia(),
                    tr => tr.IsKind(SyntaxKind.SingleLineCommentTrivia)
                          && tr.ToString().IndexOf("GC before warmup", StringComparison.Ordinal) >= 0);
            }

            var aggEmitterPaths = new[]
            {
                CoreRoot + "/Tests/Unit/FoxRun/FoxRunAggregationEmitterTests.cs",
                CoreRoot + "/Tests/Unit/Decomposed/FoxRun/FoxRunAggregationEmitterTests/AggregateMessagePackEmitsOneDirectStableMapBuilderWithoutJsonFallback.cs",
                CoreRoot + "/Tests/Unit/Decomposed/FoxRun/FoxRunAggregationEmitterTests/NullableIntegralFieldEmitsNumericJsonForSinkFanout.cs",
            };
            var aggEmitterRoots = aggEmitterPaths
                .SelectMany(p => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(p))
                .ToArray();
            foreach (var root in aggEmitterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "BasicReferences", StringComparison.Ordinal)
                         && m.ReturnType is ArrayTypeSyntax retArr
                         && R5PfeIsTypeNamed(retArr.ElementType, "MetadataReference"));
            }

            var confReaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/McapConformance/McapConformanceReader.cs");
            var serializeRecords = confReaderRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "SerializeRecords"))
                .ToArray();
            Assert.NotEmpty(serializeRecords);
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                serializeRecords,
                "List",
                oc => R5PfeTryGetGenericName(oc.Type, out var g)
                      && g.TypeArgumentList.Arguments.Count == 1
                      && R5PfeIsTypeNamed(g.TypeArgumentList.Arguments[0], "SerializableMcapRecord"));

            var caseRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/Runtime/PhaseValidationCase.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(caseRoots, "System.Linq");
            var matchesMethods = caseRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Matches"))
                .ToArray();
            Assert.NotEmpty(matchesMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                matchesMethods,
                "Any",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && ma.Expression is InvocationExpressionSyntax inner
                       && string.Equals(inner.Expression.ToString(), "AllFlags", StringComparison.Ordinal));
        }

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

        private static bool R5PfeIsStaticMemberAccess(ExpressionSyntax expr, string typeSimpleName, string memberName)
        {
            return expr is MemberAccessExpressionSyntax ma
                   && R5PfeIsTypeReceiverNamed(ma.Expression, typeSimpleName)
                   && string.Equals(ma.Name.Identifier.ValueText, memberName, StringComparison.Ordinal);
        }

        private static bool R5PfeIsDoubleType(TypeSyntax typeSyntax)
        {
            return (typeSyntax is PredefinedTypeSyntax pt && pt.Keyword.IsKind(SyntaxKind.DoubleKeyword))
                   || R5PfeIsTypeNamed(typeSyntax, "Double");
        }

        private static bool R5PfeIsTypeNamed(TypeSyntax typeSyntax, string typeSimpleName)
        {
            var terminal = typeSyntax switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };
            return string.Equals(terminal, typeSimpleName, StringComparison.Ordinal);
        }

        private static bool R5PfeTryGetGenericName(TypeSyntax typeSyntax, out GenericNameSyntax genericName)
        {
            genericName = typeSyntax switch
            {
                GenericNameSyntax g => g,
                QualifiedNameSyntax q when q.Right is GenericNameSyntax qg => qg,
                AliasQualifiedNameSyntax a when a.Name is GenericNameSyntax ag => ag,
                _ => null,
            };
            return genericName != null;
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

        private static IReadOnlyList<CompilationUnitSyntax> R5PfeParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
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

        private static void R5PfeAssertJsonContainsNoFragment(
            JsonElement element,
            string fragment,
            StringComparison comparison)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(
                            prop.Name.IndexOf(fragment, comparison) >= 0,
                            "Forbidden JSON key fragment '" + fragment + "': " + prop.Name);
                        R5PfeAssertJsonContainsNoFragment(prop.Value, fragment, comparison);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        R5PfeAssertJsonContainsNoFragment(item, fragment, comparison);
                    break;
                case JsonValueKind.String:
                    var val = element.GetString() ?? string.Empty;
                    Assert.False(
                        val.IndexOf(fragment, comparison) >= 0,
                        "Forbidden JSON string fragment '" + fragment + "': " + val);
                    break;
            }
        }
    }
}
