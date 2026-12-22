// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, and closed-set structural contracts for runtime harness isolation, CDR capacity hints, remote timeline preflight/cleanup, DataLoader decode registry, and test-harness optimizations.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for runtime harness isolation, CDR writer capacity hints,
    /// remote timeline preflight ordering and cleanup, DataLoader decode registry wiring, and
    /// unit/conformance/performance test-harness optimizations.
    /// </summary>
    public sealed class HarnessCdrTimelineAndDataLoaderStructuralContractTests
    {
        private const string CdrContractScriptRelPath =
            "Scripts/schema/regression_checks/test_cdr_capacity_hint_contracts.py";

        private const string CdrContractScriptSha256 =
            "6526f1dd5a5f67493ae734f7f1f08c8bc19393aeb9ad1bb8d1fc1f9fe7f967bd";

        private const string RuntimeTestsCsprojRelPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        /// <summary>
        /// Verifies optional adapter reflection discovery, stderr failure reporting, finally-block
        /// cleanup, descriptor reader parity, local validation state, proto factory guards, and
        /// standalone inspector ownership.
        /// </summary>
        [Fact]
        public void RuntimeHarnessIsolationAndOwnershipContractsHold()
        {
            var p108 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase108Validation.cs");
            Assert.Contains(p108.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FindType"
                    && i.ArgumentList.Arguments.Count == 1
                    && ExtractString(i.ArgumentList.Arguments[0].Expression)
                        == "Unity2Foxglove.Ros2ForUnity.Unity2FoxgloveRos2ContextFactory");
            Assert.Contains(GatherStringValues(p108),
                s => s.IndexOf("skipped unless IncludeRos2ForUnityAdapter=true", StringComparison.Ordinal) >= 0);

            var p13421 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase134_21Validation.cs");
            var factoryConst = FindFieldDeclarator(p13421, "FactoryTypeName");
            Assert.NotNull(factoryConst.Initializer);
            Assert.Equal(
                "Unity2Foxglove.Ros2ForUnity.Unity2FoxgloveRos2ContextFactory",
                ExtractString(factoryConst.Initializer.Value));
            Assert.Contains(GatherStringValues(p13421),
                s => s.IndexOf("skipped unless IncludeRos2ForUnityAdapter=true", StringComparison.Ordinal) >= 0);

            AssertRuntimeProjectIncludes("Phase134_32Validation.cs");

            var program = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");
            var mainCore = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Program/MainCore.cs");
            Assert.Contains(mainCore.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "phase44McapIdx"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "argList.IndexOf(\"--phase44-all-schemas-mcap\")");
            Assert.Contains(mainCore.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "phase44McapIdx >= 0"
                    && HasCall(s.Statement, "AllSchemasMcapGenerator.Generate", "argList[phase44McapIdx + 1]"));

            var runValidation = FindMethod(program, "RunValidation");
            Assert.Contains(runValidation.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Console.SetError"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "classifiedError");
            Assert.Contains(runValidation.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "originalError.WriteLine"
                    && i.ArgumentList.ToString().IndexOf("[FAIL]", StringComparison.Ordinal) >= 0
                    && i.ArgumentList.ToString().IndexOf("{validation.Name}: {ex.Message}", StringComparison.Ordinal) >= 0);

            Assert.Contains(program.DescendantNodes().OfType<FinallyClauseSyntax>(),
                f => HasCall(f.Block, "DisposeTimerAndWait", "heartbeat")
                    && HasCall(f.Block, "DisposeTimerAndWait", "sceneTimer")
                    && HasCall(f.Block, "runtime.Dispose"));

            var reader = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunGenerationDescriptorJsonReader.cs");
            Assert.Contains(reader.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon != null
                    && a.NameColon.Name.Identifier.ValueText == "isValueType"
                    && a.Expression.ToString() == "BoolValue(member, \"isValueType\")");
            Assert.Contains(reader.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FoxRunPolicy.Change");

            var skeleton = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/SkeletonValidation.cs");
            var skeletonClass = skeleton.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "SkeletonValidation");
            Assert.Contains(skeletonClass.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(skeletonClass.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.DoesNotContain(skeletonClass.Members.OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables),
                v => v.Identifier.ValueText == "_passCount" || v.Identifier.ValueText == "passCount");
            var skeletonValidate = FindMethod(skeletonClass, "Validate");
            Assert.Contains(skeletonValidate.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()
                .SelectMany(l => l.Declaration.Variables),
                v => v.Identifier.ValueText == "passCount"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "0");

            var protoFactory = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveProtoSampleFactory.cs");
            Assert.Contains(GatherCommentTrivia(protoFactory),
                c => c.IndexOf("Map payloads are optional", StringComparison.Ordinal) >= 0);
            Assert.Contains(protoFactory.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "field.IsMap");
            Assert.Contains(protoFactory.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && (b.Left.ToString() == "System.Enum.GetUnderlyingType(propertyType)"
                        || b.Left.ToString() == "Enum.GetUnderlyingType(propertyType)")
                    && b.Right.ToString() == "typeof(int)");
            Assert.Contains(GatherStringValues(protoFactory),
                s => s.IndexOf("non-int32 enum backing type", StringComparison.Ordinal) >= 0);

            var inspectorComments = GatherCommentTrivia(ParseTree("Scripts/mcap/McapInspector.cs"));
            Assert.Contains(inspectorComments, c => c.IndexOf("Standalone diagnostic tool", StringComparison.Ordinal) >= 0);
            Assert.Contains(inspectorComments, c => c.IndexOf("intentionally not compiled into the runtime test harness", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies CDR writer exact UTF-8 sizing, span clearing, overflow-safe growth, generated
        /// capacity hints, internal unchecked geometry writers, and the pinned Python generator test.
        /// </summary>
        [Fact]
        public void CdrWriterCapacityHintAndUncheckedGeometryContractsHold()
        {
            AssertPinnedCdrScriptHash();

            var writer = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrWriter.cs");
            var writeString = FindMethod(writer, "WriteString");
            Assert.Contains(writeString.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Encoding.UTF8.GetByteCount"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "value");
            Assert.Contains(writeString.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "lengthPosition"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "_position");
            Assert.Contains(writeString.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "BinaryPrimitives.WriteUInt32LittleEndian"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_buffer.AsSpan(lengthPosition, 4)");

            var align = FindMethod(writer, "Align");
            Assert.Contains(align.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_buffer.AsSpan(_position, padding).Clear"
                    && i.ArgumentList.Arguments.Count == 0);

            var ensureCapacity = FindMethod(writer, "EnsureCapacity");
            Assert.Contains(ensureCapacity.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                c => c.Condition.ToString() == "_buffer.Length <= int.MaxValue / 2"
                    && c.WhenTrue.ToString() == "_buffer.Length * 2"
                    && c.WhenFalse.ToString() == "int.MaxValue");
            Assert.Contains(ensureCapacity.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Math.Max"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "doubled"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "required");

            var generated = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedSerializers.g.cs");
            foreach (var capacity in new[] { "64", "9488", "240" })
            {
                Assert.Contains(generated.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    o => o.Type.ToString() == "Ros2CdrWriter"
                        && o.ArgumentList != null
                        && o.ArgumentList.Arguments.Count == 1
                        && o.ArgumentList.Arguments[0].Expression.ToString() == capacity);
            }

            var geom = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrGeometryWriter.cs");
            foreach (var uncheckedName in new[] { "WriteVector3Unchecked", "WriteQuaternionUnchecked" })
            {
                var helper = FindMethod(geom, uncheckedName);
                Assert.Contains(helper.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
                Assert.Contains(helper.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
                Assert.Equal("void", helper.ReturnType.ToString());
            }

            Assert.True(HasCall(FindMethod(geom, "WriteVector3"), "WriteVector3Unchecked", "writer", "value"));
            Assert.True(HasCall(FindMethod(geom, "WriteQuaternion"), "WriteQuaternionUnchecked", "writer", "value"));
            var writePose = FindMethod(geom, "WritePose");
            Assert.True(HasCall(writePose, "WriteVector3Unchecked", "writer", "value?.Position"));
            Assert.True(HasCall(writePose, "WriteQuaternionUnchecked", "writer", "value?.Orientation"));

            AssertRuntimeProjectIncludes("Phase164_19Validation.cs");
        }

        /// <summary>
        /// Verifies cursor endpoint CORS preflight ordering before auth, bounded Python output draining,
        /// scoped temporary MCAP cleanup, preflight status coverage, and brace-safe method extraction.
        /// </summary>
        [Fact]
        public void RemoteTimelinePreflightCleanupAndExtractorContractsHold()
        {
            var endpoint = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var optionsIf = endpoint.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString().IndexOf("context.Request.HttpMethod", StringComparison.Ordinal) >= 0
                    && s.Condition.ToString().IndexOf("\"OPTIONS\"", StringComparison.Ordinal) >= 0);
            var authCall = endpoint.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "IsAuthorized"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "context.Request"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "options");
            Assert.True(optionsIf.SpanStart < authCall.SpanStart);

            var p139 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase139Validation.cs");
            Assert.True(HasCall(p139, "process.WaitForExit"));
            Assert.True(HasCall(p139, "WaitForOutputTasks", "outputTask", "errorTask", "2_000"));
            Assert.True(HasCall(p139, "WaitForOutputTasks", "outputTask", "errorTask", "1_000"));

            var helper = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/TempMcapHelper.cs");
            var cleanup = helper.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "Cleanup"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type.ToString() == "string"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "labelPrefix");
            Assert.Contains(cleanup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Path.GetFileName(path).StartsWith"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "filePrefix"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "StringComparison.Ordinal");

            var p139b = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase139BValidation.cs");
            Assert.True(HasCall(p139b, "TempMcapHelper.Cleanup", "\"phase139b\""));

            var p139d = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase139DValidation.cs");
            Assert.Contains(p139d.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PreflightStatus");
            var p139dStrings = GatherStringValues(p139d);
            Assert.Contains(p139dStrings, s => s.IndexOf("139D-4I2", StringComparison.Ordinal) >= 0);
            Assert.Contains(p139dStrings, s => s.IndexOf("139D-4L2", StringComparison.Ordinal) >= 0);
            Assert.Contains(p139d.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "status"
                    && b.Right.ToString() == "HttpStatusCode.Accepted");
            Assert.Contains(p139d.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "VerifyMethodExtractorHandlesLiteralBraces");

            var p139dFrag = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase139DValidation/VerifyMethodExtractorHandlesLiteralBraces.cs");
            Assert.NotNull(FindMethod(p139dFrag, "FindMatchingBrace"));
            Assert.NotNull(FindMethod(p139dFrag, "IsEscaped"));

            var unit = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/RemoteTimelineOptimizationTests.cs");
            Assert.NotNull(FindMethod(unit, "ExtractFunctionIgnoresLiteralBraces"));
            Assert.NotNull(FindMethod(unit, "IsEscaped"));

            AssertRuntimeProjectIncludes("Phase163_55Validation.cs");
        }

        /// <summary>
        /// Verifies eager DataLoader decoded iteration, reflection cache resets, decode registry lazy
        /// reset, git provenance note, CDR deserializer floor, valid-CRC backfill fixture, and test wiring.
        /// </summary>
        [Fact]
        public void DataLoaderDecodeRegistryAndPhaseClosureContractsHold()
        {
            var loader = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var decodedIter = FindMethod(loader, "CreateDecodedIterator");
            Assert.Contains(decodedIter.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "registry"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "GetDecodeRegistry(options)");
            Assert.Contains(decodedIter.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "decodedMessages"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new List<McapDecodedMessage>()");
            Assert.Contains(decodedIter.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.ToString() == "decodedMessages");

            var p116 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase116Validation.cs");
            Assert.True(HasCall(p116, "MethodCache.Clear"));
            Assert.True(HasCall(p116, "MemberCache.Clear"));
            Assert.True(HasCall(p116, "AppDomain.CurrentDomain.GetAssemblies"));
            Assert.True(HasCall(p116, "TypeReferencesUnityEngine", "dto"));
            var p116Helpers = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase116Validation/ParametersAssignable.cs");
            Assert.NotNull(FindMethod(p116Helpers, "TypeReferencesUnityEngine"));

            var decodeRegistry = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs", "UNITY_5_3_OR_NEWER");
            Assert.Contains(decodeRegistry.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "BuiltInFactories"
                    && a.Right.ToString() == "CreateBuiltInFactoriesLazy()");
            Assert.NotNull(FindMethod(decodeRegistry, "GetBuiltInFactories"));

            var writeReport = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase120Validation/WriteReport.cs");
            Assert.Contains(GatherStringValues(writeReport),
                s => s.IndexOf("git commit provenance unavailable", StringComparison.Ordinal) >= 0);
            Assert.Contains(writeReport.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "commitResult.ExitCode");

            var p125 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase125Validation.cs");
            Assert.Contains(p125.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                    && b.Left.ToString().EndsWith("DeserializerCount", StringComparison.Ordinal)
                    && b.Right.ToString() == "41");
            Assert.Contains(p125.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "Ros2CdrDeserializerRegistry.Entries.Count"
                    && b.Right.ToString() == "Ros2CdrDeserializerRegistry.DeserializerCount");

            var p120b = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase120BValidation.cs");
            Assert.NotNull(FindMethod(p120b, "BuildSparseIndexedBackfillFixtureWithOlderChunk"));
            Assert.True(HasCall(p120b, "Crc32Helper.Compute", "oldRaw"));

            var p124Strings = GatherStringValues(ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase124Validation.cs"));
            Assert.Contains(p124Strings, s => s.IndexOf("124-D2", StringComparison.Ordinal) >= 0);
            Assert.Contains(p124Strings, s => s.IndexOf("124-D3", StringComparison.Ordinal) >= 0);

            AssertRuntimeProjectIncludes("Phase163_51Validation.cs");
        }

        /// <summary>
        /// Verifies DataLoader performance fixture reuse, bounded MCAP record stream sizing,
        /// closed-set aggregation test fragments with cached MetadataReference arrays, single-record
        /// conformance serialization, and allocation-free flag matching.
        /// </summary>
        [Fact]
        public void TestHarnessOptimizationAndClosedSetContractsHold()
        {
            var perfFixtures = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Performance/Decomposed/PerformanceRunner/ResolveElapsedMilliseconds.cs");
            Assert.NotNull(FindMethod(perfFixtures, "IsValidDataLoaderFixture"));

            var indexed = FindMethod(perfFixtures, "CreateDataLoaderIndexedFixture");
            Assert.Contains(GatherStringValues(indexed),
                s => s.IndexOf("phase118_dataloader_indexed_v1_", StringComparison.Ordinal) >= 0);
            Assert.Contains(indexed.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "!IsValidDataLoaderFixture(path, topics, topics)");
            Assert.Contains(indexed.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FileMode.Create");

            var direct = FindMethod(perfFixtures, "CreateDataLoaderDirectFixture");
            Assert.Contains(GatherStringValues(direct),
                s => s.IndexOf("phase118_dataloader_direct_v1_", StringComparison.Ordinal) >= 0);
            Assert.Contains(direct.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "!IsValidDataLoaderFixture(path, topics, topics)");
            Assert.Contains(direct.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FileMode.Create");

            var perfRecord = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Performance/Decomposed/PerformanceRunner/RunMcapRecord.cs");
            Assert.Contains(perfRecord.DescendantNodes().OfType<LocalDeclarationStatementSyntax>(),
                l => l.UsingKeyword.IsKind(SyntaxKind.UsingKeyword)
                    && l.Declaration.Variables.Any(v =>
                        v.Identifier.ValueText == "ms"
                        && v.Initializer != null
                        && v.Initializer.Value.ToString() == "new MemoryStream(EstimateMcapRecordCapacity(topics, outer))"));
            var estimator = FindMethod(perfRecord, "EstimateMcapRecordCapacity");
            Assert.Equal("int", estimator.ReturnType.ToString());
            Assert.Equal(2, estimator.ParameterList.Parameters.Count);
            Assert.Equal("int", estimator.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("topics", estimator.ParameterList.Parameters[0].Identifier.ValueText);
            Assert.Equal("int", estimator.ParameterList.Parameters[1].Type.ToString());
            Assert.Equal("messages", estimator.ParameterList.Parameters[1].Identifier.ValueText);

            var aggDir = ResolveFile("Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/FoxRun/FoxRunAggregationEmitterTests");
            var actualFragments = Directory.EnumerateFiles(aggDir, "*.cs", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(aggDir, p).Replace('\\', '/'))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            var expectedFragments = new[]
            {
                "AggregateMessagePackEmitsOneDirectStableMapBuilderWithoutJsonFallback.cs",
                "NullableIntegralFieldEmitsNumericJsonForSinkFanout.cs",
            };
            Assert.Equal(expectedFragments, actualFragments);

            var aggHelpers = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/FoxRun/FoxRunAggregationEmitterTests/NullableIntegralFieldEmitsNumericJsonForSinkFanout.cs");
            var basicRefs = FindFieldDeclarator(aggHelpers, "BasicReferences");
            var basicRefsDecl = (FieldDeclarationSyntax)basicRefs.Parent.Parent;
            Assert.Contains(basicRefsDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(basicRefsDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(basicRefsDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("MetadataReference[]", basicRefsDecl.Declaration.Type.ToString());
            Assert.Contains(aggHelpers.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.Expression.ToString() == "BasicReferences");

            var confJson = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/McapConformance/McapConformanceJson.cs");
            var writeSingle = FindMethod(confJson, "WriteSingle");
            Assert.Contains(writeSingle.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(writeSingle.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("string", writeSingle.ReturnType.ToString());
            Assert.Single(writeSingle.ParameterList.Parameters);
            Assert.Equal("SerializableMcapRecord", writeSingle.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("record", writeSingle.ParameterList.Parameters[0].Identifier.ValueText);

            var confReader = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/McapConformance/McapConformanceReader.cs");
            var serializeRecords = FindMethod(confReader, "SerializeRecords");
            Assert.Contains(serializeRecords.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "Select"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "McapConformanceJson.WriteSingle");

            var validationCase = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationCase.cs");
            var matches = FindMethod(validationCase, "Matches");
            Assert.True(HasCall(matches, "ContainsFlag", "args", "Flag"));
            Assert.Contains(matches.DescendantNodes().OfType<ForStatementSyntax>(),
                f => f.Declaration != null
                    && f.Declaration.ToString() == "var i = 0"
                    && f.Condition != null
                    && f.Condition.ToString() == "i < Aliases.Count"
                    && f.Incrementors.Count == 1
                    && f.Incrementors[0].IsKind(SyntaxKind.PostIncrementExpression)
                    && f.Incrementors[0].ToString() == "i++");

            AssertRuntimeProjectIncludes("Phase164_57Validation.cs");
        }

        private static void AssertPinnedCdrScriptHash()
        {
            var raw = File.ReadAllBytes(ResolveFile(CdrContractScriptRelPath));
            var normalized = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(raw).Replace("\r\n", "\n"));
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized)).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(CdrContractScriptSha256, actual);
        }

        private static void AssertRuntimeProjectIncludes(string includeName)
        {
            var doc = XDocument.Load(ResolveFile(RuntimeTestsCsprojRelPath));
            var includes = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(s => s != null);
            Assert.Contains(includeName, includes);
        }

        private static bool HasCall(SyntaxNode scope, string expressionText, params string[] expectedArgs)
        {
            return scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i =>
                i.Expression.ToString() == expressionText
                && i.ArgumentList.Arguments.Count == expectedArgs.Length
                && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].Expression.ToString() == arg).All(ok => ok));
        }

        private static List<string> GatherStringValues(SyntaxNode root)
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

        private static List<string> GatherCommentTrivia(SyntaxNode root)
        {
            return root.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToFullString())
                .ToList();
        }

        private static string ExtractString(ExpressionSyntax expr)
        {
            var literal = Assert.IsType<LiteralExpressionSyntax>(expr);
            Assert.True(literal.IsKind(SyntaxKind.StringLiteralExpression));
            return literal.Token.ValueText;
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string fieldName)
        {
            return root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveFile(relativePath)).Replace("\r\n", "\n"), options)
                .GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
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
