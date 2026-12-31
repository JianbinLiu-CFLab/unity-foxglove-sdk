// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: Consolidated Schemas contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Schemas")]
    public sealed class CdrSchemaContractsTests
    {
        [Fact]
        public void Ros2CdrWriterGeneratorAndCameraCalibrationNegativeContractsHold()
        {
            var writerTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrWriter.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                writerTrees,
                "GetBytes",
                inv => inv.Expression is MemberAccessExpressionSyntax access
                    && IsTypeReceiverName(access.Expression, "BitConverter"));
            RoslynNegativeContractAssert.AssertNoInvocation(writerTrees, "GetMaxByteCount");

            var utf8GetBytesCalls = writerTrees
                .SelectMany(t => t.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => IsMethodName(inv, "GetBytes")
                    && inv.Expression is MemberAccessExpressionSyntax access
                    && access.Expression.ToString().EndsWith("UTF8", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(utf8GetBytesCalls);
            foreach (var call in utf8GetBytesCalls)
            {
                Assert.True(call.ArgumentList.Arguments.Count >= 4,
                    "Encoding.UTF8.GetBytes must write directly into the backing buffer rather than allocating a byte[].");
            }

            var checkedDoubling = writerTrees
                .SelectMany(t => t.DescendantNodes().OfType<CheckedExpressionSyntax>())
                .Where(chk => chk.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Any(bin => bin.IsKind(SyntaxKind.MultiplyExpression)
                        && bin.DescendantNodes().OfType<IdentifierNameSyntax>()
                            .Any(id => string.Equals(id.Identifier.ValueText, "_buffer", StringComparison.Ordinal))))
                .ToArray();
            Assert.Empty(checkedDoubling);

            var generatedTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedSerializers.g.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(generatedTrees, "ToByteArray");

            var helperAst = StructuredConfigContract.InspectPythonModule(
                "Scripts/schema/generate_ros2_cdr_serializers/generation_helpers.py");
            var serializerAst = StructuredConfigContract.InspectPythonModule(
                "Scripts/schema/generate_ros2_cdr_serializers/serialization.py");
            Assert.True(helperAst.Functions.Any(f => string.Equals(f.Name, "writer_for_field", StringComparison.Ordinal)));
            Assert.True(serializerAst.Functions.Any(f => string.Equals(f.Name, "generate_serializers", StringComparison.Ordinal)));
            foreach (var literal in helperAst.AllStringLiterals.Concat(serializerAst.AllStringLiterals))
            {
                Assert.False(HasSubstringOrdinal(literal, "ToByteArray()"),
                    "ROS2 CDR generator modules must not embed allocating ToByteArray() templates.");
            }

            var cameraCalibTrees = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrCameraCalibrationBuilder.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(cameraCalibTrees, "System.Linq");
            RoslynNegativeContractAssert.AssertNoInvocation(cameraCalibTrees, "ToList");
        }

        /// <summary>
        /// Verifies CDR writer exact UTF-8 sizing, span clearing, overflow-safe growth, generated
        /// capacity hints, internal unchecked geometry writers, and the pinned Python generator test.
        /// </summary>
        [Fact]
        public void CdrWriterCapacityHintAndUncheckedGeometryContractsHold()
        {
            AssertPinnedCdrScriptHash();

            var writer = ParseTree("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrWriter.cs");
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

            var generated = ParseTree("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedSerializers.g.cs");
            foreach (var capacity in new[] { "64", "9488", "240" })
            {
                Assert.Contains(generated.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    o => o.Type.ToString() == "Ros2CdrWriter"
                        && o.ArgumentList != null
                        && o.ArgumentList.Arguments.Count == 1
                        && o.ArgumentList.Arguments[0].Expression.ToString() == capacity);
            }

            var geom = ParseTree("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrGeometryWriter.cs");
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

        }

        /// <summary>
        /// Verifies Phase 164-11 replay/cursor and Phase 164-12 descriptor/manifest caching contracts.
        /// </summary>
        [Fact]
        public void nd16412ReplayAndDescriptorHotPathContractsHold()
        {
            var replayRoots = B1cHotParseAcrossProfiles(McapReplayEnginePath);
            var tickMethods = replayRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Tick", StringComparison.Ordinal)
                            && m.ParameterList.Parameters.Count == 1)
                .ToArray();
            Assert.NotEmpty(tickMethods);
            foreach (var method in tickMethods)
            {
                var freshLists = method.DescendantNodes()
                    .OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "List", StringComparison.Ordinal)
                                && gn.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "McapMessage", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(freshLists);
            }

            var cursorRoots = B1cHotParseAcrossProfiles(CursorEndpointPath);
            var readBodyMethods = B1cHotFindMethods(cursorRoots, "ReadBody");
            Assert.NotEmpty(readBodyMethods);
            foreach (var method in readBodyMethods)
            {
                var charArrays = method.DescendantNodes()
                    .OfType<ArrayCreationExpressionSyntax>()
                    .Where(a => a.Type.ElementType is PredefinedTypeSyntax pt
                                && pt.Keyword.IsKind(SyntaxKind.CharKeyword))
                    .ToArray();
                Assert.Empty(charArrays);
            }

            var schemasRoots = B1cHotParseAcrossProfiles(FoxgloveSchemasPath);
            foreach (var root in schemasRoots)
            {
                var exprProps = root.DescendantNodes()
                    .OfType<PropertyDeclarationSyntax>()
                    .Where(p => string.Equals(p.Identifier.ValueText, "FileDescriptorSetData", StringComparison.Ordinal)
                                && p.ExpressionBody != null)
                    .ToArray();
                Assert.Empty(exprProps);
            }

            var protoRoots = B1cHotParseAcrossProfiles(ProtobufRegistryPath);
            var registerAllMethods = B1cHotFindMethods(protoRoots, "RegisterAll");
            Assert.NotEmpty(registerAllMethods);
            foreach (var method in registerAllMethods)
            {
                var cloneAssigns = method.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.Left is IdentifierNameSyntax id
                                && string.Equals(id.Identifier.ValueText, "RawContent", StringComparison.Ordinal)
                                && a.Right.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                                    .Any(c => c.Expression is MemberAccessExpressionSyntax ma
                                              && string.Equals(ma.Name.Identifier.ValueText, "Clone", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(cloneAssigns);
            }

            var buildMapMethods = B1cHotFindMethods(protoRoots, "BuildDescriptorMap");
            Assert.NotEmpty(buildMapMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(buildMapMethods, "OrderBy");

            var manifestRoots = B1cHotParseAcrossProfiles(SchemaManifestBuilderPath);
            var protoSectionMethods = B1cHotFindMethods(manifestRoots, "BuildProtobufRegistrySection");
            Assert.NotEmpty(protoSectionMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(protoSectionMethods, "Sha256Hex",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "descriptorData", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies FoxglovePublisherBase manager access, replay suppression, topic warning keys,
        /// and specialized publisher Update guard contracts.
        /// </summary>
        [Fact]
        public void PublisherBaseAndSpecializedPublisherContractsHold()
        {
            var baseRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");

            var currentLogTimeProps = baseRoots
                .SelectMany(root => root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Where(prop => string.Equals(prop.Identifier.ValueText, "CurrentLogTimeNs", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(currentLogTimeProps);
            foreach (var prop in currentLogTimeProps)
            {
                Assert.False(
                    prop.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>().Any(ca =>
                        string.Equals(ca.Expression.ToString(), "_manager", StringComparison.Ordinal)
                        && ca.WhenNotNull.DescendantNodesAndSelf().OfType<MemberBindingExpressionSyntax>()
                            .Any(mb => string.Equals(mb.Name.Identifier.ValueText, "NowNs", StringComparison.Ordinal))),
                    "CurrentLogTimeNs must not bypass Unity-safe manager resolution with _manager?.NowNs.");
            }

            var guardedMethodNames = new[]
            {
                "ShouldPreparePublishPayload",
                "ShouldPrepareOrdinaryTransportPayload",
                "Publish",
                "PublishProto",
                "PublishMsgPack",
                "PublishOrdinaryTransport",
            };
            foreach (var methodName in guardedMethodNames)
            {
                var methods = baseRoots
                    .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, methodName))
                    .ToArray();
                Assert.NotEmpty(methods);
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(methods, "_replaySuppressed");
            }

            var validateTopicMethods = baseRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "ValidateConfiguredTopic"))
                .ToArray();
            Assert.NotEmpty(validateTopicMethods);
            foreach (var method in validateTopicMethods)
            {
                Assert.False(
                    method.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(binary =>
                        binary.IsKind(SyntaxKind.AddExpression)
                        && binary.Left is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && string.Equals(lit.Token.ValueText, "invalid-topic:", StringComparison.Ordinal)
                        && string.Equals(binary.Right.ToString(), "operation", StringComparison.Ordinal)),
                    "ValidateConfiguredTopic must share a single invalid-topic warning key instead of per-operation concatenation.");
            }

            var configRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(baseRoots.Concat(configRoots), "GetTopicWarningKey");

            foreach (var path in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/ProtobufPublisher.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path);
                var updates = roots
                    .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "Update"))
                    .Where(m => m.ParameterList.Parameters.Count == 0)
                    .ToArray();
                Assert.NotEmpty(updates);
                foreach (var update in updates)
                {
                    Assert.False(
                        update.DescendantNodes().OfType<IfStatementSyntax>().Any(ifStmt =>
                            U3PtIsManagerNullCheck(ifStmt.Condition)
                            && U3PtIsDirectEmptyReturn(ifStmt.Statement)),
                        path + ".Update must use base manager re-resolution instead of 'if (_manager == null) return;'.");
                }
            }
        }

        private static bool HasSubstringOrdinal(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle) || haystack.Length < needle.Length)
                return false;
            var limit = haystack.Length - needle.Length;
            for (var i = 0; i <= limit; i++)
            {
                if (string.CompareOrdinal(haystack, i, needle, 0, needle.Length) == 0)
                    return true;
            }
            return false;
        }

        private static bool IsTypeReceiverName(ExpressionSyntax receiver, string expectedTypeName)
        {
            if (receiver is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            if (receiver is MemberAccessExpressionSyntax ma)
                return string.Equals(ma.Name.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            if (receiver is AliasQualifiedNameSyntax alias)
                return string.Equals(alias.Name.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            return false;
        }

        private static bool IsMethodName(InvocationExpressionSyntax invocation, string expectedName)
        {
            if (invocation.Expression is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            if (invocation.Expression is MemberAccessExpressionSyntax access)
                return string.Equals(access.Name.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            if (invocation.Expression is MemberBindingExpressionSyntax binding)
                return string.Equals(binding.Name.Identifier.ValueText, expectedName, StringComparison.Ordinal);
            return false;
        }

        private const string CdrContractScriptRelPath =
            "Scripts/schema/regression_checks/test_cdr_capacity_hint_contracts.py";

        private const string CdrContractScriptSha256 =
            "6526f1dd5a5f67493ae734f7f1f08c8bc19393aeb9ad1bb8d1fc1f9fe7f967bd";

        private static void AssertPinnedCdrScriptHash()
        {
            var raw = File.ReadAllBytes(ResolveFile(CdrContractScriptRelPath));
            var normalized = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(raw).Replace("\r\n", "\n"));
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized)).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(CdrContractScriptSha256, actual);
        }

        private static bool HasCall(SyntaxNode scope, string expressionText, params string[] expectedArgs)
        {
            return scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i =>
                i.Expression.ToString() == expressionText
                && i.ArgumentList.Arguments.Count == expectedArgs.Length
                && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].Expression.ToString() == arg).All(ok => ok));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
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
                if (File.Exists(Path.Combine(current.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return Path.Combine(current.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private const string McapReplayEnginePath = "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";

        private const string CursorEndpointPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs";

        private const string FoxgloveSchemasPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Generated/Descriptors/FoxgloveSchemas.cs";

        private const string ProtobufRegistryPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Registry/ProtobufSchemaRegistry.cs";

        private const string SchemaManifestBuilderPath = "Packages/backends/dev.terun.foxglove/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs";

        private static IReadOnlyList<CompilationUnitSyntax> B1cHotParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            if (stem.IndexOf('.') < 0)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.Ordinal))
                        files.Add(rel);
                }
            }
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static MethodDeclarationSyntax[] B1cHotFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private static bool U3PtIsManagerNullCheck(ExpressionSyntax condition)
        {
            if (condition is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.EqualsExpression))
            {
                return (string.Equals(binary.Left.ToString(), "_manager", StringComparison.Ordinal)
                        && binary.Right.IsKind(SyntaxKind.NullLiteralExpression))
                    || (binary.Left.IsKind(SyntaxKind.NullLiteralExpression)
                        && string.Equals(binary.Right.ToString(), "_manager", StringComparison.Ordinal));
            }
            return false;
        }

        private static bool U3PtIsDirectEmptyReturn(StatementSyntax statement)
        {
            if (statement is ReturnStatementSyntax ret && ret.Expression == null)
                return true;
            if (statement is BlockSyntax block
                && block.Statements.Count == 1
                && block.Statements[0] is ReturnStatementSyntax blockRet
                && blockRet.Expression == null)
            {
                return true;
            }
            return false;
        }
    }
}
