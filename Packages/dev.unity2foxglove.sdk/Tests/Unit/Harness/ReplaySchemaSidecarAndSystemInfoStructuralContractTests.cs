// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, and structured C++ contracts for the OpenH264 probe, schema evidence UX, replay pose arbitration, SystemInfo publisher, and FoxRun schema cache/hashing optimizations.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for the OpenH264 source-only probe, schema evidence
    /// identity UX, replay pose ownership arbitration, SystemInfo publisher, and FoxRun
    /// schema-info cache, validator, and hashing optimizations.
    /// </summary>
    public sealed class ReplaySchemaSidecarAndSystemInfoStructuralContractTests
    {
        private const string TestsCsprojPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        private static readonly string[] UnityRuntimeSymbols =
        {
            "UNITY_5_3_OR_NEWER",
        };

        private static readonly string[] UnityEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
        };

        /// <summary>
        /// Verifies the promoted OpenH264 output mode, probe publisher gating/conversion,
        /// sidecar pipe redirection, and native C++ encoder helper contracts.
        /// </summary>
        [Fact]
        public void OpenH264ProbeAndNativeHelperContractsHold()
        {
            var modeRoot = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraOutputMode.cs",
                Array.Empty<string>());
            var modeEnum = modeRoot.DescendantNodes().OfType<EnumDeclarationSyntax>()
                .First(e => e.Identifier.ValueText == "CameraOutputMode");
            Assert.Contains(modeEnum.Members, m => m.Identifier.ValueText == "H264OpenH264");

            var probe = ParseCSharpUnit(
                "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs",
                UnityRuntimeSymbols);
            Assert.Contains(probe.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString() == "AddComponentMenu"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Count == 1
                    && ExtractLiteral(a.ArgumentList.Arguments[0].Expression)
                        == "Foxglove/Experimental/OpenH264 Source Probe Publisher");
            AssertStringConstant(probe, "ProbeTopic", "/unity/camera/openh264_probe");
            AssertStringConstant(probe, "ProbeSchema", "foxglove.CompressedVideo");

            var drain = LocateMethod(probe, "DrainAccessUnits");
            Assert.Contains(drain.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraCompressedVideoBuilder.Serialize"
                    && i.ArgumentList.Arguments.Any(a =>
                        a.Expression.ToString() == "CameraCompressedVideoBuilder.H264Format"));

            var lateUpdate = LocateMethod(probe, "LateUpdate");
            Assert.Contains(lateUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ShouldPreparePublishPayload");
            Assert.Contains(lateUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ShouldPublishNow");
            Assert.Contains(lateUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AsyncGPUReadback.Request");

            var convert = LocateMethod(probe, "TryConvertRgb24ToI420");
            Assert.Contains(convert.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon != null
                    && a.NameColon.Name.Identifier.ValueText == "flipVertical"
                    && a.Expression.ToString() == "true");

            var sidecar = ParseCSharpUnit(
                "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs",
                Array.Empty<string>());
            var startInfo = LocateMethod(sidecar, "CreateStartInfo");
            AssertInitializerAssignment(startInfo, "UseShellExecute", "false");
            AssertInitializerAssignment(startInfo, "RedirectStandardInput", "true");
            AssertInitializerAssignment(startInfo, "RedirectStandardOutput", "true");
            AssertInitializerAssignment(startInfo, "RedirectStandardError", "true");
            Assert.NotNull(LocateMethod(sidecar, "ReadLittleEndianLength"));
            Assert.NotNull(LocateMethod(sidecar, "TryDequeueAccessUnit"));
            Assert.Contains(sidecar.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "LastStderrLine"
                    && !p.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));

            var cppTokens = TokenizeCppCodeOnly(ReadNormalizedText("Scripts/native/openh264_probe/openh264_probe_encoder.cpp"));
            AssertTokenSequence(cppTokens, "api", ".", "createEncoder", "=", "&", "WelsCreateSVCEncoder");
            AssertTokenSequence(cppTokens, "api", ".", "destroyEncoder", "=", "&", "WelsDestroySVCEncoder");
            AssertTokenSequence(cppTokens, "encoder", "->", "InitializeExt", "(", "&", "params", ")");
            AssertTokenSequence(cppTokens, "encoder", "->", "EncodeFrame", "(", "&", "picture", ",", "&", "info", ")");
            AssertTokenSequence(cppTokens, "std", "::", "cout", ".", "write", "(");
            AssertTokenSequence(cppTokens, "bool", "WriteLittleEndianLength", "(", "uint32_t", "length", ")");
            AssertTokenSequence(cppTokens, "!", "WriteLittleEndianLength", "(");
            AssertTokenSequence(cppTokens, "std", "::", "cerr", "<<");
            AssertTokenSequence(cppTokens, "params", ".", "iUsageType", "=", "CAMERA_VIDEO_REAL_TIME");
            AssertTokenSequence(cppTokens, "params", ".", "iRCMode", "=", "RC_BITRATE_MODE");
            AssertTokenSequence(cppTokens, "uiSliceMode", "=", "SM_SINGLE_SLICE");
            AssertTokenSequence(cppTokens, "int", "videoFormat", "=", "videoFormatI420");
        }

        /// <summary>
        /// Verifies schema evidence identity mode defaults, sidecar hash sourcing, Manager
        /// recording startup staging, shared path resolution, and Inspector controls.
        /// </summary>
        [Fact]
        public void SchemaEvidenceIdentityUxAndSidecarWiringHold()
        {
            var manager = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs",
                UnityRuntimeSymbols);
            var sourceVar = LocateFieldVar(manager, "_identityModeSource");
            var sourceDecl = (FieldDeclarationSyntax)sourceVar.Parent.Parent;
            Assert.Contains(sourceDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(sourceDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("SchemaIdentityModeSource", sourceDecl.Declaration.Type.ToString());

            var overrideVar = LocateFieldVar(manager, "_identityModeOverride");
            var overrideDecl = (FieldDeclarationSyntax)overrideVar.Parent.Parent;
            Assert.Contains(overrideDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(overrideDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("SchemaIdentityMode", overrideDecl.Declaration.Type.ToString());
            Assert.NotNull(overrideVar.Initializer);
            Assert.Equal("SchemaIdentityMode.Off", overrideVar.Initializer.Value.ToString());
            Assert.Contains(manager.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "EffectiveSchemaIdentityMode"
                    && p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && !p.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));

            var sidecarWriter = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Recording/SchemaEvidenceSidecarWriter.cs",
                Array.Empty<string>());
            Assert.Contains(sidecarWriter.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left is ImplicitElementAccessSyntax idx
                    && idx.ArgumentList.Arguments.Count == 1
                    && ExtractLiteral(idx.ArgumentList.Arguments[0].Expression) == "globalManifestHash"
                    && a.Right.ToString() == "foxRunHash ?? string.Empty");

            var manifestWriter = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestWriter.cs",
                UnityEditorSymbols);
            Assert.Contains(manifestWriter.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "WriteIfChanged"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "Path.Combine(outputDirectory, ManifestHashFileName)"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "manifest.GlobalManifestHash + \"\\n\"");

            var setup = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Setup.cs",
                UnityRuntimeSymbols);
            var setupRecording = LocateMethod(setup, "SetupRecording");
            Assert.Contains(setupRecording.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("bool", setupRecording.ReturnType.ToString());
            Assert.Contains(setup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SchemaEvidenceSidecarWriter.StageSidecar");
            Assert.Contains(setup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SchemaEvidenceSidecarWriter.PublishStagedSidecar");
            Assert.Contains(setup.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "EffectiveSchemaIdentityMode");
            Assert.Contains(setup.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.Name.Identifier.ValueText == "ReplayStartHadSchemaMismatch");
            Assert.Contains(GatherLiterals(setup),
                s => s.IndexOf("mixed replay/live data", StringComparison.Ordinal) >= 0);

            var server = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs",
                UnityRuntimeSymbols);
            Assert.Contains(server.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax notExpr
                    && notExpr.IsKind(SyntaxKind.LogicalNotExpression)
                    && notExpr.Operand.ToString() == "SetupRecording()");

            var paths = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs",
                UnityEditorSymbols);
            AssertStringConstant(paths, "DefaultCurrentEvidenceRoot", "Assets/Generated");
            Assert.NotNull(LocateMethod(paths, "ResolveFoxRunOutputDirectory"));
            Assert.NotNull(LocateMethod(paths, "ResolveUnity2FoxgloveOutputDirectory"));

            var codegen = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs",
                UnityEditorSymbols);
            Assert.Contains(codegen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Unity2FoxgloveSchemaEvidencePaths.ResolveFoxRunOutputDirectory");

            var playHook = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestPlayModeHook.cs",
                UnityEditorSymbols);
            Assert.Contains(playHook.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxrunCodeGenerator.GenerateManifestFilesOnlyWithResult"
                    && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(playHook.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Unity2FoxgloveSchemaManifestGenerator.GenerateArtifacts"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "refresh.Manifest");

            var aggregateGen = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Editor/SchemaManifest/Unity2FoxgloveSchemaManifestGenerator.cs",
                UnityEditorSymbols);
            Assert.Contains(aggregateGen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Unity2FoxgloveSchemaEvidencePaths.ResolveUnity2FoxgloveOutputDirectory");

            var mcapEditor = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs",
                UnityEditorSymbols);
            var editorLiterals = GatherLiterals(mcapEditor);
            foreach (var expected in new[]
            {
                "Schema Evidence (Advanced)",
                "_identityModeSource",
                "_identityModeOverride",
                "Apply Project Defaults",
                "Refresh Evidence Now",
                "Edit Project Settings",
                "Open Current Evidence",
                "Copy Hash",
            })
            {
                Assert.Contains(expected, editorLiterals);
            }

            AssertTestProjectCompiles("Phase115BValidation.cs");
        }

        /// <summary>
        /// Verifies context-rich replay event forwarding, pose ownership arbitration,
        /// trace hook default-off state, and informational contention logging.
        /// </summary>
        [Fact]
        public void ReplayPoseOwnershipArbitrationAndForwardingHold()
        {
            var replayForwarders = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.ReplayForwarders.cs",
                UnityRuntimeSymbols);
            Assert.Contains(replayForwarders.DescendantNodes().OfType<EventDeclarationSyntax>(),
                e => e.Identifier.ValueText == "OnReplayMessageContext"
                    && e.Type.ToString() == "Action<ReplayMessageContext>"
                    && !e.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.Contains(replayForwarders.DescendantNodes().OfType<EventDeclarationSyntax>(),
                e => e.Identifier.ValueText == "OnReplayMessage"
                    && !e.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));

            var orchestrator = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayOrchestrator.cs",
                Array.Empty<string>());
            Assert.NotNull(LocateFieldVar(orchestrator, "_replayContextForwarder"));

            var adapter = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs",
                UnityRuntimeSymbols);
            var arbiterVar = LocateFieldVar(adapter, "_poseArbiter");
            var arbiterDecl = (FieldDeclarationSyntax)arbiterVar.Parent.Parent;
            Assert.DoesNotContain(arbiterDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("ReplayPoseOwnershipArbiter", arbiterDecl.Declaration.Type.ToString());

            var onReplay = LocateMethod(adapter, "OnReplayMessage");
            Assert.Single(onReplay.ParameterList.Parameters);
            Assert.Equal("ReplayMessageContext", onReplay.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("context", onReplay.ParameterList.Parameters[0].Identifier.ValueText);

            Assert.Contains(adapter.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_poseArbiter.OfferPose");
            Assert.Contains(adapter.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_poseArbiter.EndInitDeferral");
            Assert.NotNull(LocateMethod(adapter, "ApplyPoseSample"));
            Assert.NotNull(LocateMethod(adapter, "ApplySceneVisuals"));
            Assert.Contains(adapter.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "target.localScale");

            var traceVar = LocateFieldVar(adapter, "ReplayPoseTraceEnabled");
            var traceDecl = (FieldDeclarationSyntax)traceVar.Parent.Parent;
            Assert.Contains(traceDecl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("false", traceVar.Initializer.Value.ToString());
            var traceMethod = LocateMethod(adapter, "TracePoseWrite");
            Assert.Contains(GatherLiterals(traceMethod), s => s.IndexOf("channel=", StringComparison.Ordinal) >= 0);

            var contentionCalls = adapter.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => GatherLiterals(i).Any(s =>
                    s.IndexOf("Pose ownership contention skipped", StringComparison.Ordinal) >= 0))
                .ToList();
            Assert.Single(contentionCalls);
            Assert.Equal("Debug.Log", contentionCalls[0].Expression.ToString());
            var contentionInterpolations = contentionCalls[0].ArgumentList
                .DescendantNodes()
                .OfType<InterpolatedStringExpressionSyntax>()
                .ToList();
            Assert.Contains(contentionInterpolations, expr =>
                HasInterpolatedField(expr, "topic='", "context.Topic", "'"));
            Assert.Contains(contentionInterpolations, expr =>
                HasInterpolatedField(expr, "schema='", "context.SchemaName", "'"));
        }

        private static bool HasInterpolatedField(
            InterpolatedStringExpressionSyntax expr,
            string precedingSuffix,
            string expressionText,
            string followingPrefix)
        {
            var contents = expr.Contents;
            for (var i = 1; i + 1 < contents.Count; i++)
            {
                if (contents[i - 1] is InterpolatedStringTextSyntax before
                    && contents[i] is InterpolationSyntax interp
                    && contents[i + 1] is InterpolatedStringTextSyntax after
                    && before.TextToken.ValueText.EndsWith(precedingSuffix, StringComparison.Ordinal)
                    && interp.Expression.ToString() == expressionText
                    && after.TextToken.ValueText.StartsWith(followingPrefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Verifies the SystemInfo publisher inheritance, default topic, JSON-only schema,
        /// 14 telemetry JSON fields, 5 Hz rate cap, and schema registry definition.
        /// </summary>
        [Fact]
        public void SystemInfoPublisherAndSchemaContractsHold()
        {
            var publisher = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs",
                UnityEditorSymbols);
            var cls = publisher.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxgloveSystemInfoPublisher");
            Assert.NotNull(cls.BaseList);
            Assert.Contains(cls.BaseList.Types, t => t.Type.ToString() == "FoxglovePublisherBase");

            var reset = LocateMethod(cls, "Reset");
            Assert.Contains(reset.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_topic" && ExtractLiteral(a.Right) == "/sysinfo");

            var supportsProto = cls.Members.OfType<PropertyDeclarationSyntax>()
                .First(p => p.Identifier.ValueText == "SupportsProtobufEncoding");
            Assert.NotNull(supportsProto.ExpressionBody);
            Assert.Equal("false", supportsProto.ExpressionBody.Expression.ToString());

            var onValidate = LocateMethod(cls, "OnValidate");
            Assert.Contains(onValidate.Modifiers, m => m.IsKind(SyntaxKind.ProtectedKeyword));
            Assert.Contains(onValidate.Modifiers, m => m.IsKind(SyntaxKind.OverrideKeyword));
            Assert.Contains(onValidate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "base.OnValidate" && i.ArgumentList.Arguments.Count == 0);

            var maxRateVar = LocateFieldVar(cls, "MaxPublishRateHz");
            var maxRateDecl = (FieldDeclarationSyntax)maxRateVar.Parent.Parent;
            Assert.Contains(maxRateDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(maxRateDecl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("float", maxRateDecl.Declaration.Type.ToString());
            Assert.Equal("5f", maxRateVar.Initializer.Value.ToString());

            Assert.Contains(cls.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Mathf.Min"
                    && i.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "MaxPublishRateHz"));

            var dto = publisher.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxgloveSystemInfoMessage");
            Assert.Contains(dto.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "FoxgloveSchema"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Count == 1
                    && ExtractLiteral(a.ArgumentList.Arguments[0].Expression) == "unity2foxglove.SystemInfo");

            var jsonPropNames = dto.Members.OfType<PropertyDeclarationSyntax>()
                .SelectMany(p => p.AttributeLists.SelectMany(al => al.Attributes))
                .Where(a => a.Name.ToString() == "JsonProperty" && a.ArgumentList != null && a.ArgumentList.Arguments.Count == 1)
                .Select(a => ExtractLiteral(a.ArgumentList.Arguments[0].Expression))
                .ToList();
            foreach (var field in new[]
            {
                "timestamp",
                "frameTimeMs",
                "fps",
                "gcMemoryMB",
                "monoUsedMemoryMB",
                "totalAllocatedMemoryMB",
                "totalReservedMemoryMB",
                "systemMemorySizeMB",
                "processorCount",
                "processorType",
                "graphicsDeviceName",
                "graphicsMemorySizeMB",
                "platform",
                "unityVersion",
            })
            {
                Assert.Contains(field, jsonPropNames);
            }

            var schemaDefs = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Registry/FoxgloveSchemaDefinitions.cs",
                Array.Empty<string>());
            AssertStringConstant(schemaDefs, "SystemInfoSchemaName", "unity2foxglove.SystemInfo");
            var defLiterals = GatherLiterals(schemaDefs);
            Assert.Contains(defLiterals, s => s.IndexOf("frameTimeMs", StringComparison.Ordinal) >= 0);
            Assert.Contains(defLiterals, s => s.IndexOf("fps", StringComparison.Ordinal) >= 0);
            Assert.Contains(defLiterals, s => s.IndexOf("unityVersion", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies generated schema caching, single-pass manifest counting, topic group
        /// materialization, cached Roslyn metadata references, and lookup-table hex hashing.
        /// </summary>
        [Fact]
        public void FoxRunSchemaCacheCountingValidationAndHashingOptimizationsHold()
        {
            var registry = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSchemaInfoRegistry.cs",
                UnityRuntimeSymbols);
            Assert.NotNull(LocateFieldVar(registry, "GeneratedSchemaCache"));
            var register = LocateMethod(registry, "RegisterGeneratedSchemas");
            Assert.Contains(register.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Content"
                    && a.Right.ToString() == "GetOrBuildGeneratedSchema(contract)");
            var getOrBuild = LocateMethod(registry, "GetOrBuildGeneratedSchema");
            Assert.Contains(getOrBuild.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GeneratedSchemaCache.TryGetValue");
            Assert.Contains(getOrBuild.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxRunJsonSchemaBuilder.Build"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "contract");
            var reset = LocateMethod(registry, "ResetState");
            Assert.Contains(reset.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GeneratedSchemaCache.Clear" && i.ArgumentList.Arguments.Count == 0);

            var writer = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs",
                Array.Empty<string>());
            foreach (var name in new[] { "GenerateSource", "VerifyGeneratedInfo" })
            {
                var method = LocateMethod(writer, name);
                Assert.Contains(method.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "counts"
                        && v.Initializer != null
                        && v.Initializer.Value.ToString() == "CountManifest(manifest)");
            }

            var countMethod = LocateMethod(writer, "CountManifest");
            var typeLoop = countMethod.DescendantNodes().OfType<ForEachStatementSyntax>()
                .First(f => f.Identifier.ValueText == "type" && f.Expression.ToString() == "types");
            Assert.Contains(typeLoop.DescendantNodes().OfType<ForEachStatementSyntax>(),
                f => f.Identifier.ValueText == "contract" && f.Expression.ToString() == "type.Contracts");
            var appendIndented = LocateMethod(writer, "AppendIndentedStringLiteralLine");
            Assert.Contains(appendIndented.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AppendStringLiteral"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "sb"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "value");

            var topology = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/Decomposed/FoxRunGenerationModelValidator/ValidationTopology.cs",
                Array.Empty<string>());
            var validateGroups = LocateMethod(topology, "ValidateTopicGroups");
            Assert.Contains(validateGroups.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "members"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "group.ToList()");
            Assert.Contains(validateGroups.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "members.Select"
                    && i.ArgumentList.Arguments.Any(a => a.Expression.ToString().IndexOf("member.SchemaName", StringComparison.Ordinal) >= 0));
            Assert.Contains(validateGroups.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "members.Any"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression is SimpleLambdaExpressionSyntax lambda
                    && lambda.Parameter.Identifier.ValueText == "member"
                    && lambda.ExpressionBody is MemberAccessExpressionSyntax ma
                    && ma.ToString() == "member.IsAggregateMember");
            Assert.Contains(validateGroups.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "first"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "members[0]");

            var polish = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxServiceEditorSchemaPolishValidation.cs",
                Array.Empty<string>());
            var cachedRefVar = LocateFieldVar(polish, "CachedReferences");
            var cachedRefDecl = (FieldDeclarationSyntax)cachedRefVar.Parent.Parent;
            Assert.Contains(cachedRefDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(cachedRefDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("Lazy<MetadataReference[]>", cachedRefDecl.Declaration.Type.ToString());
            var polishDecomposed = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/FoxServiceEditorSchemaPolishValidation/VerifySchemaParityFixtureSourceMatchesReflectionTypes.cs",
                Array.Empty<string>());
            var refsMethod = LocateMethod(polishDecomposed, "References");
            Assert.Equal("MetadataReference[]", refsMethod.ReturnType.ToString());
            Assert.NotNull(refsMethod.ExpressionBody);
            Assert.Equal("CachedReferences.Value", refsMethod.ExpressionBody.Expression.ToString());
            var createRefs = LocateMethod(polishDecomposed, "CreateReferences");
            Assert.Equal("MetadataReference[]", createRefs.ReturnType.ToString());

            var hasher = ParseCSharpUnit(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunManifest/FoxRunManifestHasher.cs",
                Array.Empty<string>());
            var shaMethod = LocateMethod(hasher, "Sha256Hex");
            Assert.Contains(shaMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "chars"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new char[hash.Length * 2]");
            Assert.Contains(shaMethod.DescendantNodes().OfType<ElementAccessExpressionSyntax>(),
                e => e.Expression.ToString() == "LowerHex"
                    && e.ArgumentList.Arguments.Count == 1
                    && e.ArgumentList.Arguments[0].Expression.ToString() == "value >> 4");

            AssertTestProjectCompiles("Phase164_49Validation.cs");
        }

        private static void AssertTestProjectCompiles(string includeValue)
        {
            var doc = XDocument.Load(ResolvePathFromRepo(TestsCsprojPath));
            var includes = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(s => s != null);
            Assert.Contains(includeValue, includes);
        }

        private static void AssertInitializerAssignment(SyntaxNode scope, string memberName, string expectedValue)
        {
            Assert.Contains(scope.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == memberName && a.Right.ToString() == expectedValue);
        }

        private static void AssertStringConstant(SyntaxNode root, string fieldName, string expected)
        {
            var variable = LocateFieldVar(root, fieldName);
            var decl = (FieldDeclarationSyntax)variable.Parent.Parent;
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.NotNull(variable.Initializer);
            Assert.Equal(expected, ExtractLiteral(variable.Initializer.Value));
        }

        private static List<string> TokenizeCppCodeOnly(string source)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < source.Length)
            {
                var c = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && next == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    var quote = c;
                    i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\' && i + 1 < source.Length) { i += 2; continue; }
                        if (source[i++] == quote) break;
                    }
                    continue;
                }
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_')) i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if ((c == '!' || c == '=' || c == '<' || c == '>') && next == '='
                    || c == '&' && next == '&'
                    || c == '|' && next == '|'
                    || c == ':' && next == ':'
                    || c == '<' && next == '<'
                    || c == '-' && next == '>')
                {
                    tokens.Add(source.Substring(i, 2));
                    i += 2;
                    continue;
                }
                tokens.Add(c.ToString());
                i++;
            }

            return tokens;
        }

        private static void AssertTokenSequence(List<string> tokens, params string[] sequence)
        {
            for (var i = 0; i <= tokens.Count - sequence.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < sequence.Length; j++)
                {
                    if (tokens[i + j] != sequence[j])
                    {
                        matched = false;
                        break;
                    }
                }

                if (matched)
                    return;
            }

            Assert.Fail("Missing C++ code token sequence: " + string.Join(" ", sequence));
        }

        private static List<string> GatherLiterals(SyntaxNode root)
        {
            var result = root.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            result.AddRange(root.DescendantNodes()
                .OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText));
            return result;
        }

        private static string ExtractLiteral(ExpressionSyntax expression)
        {
            var literal = Assert.IsType<LiteralExpressionSyntax>(expression);
            Assert.True(literal.IsKind(SyntaxKind.StringLiteralExpression));
            return literal.Token.ValueText;
        }

        private static MethodDeclarationSyntax LocateMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax LocateFieldVar(SyntaxNode root, string name)
        {
            return root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseCSharpUnit(string relativePath, string[] symbols)
        {
            var opts = CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            return CSharpSyntaxTree.ParseText(ReadNormalizedText(relativePath), opts).GetCompilationUnitRoot();
        }

        private static string ReadNormalizedText(string relativePath)
        {
            return File.ReadAllText(ResolvePathFromRepo(relativePath)).Replace("\r\n", "\n");
        }

        private static string ResolvePathFromRepo(string relativePath)
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return Path.Combine(current.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
